using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RudeBot.Services.Ai;

/// <summary>
/// Мінімальний клієнт DeepSeek Chat Completions API (OpenAI-сумісний формат).
/// </summary>
public class DeepSeekClient : IDeepSeekClient
{
    public const string DefaultBaseUrl = "https://api.deepseek.com";
    public const string DefaultModel = "deepseek-flash";

    // Скільки разів модель може попросити виклик функцій, перш ніж ми змусимо її відповісти текстом.
    public const int MaxToolRounds = 5;

    // Результат функції — це текст усередині JSON, тож \uXXXX модель побачила б буквально.
    private static readonly JsonSerializerOptions ToolResultOptions = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly HttpClient _httpClient;
    private readonly string? _apiKey;
    private readonly string _model;
    private readonly string _endpoint;

    public DeepSeekClient(HttpClient httpClient, string? apiKey, string? model, string? baseUrl = null)
    {
        _httpClient = httpClient;
        _apiKey = apiKey;
        _model = string.IsNullOrWhiteSpace(model) ? DefaultModel : model;
        _endpoint = (string.IsNullOrWhiteSpace(baseUrl) ? DefaultBaseUrl : baseUrl).TrimEnd('/') + "/chat/completions";
    }

    public async Task<string> CompleteAsync(string prompt, IAiToolSet? tools = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_apiKey))
        {
            throw new InvalidOperationException("RUDEBOT_DEEPSEEK_API_KEY is not set");
        }

        var messages = new JsonArray
        {
            new JsonObject { ["role"] = "user", ["content"] = prompt },
        };

        var toolDefinitions = tools is { Functions.Count: > 0 } ? BuildTools(tools) : null;

        for (var round = 0; ; round++)
        {
            var body = new JsonObject
            {
                ["model"] = _model,
                ["messages"] = messages.DeepClone(),
                ["stream"] = false,
                // Thinking увімкнений за замовчуванням: для балачок у чаті це лише затримка й зайві токени.
                ["thinking"] = new JsonObject { ["type"] = "disabled" },
            };

            if (toolDefinitions is not null)
            {
                body["tools"] = toolDefinitions.DeepClone();

                if (round >= MaxToolRounds)
                {
                    body["tool_choice"] = "none";
                }
            }

            var message = await SendAsync(body, cancellationToken);
            var toolCalls = message["tool_calls"] as JsonArray;

            if (tools is null || toolCalls is null || toolCalls.Count == 0 || round >= MaxToolRounds)
            {
                return message["content"]?.GetValue<string>() ?? "";
            }

            // Повідомлення асистента повертаємо як є (разом з tool_calls і можливим reasoning_content).
            messages.Add(message.DeepClone());

            // Послідовно, а не паралельно: функції ділять один request-scoped DataContext.
            foreach (var toolCall in toolCalls)
            {
                var function = toolCall?["function"];
                var name = function?["name"]?.GetValue<string>() ?? "";
                var result = await tools.CallAsync(name, ParseArguments(function?["arguments"]), cancellationToken);

                messages.Add(new JsonObject
                {
                    ["role"] = "tool",
                    ["tool_call_id"] = toolCall?["id"]?.GetValue<string>() ?? "",
                    ["content"] = result.ToJsonString(ToolResultOptions),
                });
            }
        }
    }

    private async Task<JsonNode> SendAsync(JsonObject body, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
        request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        var responseText = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"DeepSeek API returned {(int)response.StatusCode}: {Truncate(responseText, 500)}",
                null,
                response.StatusCode);
        }

        var message = JsonNode.Parse(responseText)?["choices"]?[0]?["message"];

        return message ?? throw new InvalidOperationException(
            $"DeepSeek API returned no message: {Truncate(responseText, 500)}");
    }

    private static JsonArray BuildTools(IAiToolSet tools)
    {
        var result = new JsonArray();

        foreach (var function in tools.Functions)
        {
            result.Add(new JsonObject
            {
                ["type"] = "function",
                ["function"] = new JsonObject
                {
                    ["name"] = function.Name,
                    ["description"] = function.Description,
                    ["parameters"] = function.Parameters.DeepClone(),
                },
            });
        }

        return result;
    }

    // Аргументи приходять JSON-рядком; модель може прислати й биту JSON-ку — тоді функція отримає null.
    private static JsonNode? ParseArguments(JsonNode? arguments)
    {
        if (arguments is null) return null;

        if (arguments is not JsonValue) return arguments;

        try
        {
            var raw = arguments.ToString();
            return string.IsNullOrWhiteSpace(raw) ? null : JsonNode.Parse(raw);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..max];
}
