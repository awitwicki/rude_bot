using Microsoft.Extensions.Logging;
using RudeBot.Domain.Resources;
using RudeBot.Models;
using RudeBot.Services.Ai;

namespace RudeBot.Services.UserProfileService;

public class UserProfileMerger : IUserProfileMerger
{
    private readonly ILogger<UserProfileMerger> _logger;

    private readonly IDeepSeekClient _deepSeekClient;

    public UserProfileMerger(IDeepSeekClient deepSeekClient, ILogger<UserProfileMerger> logger)
    {
        _deepSeekClient = deepSeekClient;
        _logger = logger;
    }

    public async Task<string> MergeAsync(string existingProfile, string userName, List<ChatMessage> userMessages)
    {
        if (userMessages == null || userMessages.Count == 0)
            return existingProfile;

        try
        {
            var messagesText = string.Join("\n",
                userMessages.Select(m => $"[{m.CreatedAt:HH:mm}] {m.Text}"));

            var prompt = Resources.UserProfileMergePrompt
                         + "\n\n"
                         + $"Наявний профіль:\n{(string.IsNullOrEmpty(existingProfile) ? "(порожній)" : existingProfile)}\n\n"
                         + $"Користувач: {userName}\n\n"
                         + $"Сьогоднішні повідомлення:\n{messagesText}";

            var text = await _deepSeekClient.CompleteAsync(prompt);

            if (string.IsNullOrWhiteSpace(text))
                return existingProfile;

            return ProfileTruncator.Truncate(text.Trim(), UserProfileConsts.MaxProfileChars);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "UserProfileMerger.MergeAsync failed for {UserName}", userName);
            return existingProfile;
        }
    }
}
