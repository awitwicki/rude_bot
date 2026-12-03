namespace RudeBot.Services.AiRequestLimiter;

public interface IAiRequestLimiter
{
    /// <summary>
    /// Скільки запитів до AI дозволено користувачу в одному чаті за 24 години.
    /// </summary>
    int Limit { get; }

    /// <summary>
    /// Займає один слот запиту до AI для користувача в чаті.
    /// false — ліміт вичерпано, retryAfter каже, скільки чекати до найближчого вільного слота.
    /// </summary>
    bool TryAcquire(long chatId, long userId, out TimeSpan retryAfter);

    /// <summary>
    /// Повертає останній зайнятий слот, якщо запит не вдався (наприклад, DeepSeek впав).
    /// </summary>
    void Release(long chatId, long userId);
}
