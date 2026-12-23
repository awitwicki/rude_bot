namespace RudeBot.Services.Ai;

/// <summary>
/// Повідомлення, на яке має відповісти «кіт».
/// </summary>
/// <param name="MessageId">Telegram id цього повідомлення. Middleware зберігає його в базу ще до
/// виклику моделі, тож за цим id ми прибираємо його з контексту і пошуку.</param>
/// <param name="ReplyTo">Повідомлення, на яке користувач зробив reply, якщо воно є.</param>
public sealed record AiRequest(
    long ChatId,
    long UserId,
    string UserName,
    string Text,
    int? MessageId = null,
    AiReplyContext? ReplyTo = null);

/// <param name="Quote">Фрагмент, який користувач виділив цитатою, якщо виділяв.</param>
public sealed record AiReplyContext(long UserId, string UserName, string Text, string? Quote = null);
