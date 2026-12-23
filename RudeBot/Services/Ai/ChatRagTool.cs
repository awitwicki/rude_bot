using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using RudeBot.Models;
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
    public const int MaxSearchResults = 50;

    // Сусідні репліки додаємо лише до перших знахідок, інакше відповідь функції розростеться
    public const int MaxHitsWithNeighbours = 10;
    public const int NeighboursEachSide = 2;
    public static readonly TimeSpan NeighbourMaxGap = TimeSpan.FromHours(1);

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
    private readonly int? _currentMessageId;

    private int _callsMade;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public ChatRagTool(
        long chatId,
        IReadOnlyList<RosterEntry> roster,
        IChatMessageRepository chatMessageRepository,
        IUserProfileService userProfileService,
        ILogger logger,
        int callBudget = 6,
        int? currentMessageId = null)
    {
        _chatId = chatId;
        _roster = roster;
        _chatMessageRepository = chatMessageRepository;
        _userProfileService = userProfileService;
        _logger = logger;
        _callBudget = callBudget;
        _currentMessageId = currentMessageId;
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
            "Пошук по всій історії чату: за словами, автором і датами в будь-якій комбінації. "
            + "Виклич, коли питають про тему, подію, хто що казав або що обговорювали в певний час. "
            + "Повертає уривки розмови; знайдені повідомлення позначені match=true, решта — сусідні репліки.",
            ObjectSchema(
                ("keywords", "array", "Окремі слова для пошуку, не фраза. Дай 2-6 варіантів: основи слів без закінчень, "
                    + "синоніми, сленг, латиницю, наприклад [\"тесл\", \"tesla\", \"електромоб\"]. Досить збігу одного слова. "
                    + "Не передавай, якщо потрібні просто повідомлення за датою чи автором.", false),
                ("user_name", "string", "Лише повідомлення цього учасника.", false),
                ("date_from", "string", "Від якої дати, за Києвом: yyyy-MM-dd або yyyy-MM-dd HH:mm.", false),
                ("date_to", "string", "До якої дати включно, той самий формат.", false),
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

                var result = ToNode(payload);
                LogCall(name, args, result);
                return result;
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
            messages = rows.Where(m => !IsCurrentMessage(m)).Select(m => new
            {
                text = Truncate(m.Text),
                created_at = FormatDate(m.CreatedAt),
            }).ToList(),
        };
    }

    private async Task<object> HandleSearchMessagesAsync(JsonNode? args)
    {
        var terms = SearchTerms.Normalize(GetStrings(args, "keywords"));

        long? userId = null;

        if (GetString(args, "user_name").Trim().Length > 0)
        {
            if (!TryResolve(args, out var entry, out var error)) return error;
            userId = entry.UserId;
        }

        if (!TryGetDate(args, "date_from", false, out var fromUtc) || !TryGetDate(args, "date_to", true, out var toUtc))
        {
            return new { error = "bad_date", expected = "yyyy-MM-dd або yyyy-MM-dd HH:mm" };
        }

        if (terms.Count == 0 && userId is null && fromUtc is null && toUtc is null)
        {
            return new { error = "empty_query" };
        }

        var hits = await _chatMessageRepository.SearchAsync(_chatId, new ChatMessageSearch
        {
            Terms = terms,
            UserId = userId,
            FromUtc = fromUtc,
            ToUtc = toUtc,
            ExcludeMessageId = _currentMessageId,
            Count = Math.Clamp(GetInt(args, "count", DefaultSearchResults), 1, MaxSearchResults),
        });

        // Без слів це просто стрічка за період: сусідні репліки там і так поруч
        var fragments = terms.Count == 0
            ? hits.Count == 0
                ? new List<List<ChatMessage>>()
                : new List<List<ChatMessage>> { hits.OrderBy(m => m.CreatedAt).ThenBy(m => m.Id).ToList() }
            : await BuildFragmentsAsync(hits);

        var hitIds = hits.Select(m => m.Id).ToHashSet();

        return new
        {
            keywords = terms,
            found = hits.Count,
            fragments = fragments.Select(fragment => fragment.Select(m => new
            {
                user_name = _roster.FirstOrDefault(r => r.UserId == m.UserId)?.DisplayName ?? m.UserName,
                text = Truncate(m.Text),
                created_at = FormatDate(m.CreatedAt),
                match = hitIds.Contains(m.Id),
            }).ToList()).ToList(),
        };
    }

    /// <summary>
    /// Уривки йдуть у порядку релевантності знахідок. Кожне повідомлення потрапляє лише в один уривок.
    /// </summary>
    private async Task<List<List<ChatMessage>>> BuildFragmentsAsync(List<ChatMessage> hits)
    {
        var fragments = new List<List<ChatMessage>>();
        var used = new HashSet<long>();

        for (var i = 0; i < hits.Count; i++)
        {
            var hit = hits[i];

            if (!used.Add(hit.Id)) continue;

            var fragment = new List<ChatMessage> { hit };

            if (i < MaxHitsWithNeighbours)
            {
                var neighbours = await _chatMessageRepository.GetAroundAsync(hit, NeighboursEachSide, NeighbourMaxGap);
                fragment.AddRange(neighbours.Where(m => !IsCurrentMessage(m) && used.Add(m.Id)));
            }

            fragments.Add(fragment.OrderBy(m => m.CreatedAt).ThenBy(m => m.Id).ToList());
        }

        return fragments;
    }

    private bool IsCurrentMessage(ChatMessage message) =>
        _currentMessageId is not null && message.MessageId == _currentMessageId;

    private static bool TryGetDate(JsonNode? args, string name, bool isUpperBound, out DateTime? utc)
    {
        utc = null;
        var value = GetString(args, name);

        if (string.IsNullOrWhiteSpace(value)) return true;
        if (!ChatTime.TryParseToUtc(value, isUpperBound, out var parsed)) return false;

        utc = parsed;
        return true;
    }

    // Без цього не видно, що модель шукала і чи щось знайшла. Самих повідомлень у лог не пишемо.
    private void LogCall(string name, JsonNode? args, JsonNode result)
    {
        var outcome = result["error"]?.ToString()
            ?? (result["found"] ?? (result["messages"] as JsonArray)?.Count)?.ToString()
            ?? "ok";

        _logger.LogInformation("RAG {Function} {Arguments} -> {Outcome}",
            name, args?.ToJsonString(PayloadOptions) ?? "{}", outcome);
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

    // Кирилицю не екрануємо в \uXXXX, щоб аргументи в логах можна було прочитати.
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
            var schema = new JsonObject { ["type"] = p.Type, ["description"] = p.Description };

            if (p.Type == "array")
            {
                schema["items"] = new JsonObject { ["type"] = "string" };
            }

            props[p.Name] = schema;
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

    // Модель може прислати і масив, і один рядок
    private static IEnumerable<string> GetStrings(JsonNode? args, string name) => args?[name] switch
    {
        JsonArray array => array.Select(item => item?.ToString() ?? ""),
        { } single => single.ToString().Split(','),
        null => Array.Empty<string>(),
    };

    private static string FormatDate(DateTime value) => ChatTime.Format(value);

    private static string Truncate(string text) =>
        text.Length <= MaxTextLength ? text : text[..MaxTextLength] + "…";
}
