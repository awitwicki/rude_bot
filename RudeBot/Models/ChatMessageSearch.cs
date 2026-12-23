namespace RudeBot.Models;

/// <summary>
/// Умови пошуку по повідомленнях чату. Порожній Terms означає «без фільтра по тексту»:
/// тоді повертаються просто найновіші повідомлення, що підходять під решту умов.
/// </summary>
public sealed record ChatMessageSearch
{
    public IReadOnlyList<string> Terms { get; init; } = Array.Empty<string>();
    public long? UserId { get; init; }
    public DateTime? FromUtc { get; init; }

    /// <summary>Верхня межа, не включно.</summary>
    public DateTime? ToUtc { get; init; }

    /// <summary>Telegram id повідомлення, на яке бот зараз відповідає: воно не має знаходити саме себе.</summary>
    public int? ExcludeMessageId { get; init; }

    public int Count { get; init; } = 10;
}
