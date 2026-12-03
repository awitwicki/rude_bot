namespace RudeBot.Services.Ai;

public interface IAiResponder
{
    /// <summary>
    /// Відповідь «кота» на повідомлення. Кидає виняток, якщо DeepSeek недоступний —
    /// фолбек на Resources.OopsIDidntAgain лишається відповідальністю хендлера.
    /// </summary>
    Task<string> RespondAsync(
        long chatId,
        long userId,
        string userName,
        string message,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Roast користувача (/roastme) на основі його профілю, статистики та повідомлень.
    /// Кидає виняток, якщо DeepSeek недоступний.
    /// </summary>
    Task<string> RoastAsync(
        long chatId,
        long userId,
        string userName,
        CancellationToken cancellationToken = default);
}
