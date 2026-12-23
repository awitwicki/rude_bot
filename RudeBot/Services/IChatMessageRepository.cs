using RudeBot.Models;

namespace RudeBot.Services;

public interface IChatMessageRepository
{
    Task AddAsync(ChatMessage message);
    Task<List<ChatMessage>> GetLastNAsync(long chatId, int count, bool sanitizeCommands = true);
    Task<List<ChatMessage>> GetSinceAsync(long chatId, DateTime since);
    Task<List<ChatMessage>> GetLastNByUserAsync(long chatId, long userId, int count, bool sanitizeCommands = true);

    /// <summary>
    /// Повідомлення людей, де є хоча б одне зі слів. Першими йдуть ті, де збіглося більше слів,
    /// далі новіші; звернення до бота («кіт ...») — в кінці, бо це здебільшого самі запитання.
    /// </summary>
    Task<List<ChatMessage>> SearchAsync(long chatId, ChatMessageSearch search);

    /// <summary>
    /// Сусідні репліки навколо повідомлення (без нього самого) у хронологічному порядку.
    /// </summary>
    Task<List<ChatMessage>> GetAroundAsync(ChatMessage message, int countEachSide, TimeSpan maxGap);
}
