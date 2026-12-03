using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using RudeBot.Services.UserProfileService;

namespace RudeBot.Services.Ai;

/// <summary>
/// Дає моделі читальний доступ до даних ОДНОГО чату. chatId не є параметром жодної
/// функції, тож попросити дані іншого чату модель не може навіть теоретично.
/// Живе рівно один запит: разом з ним живе і лічильник викликів.
/// </summary>
public class ChatRagTool : IAiToolSet
{
    public const string GetUserProfile = "get_user_profile";
    public const string GetUserMessages = "get_user_messages";
    public const string GetUserStats = "get_user_stats";
    public const string SearchMessages = "search_messages";

    public const int MaxTextLength = 300;
    public const int DefaultUserMessages = 20;
    public const int MaxUserMessages = 50;
    public const int DefaultSearchResults = 10;
    public const int MaxSearchResults = 30;

    private static readonly string[] FunctionNames =
    {
        GetUserProfile, GetUserMessages, GetUserStats, SearchMessages,
    };

    private readonly long _chatId;
    private readonly IReadOnlyList<RosterEntry> _roster;
    private readonly IChatMessageRepository _chatMessageRepository;
    private readonly IUserProfileService _userProfileService;
    private readonly ILogger _logger;
    private readonly int _callBudget;

    private int _callsMade;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public ChatRagTool(
        long chatId,
        IReadOnlyList<RosterEntry> roster,
        IChatMessageRepository chatMessageRepository,
        IUserProfileService userProfileService,
        ILogger logger,
        int callBudget = 6)
    {
        _chatId = chatId;
        _roster = roster;
        _chatMessageRepository = chatMessageRepository;
        _userProfileService = userProfileService;
        _logger = logger;
        _callBudget = callBudget;
    }

    public bool IsContainFunction(string name) => FunctionNames.Contains(name);

    public IReadOnlyList<AiFunctionDefinition> Functions { get; } = new List<AiFunctionDefinition>
    {
        new(
            GetUserProfile,
            "Що ти пам'ятаєш про учасника чату: характер, звички, улюблені теми. "
            + "Виклич, коли питання стосується конкретної людини.",
            ObjectSchema(
                ("user_name", "string", "Ім'я або нік учасника так, як його згадують у чаті.", true))),
        new(
            GetUserMessages,
            "Останні повідомлення конкретного учасника, новіші спочатку. "
            + "Виклич, коли треба саме те, що людина писала, а не переказ.",
            ObjectSchema(
                ("user_name", "string", "Ім'я або нік учасника.", true),
                ("count", "integer", $"Скільки повідомлень повернути, від 1 до {MaxUserMessages}. За замовчуванням {DefaultUserMessages}.", false))),
        new(
            GetUserStats,
            "Статистика учасника в цьому чаті: карма, попередження, кількість повідомлень і матюків.",
            ObjectSchema(
                ("user_name", "string", "Ім'я або нік учасника.", true))),
        new(
            SearchMessages,
            "Пошук по тексту всіх повідомлень чату. Виклич, коли питання про тему чи подію, а не про людину.",
            ObjectSchema(
                ("query", "string", "Слово або фраза для пошуку.", true),
                ("count", "integer", $"Скільки результатів повернути, від 1 до {MaxSearchResults}. За замовчуванням {DefaultSearchResults}.", false))),
    };

    public async Task<JsonNode> CallAsync(string name, JsonNode? args, CancellationToken cancellationToken = default)
    {
        // IChatMessageRepository/IUserProfileService тут ділять один InstancePerLifetimeScope DataContext.
        // DeepSeekClient викликає функції послідовно, але гейт лишається страховкою: без нього паралельні
        // виклики або впадуть на "A second operation was started on this context instance...",
        // або зроблять read-check-increment бюджету неатомарним.
        await _gate.WaitAsync(cancellationToken);

        try
        {
            try
            {
                if (_callsMade >= _callBudget)
                {
                    _logger.LogWarning("ChatRagTool call budget exhausted for chat {ChatId}", _chatId);
                    return ToNode(new { error = "call_budget_exceeded" });
                }

                _callsMade++;

                object payload = name switch
                {
                    GetUserProfile => await HandleGetUserProfileAsync(args),
                    GetUserMessages => await HandleGetUserMessagesAsync(args),
                    GetUserStats => HandleGetUserStats(args),
                    SearchMessages => await HandleSearchMessagesAsync(args),
                    _ => new { error = "unknown_function" },
                };

                return ToNode(payload);
            }
            catch (Exception ex)
            {
                // Виняток посеред циклу function calling вбив би всю відповідь, тому все ловимо тут.
                _logger.LogError(ex, "ChatRagTool {Function} failed for chat {ChatId}", name, _chatId);
                return ToNode(new { error = "internal" });
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<object> HandleGetUserProfileAsync(JsonNode? args)
    {
        if (!TryResolve(args, out var entry, out var error)) return error;

        var profile = await _userProfileService.GetAsync(_chatId, entry.UserId);

        if (profile is null || string.IsNullOrWhiteSpace(profile.Profile))
        {
            return new { error = "no_profile", user_name = entry.DisplayName };
        }

        return new
        {
            user_name = entry.DisplayName,
            profile = profile.Profile,
            updated_at = FormatDate(profile.UpdatedAt),
        };
    }

    private object HandleGetUserStats(JsonNode? args)
    {
        if (!TryResolve(args, out var entry, out var error)) return error;

        return new
        {
            user_name = entry.DisplayName,
            karma = entry.Karma,
            warns = entry.Warns,
            total_messages = entry.TotalMessages,
            total_bad_words = entry.TotalBadWords,
        };
    }

    private async Task<object> HandleGetUserMessagesAsync(JsonNode? args)
    {
        if (!TryResolve(args, out var entry, out var error)) return error;

        var count = Math.Clamp(GetInt(args, "count", DefaultUserMessages), 1, MaxUserMessages);
        var rows = await _chatMessageRepository.GetLastNByUserAsync(_chatId, entry.UserId, count);

        return new
        {
            user_name = entry.DisplayName,
            messages = rows.Select(m => new
            {
                text = Truncate(m.Text),
                created_at = FormatDate(m.CreatedAt),
            }).ToList(),
        };
    }

    private async Task<object> HandleSearchMessagesAsync(JsonNode? args)
    {
        var query = GetString(args, "query").Trim();

        if (query.Length == 0)
        {
            return new { error = "empty_query" };
        }

        var count = Math.Clamp(GetInt(args, "count", DefaultSearchResults), 1, MaxSearchResults);
        var rows = await _chatMessageRepository.SearchAsync(_chatId, query, count);

        return new
        {
            query,
            messages = rows.Select(m => new
            {
                user_name = _roster.FirstOrDefault(r => r.UserId == m.UserId)?.DisplayName ?? m.UserName,
                text = Truncate(m.Text),
                created_at = FormatDate(m.CreatedAt),
            }).ToList(),
        };
    }

    private bool TryResolve(JsonNode? args, out RosterEntry entry, out object error)
    {
        var resolution = UserResolver.Resolve(_roster, GetString(args, "user_name"));

        if (resolution.Entry is not null)
        {
            entry = resolution.Entry;
            error = null!;
            return true;
        }

        entry = null!;

        // Навмисно if/else, а не тернарник: гілки повертають РІЗНІ анонімні типи,
        // спільного типу для них компілятор не виведе.
        if (resolution.IsAmbiguous)
        {
            error = new { error = "ambiguous", candidates = resolution.Candidates };
        }
        else
        {
            error = new { error = "not_found", known_users = _roster.Select(r => r.DisplayName).ToList() };
        }

        return false;
    }

    // Кирилицю не екрануємо в \uXXXX: так результат і читабельніший для моделі, і дешевший у токенах.
    private static readonly JsonSerializerOptions PayloadOptions = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static JsonNode ToNode(object payload) =>
        JsonSerializer.SerializeToNode(payload, PayloadOptions) ?? new JsonObject();

    private static JsonObject ObjectSchema(params (string Name, string Type, string Description, bool Required)[] properties)
    {
        var props = new JsonObject();

        foreach (var p in properties)
        {
            props[p.Name] = new JsonObject { ["type"] = p.Type, ["description"] = p.Description };
        }

        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = props,
            ["required"] = new JsonArray(properties.Where(p => p.Required).Select(p => (JsonNode?)JsonValue.Create(p.Name)).ToArray()),
        };
    }

    // ToString(), а не GetValue<string>(): модель цілком може прислати число там, де очікується рядок.
    private static string GetString(JsonNode? args, string name) => args?[name]?.ToString() ?? "";

    private static int GetInt(JsonNode? args, string name, int fallback)
    {
        var node = args?[name];

        if (node is null) return fallback;

        return int.TryParse(node.ToString(), out var value) ? value : fallback;
    }

    private static string FormatDate(DateTime value) => value.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);

    private static string Truncate(string text) =>
        text.Length <= MaxTextLength ? text : text[..MaxTextLength] + "…";
}
