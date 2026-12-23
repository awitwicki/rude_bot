namespace RudeBot.Services.ChatContextService;

public record ChatContextMessage(string UserName, string Text, long UserId = 0, DateTime? CreatedAt = null);
