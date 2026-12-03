using Microsoft.Extensions.Logging;
using RudeBot.Domain;
using RudeBot.Managers;
using RudeBot.Services.ChatContextService;
using RudeBot.Services.UserProfileService;

namespace RudeBot.Services.Ai;

public class AiResponder : IAiResponder
{
    private readonly IUserManager _userManager;
    private readonly IUserProfileService _userProfileService;
    private readonly IChatContextService _chatContextService;
    private readonly IChatMessageRepository _chatMessageRepository;
    private readonly IDeepSeekClient _deepSeekClient;
    private readonly ILogger<AiResponder> _logger;

    private const int RoastMessagesCount = 50;

    public AiResponder(
        IUserManager userManager,
        IUserProfileService userProfileService,
        IChatContextService chatContextService,
        IChatMessageRepository chatMessageRepository,
        IDeepSeekClient deepSeekClient,
        ILogger<AiResponder> logger)
    {
        _userManager = userManager;
        _userProfileService = userProfileService;
        _chatContextService = chatContextService;
        _chatMessageRepository = chatMessageRepository;
        _deepSeekClient = deepSeekClient;
        _logger = logger;
    }

    public async Task<string> RespondAsync(
        long chatId,
        long userId,
        string userName,
        string message,
        CancellationToken cancellationToken = default)
    {
        // Sequential on purpose: these three services share one request-scoped DataContext
        // (all InstancePerLifetimeScope in Program.cs). Task.WhenAll here would race concurrent
        // EF Core operations on the same context instance and throw InvalidOperationException.
        var context = await _chatContextService.GetMessagesAsync(chatId);
        var stats = await _userManager.GetAllUsersChatStats(chatId);
        var profiles = await _userProfileService.ListForChatAsync(chatId);

        var roster = RosterBuilder.Build(stats, profiles, context, Consts.BotUserId);

        var prompt = AiPromptBuilder.Build(
            userId, userName, message, context, roster, Consts.BotUserId, Consts.CreatorId);

        var tool = new ChatRagTool(chatId, roster, _chatMessageRepository, _userProfileService, _logger);

        return await _deepSeekClient.CompleteAsync(prompt, tool, cancellationToken);
    }

    public async Task<string> RoastAsync(
        long chatId,
        long userId,
        string userName,
        CancellationToken cancellationToken = default)
    {
        // Sequential on purpose: shared request-scoped DataContext (see RespondAsync)
        var profile = await _userProfileService.GetAsync(chatId, userId);
        var stats = await _userManager.GetUserChatStats(userId, chatId);
        var messages = await _chatMessageRepository.GetLastNByUserAsync(chatId, userId, RoastMessagesCount);

        var prompt = RoastPromptBuilder.Build(userName, profile, stats, messages);

        return await _deepSeekClient.CompleteAsync(prompt, cancellationToken: cancellationToken);
    }
}
