using System.Text.Json.Nodes;

namespace RudeBot.Services.Ai;

/// <summary>
/// Опис однієї функції, яку модель може викликати. Parameters — JSON Schema об'єкта аргументів.
/// </summary>
public record AiFunctionDefinition(string Name, string Description, JsonObject Parameters);

/// <summary>
/// Набір функцій (function calling), доступних моделі протягом одного запиту.
/// </summary>
public interface IAiToolSet
{
    IReadOnlyList<AiFunctionDefinition> Functions { get; }

    /// <summary>
    /// Виконує функцію і повертає JSON-результат для моделі. Не повинен кидати винятків.
    /// </summary>
    Task<JsonNode> CallAsync(string name, JsonNode? args, CancellationToken cancellationToken = default);
}

public interface IDeepSeekClient
{
    /// <summary>
    /// Надсилає промпт у DeepSeek і повертає текст відповіді. Якщо передано tools —
    /// сам проганяє цикл function calling. Кидає виняток, якщо API недоступне.
    /// </summary>
    Task<string> CompleteAsync(string prompt, IAiToolSet? tools = null, CancellationToken cancellationToken = default);
}
