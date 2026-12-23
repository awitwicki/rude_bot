namespace RudeBot.Services.ChatContextService;

public class ChatContextService : IChatContextService
{
    private readonly IChatMessageRepository _repo;

    public ChatContextService(IChatMessageRepository repo)
    {
        _repo = repo;
    }

    public async Task<List<ChatContextMessage>> GetMessagesAsync(long chatId, int? excludeMessageId = null)
    {
        var rows = await _repo.GetLastNAsync(chatId, ChatContextConsts.WindowSize);
        return rows
            .Where(m => excludeMessageId is null || m.MessageId != excludeMessageId)
            .Select(m => new ChatContextMessage(m.UserName, m.Text, m.UserId, m.CreatedAt))
            .ToList();
    }
}
