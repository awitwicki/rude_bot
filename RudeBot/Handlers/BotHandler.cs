using System.Globalization;
using Telegram.Bot;
using Telegram.Bot.Types.Enums;
using PowerBot.Lite.Attributes;
using PowerBot.Lite.Handlers;
using Telegram.Bot.Types;
using Telegram.Bot.Types.ReplyMarkups;
using RudeBot.Managers;
using RudeBot.Models;
using RudeBot.Services;
using RudeBot.Extensions;
using Autofac.Features.AttributeFilters;
using RudeBot.Domain;
using RudeBot.Domain.Interfaces;
using RudeBot.Domain.Resources;
using RudeBot.Filters;
using RudeBot.Services.UserProfileService;
using RudeBot.Services.Ai;
using RudeBot.Services.RoastLimiter;
using RudeBot.Services.AiRequestLimiter;
using RudeBot.Common.Helpers;
using Microsoft.Extensions.Logging;

namespace RudeBot.Handlers;

public class BotHandler : BaseHandler
{
    private IUserManager _userManager { get; set; }
    private ICatService _catService { get; set; }
    private ITxtWordsDataset AdvicesService { get; set; }
    private static Object _topLocked { get; set; } = new Object();
    private IChatSettingsService _chatSettingsService { get; set; }
    private readonly IDelayService _delayService;
    private readonly IChatMessageRepository _chatMessageRepository;
    private readonly IUserProfileService _userProfileService;
    private readonly IAiResponder _aiResponder;
    private readonly IRoastLimiter _roastLimiter;
    private readonly IAiRequestLimiter _aiRequestLimiter;

    private ITeslaChatCounterService _teslaChatCounterService { get; set; }
    private readonly ILogger<BotHandler> _logger;

    public BotHandler(IUserManager userManager,
        IChatSettingsService chatSettingsService,
        ITeslaChatCounterService teslaChatCounterService,
        ICatService catService,
        [KeyFilter(Consts.AdvicesService)] ITxtWordsDataset advicesService,
        IDelayService delayService,
        IChatMessageRepository chatMessageRepository,
        IUserProfileService userProfileService,
        IAiResponder aiResponder,
        IRoastLimiter roastLimiter,
        IAiRequestLimiter aiRequestLimiter,
        ILogger<BotHandler> logger)
    {
        _userManager = userManager;
        _chatSettingsService = chatSettingsService;
        _teslaChatCounterService = teslaChatCounterService;
        _catService = catService;
        AdvicesService = advicesService;
        _delayService = delayService;
        _chatMessageRepository = chatMessageRepository;
        _userProfileService = userProfileService;
        _aiResponder = aiResponder;
        _roastLimiter = roastLimiter;
        _aiRequestLimiter = aiRequestLimiter;
        _logger = logger;
    }

    [MessageReaction(ChatAction.Typing)]
    [MessageHandler("(^/start|^/help)")]
    public async Task Start()
    {
        var messageText = string.Format(Resources.InfoText, Consts.BotVersion);

        var keyboard = new InlineKeyboardMarkup(new []
        {
            InlineKeyboardButton.WithUrl(Resources.Page, Resources.ProjectUrl)
        });

        var msg = await BotClient.SendMessage(chatId: ChatId, text: messageText,  parseMode: ParseMode.Markdown, replyMarkup: keyboard);

        await _delayService.DelaySeconds(60);

        await BotClient.TryDeleteMessage(msg);
        await BotClient.TryDeleteMessage(Message);
    }

    [HandlerFilter<PotuzhnistEnabledFilter>]
    [HandlerFilter<NotForwardedFromOthersFilter>]
    [MessageReaction(ChatAction.Typing)]
    [MessageHandler("потужн|пoтужн")]
    public async Task Potuzhnist()
    {
        var replyText = Resources.PotuznistHate;

        var msg = await BotClient.SendMessage(chatId: ChatId, text: replyText,
            replyParameters: new ReplyParameters
            {
                MessageId = Message.MessageId
            });

        await _delayService.DelaySeconds(5);
        await BotClient.TryDeleteMessage(msg);
        await BotClient.TryDeleteMessage(Message);
    }

    [MessageReaction(ChatAction.Typing)]
    [MessageHandler(Consts.DotRuRegex)]
    public async Task DotRu()
    {
        var messageText = Resources.ruPropaganda;
        await BotClient.SendMessage(chatId: ChatId, text: messageText, replyParameters: new ReplyParameters
        {
            MessageId = Message.MessageId
        });
    }

    [MessageReaction(ChatAction.Typing)]
    [MessageHandler("(^карма$|^karma$)")]
    public async Task Karma()
    {
        var userStats = await _userManager.GetUserChatStats(User.Id, ChatId);
        var profile = await _userProfileService.GetAsync(ChatId, User.Id);

        var replyText = userStats.BuildInfoString();

        if (profile != null && !string.IsNullOrWhiteSpace(profile.Profile))
        {
            var header = string.Format(Resources.MyProfileHeader, profile.UpdatedAt);
            replyText += $"\n\n{header}\n{MarkdownHelper.EscapeTelegramMarkdown(profile.Profile)}";
        }

        await BotClient.SendMessage(chatId: ChatId, text: replyText, replyParameters: new ReplyParameters
        {
            MessageId = Message.MessageId
        }, parseMode: ParseMode.Markdown);
    }

    [MessageReaction(ChatAction.UploadVideo)]
    [MessageHandler("шарий|шарій")]
    public async Task CockMan()
    {
        var msg = await BotClient.SendVideo(chatId: ChatId, video: InputFile.FromUri(Resources.CockmanVideoUrl));

        await _delayService.DelaySeconds(30);
        await BotClient.TryDeleteMessage(msg);
    }

    [MessageReaction(ChatAction.UploadPhoto)]
    [MessageHandler("samsung|самсунг|сасунг")]
    public async Task Samsung()
    {
        await BotClient.SendPhoto(chatId: ChatId, photo: InputFile.FromUri(Resources.SamsungUrl), replyParameters: new ReplyParameters
        {
            MessageId = Message.MessageId
        });
    }

    [HandlerFilter<HaterussianLangEnabledFilter>]
    [HandlerFilter<NotForwardedFromOthersFilter>]
    [MessageReaction(ChatAction.Typing)]
    [MessageHandler("ё|ъ|ы|э")]
    public async Task Palanytsa()
    {
        var replyText = Resources.Palanytsia;

        var msg = await BotClient.SendAnimation(
            chatId: ChatId,
            replyParameters: new ReplyParameters
                {
                    MessageId = Message.MessageId
                },
            caption: replyText,
            animation: InputFile.FromUri(Resources.ItsUaChatVideoUrl),
            parseMode: ParseMode.Markdown);

        await _delayService.DelaySeconds(30);
        await BotClient.TryDeleteMessage(msg);
    }

    [MessageReaction(ChatAction.Typing)]
    [MessageHandler("tesl|тесл")]
    public async Task Tesla()
    {
        var lastTeslaInChat = await _teslaChatCounterService.GetTeslaInChatDate(ChatId);

        if (lastTeslaInChat == null)
        {
            lastTeslaInChat = new TeslaChatCounter
            {
                ChatId = ChatId,
                Date = DateTimeOffset.UtcNow
            };
        }
        else
        {
            var timeFromLastTesla = (DateTimeOffset.UtcNow - lastTeslaInChat.Date).ToString("dd\\.hh\\:mm\\:ss");
            var replyText = string.Format(Resources.TeslaAgain, timeFromLastTesla);

            await BotClient.SendMessage(chatId: ChatId, text: replyText,
                replyParameters: new ReplyParameters
                {
                    MessageId = Message.MessageId
                },
                parseMode: ParseMode.Html);
        }

        lastTeslaInChat.Date = DateTimeOffset.UtcNow;
        await _teslaChatCounterService.AddOrUpdateTeslaInChatDate(lastTeslaInChat);
    }

    [HandlerFilter<NotForwardedFilter>]
    [HandlerFilter<ReplyToOtherUserFilter>]
    [MessageReaction(ChatAction.Typing)]
    [MessageHandler(Consts.TnxWordsRegex)]
    public async Task IncreaseKarma()
    {
        var userStats = await _userManager.GetUserChatStats(Message.ReplyToMessage!.From!.Id, ChatId);

        // If user not exists in db then ignore
        if (userStats == null)
            return;

        userStats.Karma++;
        await _userManager.UpdateUserChatStats(userStats);

        var replyText = string.Format(Resources.KarmaIncrease, userStats.User.UserMention, userStats.Karma);

        var msg = await BotClient.SendMessage(chatId: ChatId, text: replyText, replyParameters: new ReplyParameters
                {
                    MessageId = Message.MessageId
                }, parseMode: ParseMode.Markdown,
            disableNotification: true);

        await _delayService.DelaySeconds(30);
        await BotClient.TryDeleteMessage(msg);
    }

    [HandlerFilter<NotForwardedFilter>]
    [HandlerFilter<ReplyToOtherUserFilter>]
    [MessageReaction(ChatAction.Typing)]
    [MessageHandler("^-$")]
    public async Task DecreaseKarma()
    {
        var userStats = await _userManager.GetUserChatStats(Message.ReplyToMessage!.From!.Id, ChatId);

        // If user not exists in db then ignore
        if (userStats == null)
            return;

        userStats.Karma--;
        await _userManager.UpdateUserChatStats(userStats);

        var replyText = string.Format(Resources.KarmaDecrease, userStats.User.UserMention, userStats.Karma);

        var msg = await BotClient.SendMessage(chatId: ChatId, text: replyText, replyParameters: new ReplyParameters
                {
                    MessageId = Message.MessageId
                }, parseMode: ParseMode.Markdown);

        await _delayService.DelaySeconds(30);
        await BotClient.TryDeleteMessage(msg);
    }

    [MessageReaction(ChatAction.Typing)]
    [MessageHandler("(^топ$|^top$)")]
    public async Task Top()
    {
        // Get all users
        var users = await _userManager.GetAllUsersChatStats(ChatId);

        var replyText = $"*{Resources.AccountsInTheChat} {users.Count()}*\n\n";
        replyText += $"{Resources.TopChatKarma}\n";

        users.OrderByDescending(x => x.Karma)
            .Take(5)
            .ToList()
            .ForEach(x =>
            {
                var karmaPercent = "0";
                if (x.Karma > 0 && x.TotalMessages > 0)
                {
                    karmaPercent = ((float)x.Karma * 100 / x.TotalMessages).ToString("0.00",
                        new NumberFormatInfo { NumberDecimalSeparator = "." });
                }

                replyText += $"`{x.User.UserName}` - {Resources.Karma} `{x.Karma} ({karmaPercent}%)`\n";
            });

        var topMinus3Users = users.OrderBy(x => x.Karma)
            .Where(x => x.Karma < 0)
            .Take(3)
            .OrderBy(x => x.Karma)
            .ToList();

        if (topMinus3Users.Any())
        {
            replyText += $"\n{Resources.TopChatNegativeKarma}\n";

            topMinus3Users.ForEach(x =>
            {
                var karmaPercent = "0";
                if (x.Karma > 0 && x.TotalMessages > 0)
                {
                    karmaPercent = ((float)x.Karma * 100 / x.TotalMessages).ToString("0.00",
                        new NumberFormatInfo { NumberDecimalSeparator = "." });
                }

                replyText += $"`{x.User.UserName}` - {Resources.Karma} `{x.Karma} ({karmaPercent}%)`\n";
            });
        }

        replyText += $"\n{Resources.TopChatActive}\n";

        users.OrderByDescending(x => x.TotalMessages)
            .Take(5)
            .ToList()
            .ForEach(x => { replyText += $"`{x.User.UserName}` - {Resources.Messages} `{x.TotalMessages}`\n"; });

        replyText += $"\n{Resources.TopChatEmotionals}\n";

        users.OrderByDescending(x => x.TotalBadWords)
            .Take(5)
            .ToList()
            .ForEach(x =>
            {
                var BadWordsPercent = "0";
                if (x.TotalBadWords > 0 && x.TotalMessages > 0)
                {
                    BadWordsPercent = ((float)x.TotalBadWords * 100 / x.TotalMessages).ToString("0.00",
                        new NumberFormatInfo { NumberDecimalSeparator = "." });
                }

                replyText += $"`{x.User.UserName}` - {Resources.BadWords} `{x.TotalBadWords} ({BadWordsPercent}%)`\n";
            });

        var topWarnsUsers = users.OrderByDescending(x => x.Warns)
            .Where(x => x.Warns > 0)
            .Take(5)
            .ToList();

        if (topWarnsUsers.Any())
        {
            replyText += $"\n{Resources.TopChatWarns}\n";

            topWarnsUsers.ForEach(x => { replyText += $"`{x.User.UserName}` - {Resources.Warns} `{x.Warns}`\n"; });
        }

        var msg = await BotClient.SendMessage(chatId: ChatId, text: replyText, replyParameters: new ReplyParameters
                {
                    MessageId = Message.MessageId
                },
            parseMode: ParseMode.Markdown);

        await _delayService.DelaySeconds(300);
        await BotClient.TryDeleteMessage(msg);
        await BotClient.TryDeleteMessage(Message);
    }

    [MessageReaction(ChatAction.UploadPhoto)]
    [MessageHandler("(^/cat$|^cat$|^кіт$|^кицька$)")]
    public async Task Cat()
    {
        var carUrl = await _catService.GetRandomCatImageUrl();

        if (carUrl == null)
        {
            var msg = await BotClient.SendMessage(chatId: ChatId, text: Resources.GoneAway, replyParameters: new ReplyParameters
            {
                MessageId = Message.MessageId
            });

            await _delayService.DelaySeconds(30);
            await BotClient.TryDeleteMessage(msg);
            await BotClient.TryDeleteMessage(Message);

            return;
        }

        // Random cat gender
        List<string> variants = Resources.RandomCatGenders
            .Split("|")
            .PickRandom(2)
            .ToList();

        var keyboard = new InlineKeyboardMarkup(new InlineKeyboardButton[]
        {
            InlineKeyboardButton.WithCallbackData("Кіт", $"print|{variants[0]}"),
            InlineKeyboardButton.WithCallbackData("Кітесса", $"print|{variants[1]}"),
        });

        await BotClient.SendPhoto(chatId: ChatId, photo: InputFile.FromUri(carUrl), replyParameters: new ReplyParameters
                {
                    MessageId = Message.MessageId
                }, replyMarkup: keyboard);
    }

    [HandlerFilter<UseChatGptEnabledFilter>]
    [MessageReaction(ChatAction.Typing)]
    [MessageHandler("^кіт ")]
    public async Task ChatGptAsk()
    {
        var inputMessageTest = Message!.Text!["кіт ".Length..];
        var returnMessage = ":)";
    
        if (String.IsNullOrEmpty(inputMessageTest))
        {
            returnMessage = Resources.Empty;
        }

        if (!_aiRequestLimiter.TryAcquire(ChatId, User.Id, out var retryAfter))
        {
            await ReplyAiLimitExceeded(retryAfter);
            return;
        }

        try
        {
            var currentUserName = User.Username ?? User.FirstName ?? User.Id.ToString();
            returnMessage = await _aiResponder.RespondAsync(BuildAiRequest(currentUserName, inputMessageTest));

            if (string.IsNullOrWhiteSpace(returnMessage))
            {
                // Failed request shouldn't burn a daily slot
                _aiRequestLimiter.Release(ChatId, User.Id);
                returnMessage = Resources.OopsIDidntAgain;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "ChatGptAsk DeepSeek call failed");
            _aiRequestLimiter.Release(ChatId, User.Id);
            returnMessage = Resources.OopsIDidntAgain;
        }

        var sentMessage = await BotClient.SendMessage(chatId: ChatId, text: returnMessage!, replyParameters: new ReplyParameters
        {
            MessageId = Message.MessageId
        });

        await _chatMessageRepository.PersistBotSentAsync(sentMessage, returnMessage!);
    }

    [HandlerFilter<UseChatGptEnabledFilter>]
    [MessageReaction(ChatAction.Typing)]
    [MessageHandler("^/roastme(@\\w+)?$")]
    public async Task RoastMe()
    {
        var replyParameters = new ReplyParameters
        {
            MessageId = Message.MessageId
        };

        if (!_roastLimiter.TryAcquire(ChatId, User.Id))
        {
            var limitMessage = await BotClient.SendMessage(chatId: ChatId, text: Resources.RoastMeAlreadyUsed,
                replyParameters: replyParameters);

            await _delayService.DelaySeconds(30);
            await BotClient.TryDeleteMessage(limitMessage);
            await BotClient.TryDeleteMessage(Message);

            return;
        }

        string returnMessage;

        try
        {
            var currentUserName = User.Username ?? User.FirstName ?? User.Id.ToString();
            returnMessage = await _aiResponder.RoastAsync(ChatId, User.Id, currentUserName);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "RoastMe DeepSeek call failed");
            returnMessage = "";
        }

        if (string.IsNullOrWhiteSpace(returnMessage))
        {
            // Failed roast shouldn't burn the daily slot
            _roastLimiter.Release(ChatId, User.Id);
            returnMessage = Resources.OopsIDidntAgain;
        }

        // No parseMode on purpose: plain text, model output may contain stray * or _
        var sentMessage = await BotClient.SendMessage(chatId: ChatId, text: returnMessage, replyParameters: replyParameters);

        await _chatMessageRepository.PersistBotSentAsync(sentMessage, returnMessage);
    }

    [MessageTypeFilter(MessageType.Text)]
    public async Task MessageTrigger()
    {
        if (Message.Text != null)
        {
            var replyText = "";
            var random = new Random();
            var sendRandomMessage = (random.Next(1, 1000) > 985);
            var chatSettings = await _chatSettingsService.GetChatSettings(ChatId);
                
            var isReplyToBot = Message.ReplyToMessage?.From?.Id == BotClient.BotId;

            if (!Message.IsCommand() && chatSettings.SendRandomMessages &&
                (isReplyToBot || sendRandomMessage))
            {
                // Daily limit applies only when the user asked for the reply themselves (replied to the bot).
                // The bot's own random trigger is never limited and doesn't spend the user's slots.
                var isLimited = isReplyToBot && !sendRandomMessage;

                if (isLimited && !_aiRequestLimiter.TryAcquire(ChatId, User.Id, out var retryAfter))
                {
                    await ReplyAiLimitExceeded(retryAfter);
                    return;
                }

                // Is advice from text or use AI
                if (chatSettings.UseChatGpt)
                {
                    try
                    {
                        await BotClient.SendChatAction(ChatId, ChatAction.Typing);

                        var currentUserName = User.Username ?? User.FirstName ?? User.Id.ToString();
                        replyText = await _aiResponder.RespondAsync(BuildAiRequest(currentUserName, Message!.Text!));

                        if (string.IsNullOrWhiteSpace(replyText))
                        {
                            if (isLimited) _aiRequestLimiter.Release(ChatId, User.Id);
                            replyText = Resources.OopsIDidntAgain;
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "MessageTrigger DeepSeek call failed");
                        if (isLimited) _aiRequestLimiter.Release(ChatId, User.Id);
                        replyText = Resources.OopsIDidntAgain;
                    }
                }
                else
                {
                    var advices = AdvicesService.GetWords();
                    replyText = advices.PickRandom();
                }
            }

            if (!string.IsNullOrEmpty(replyText))
            {
                var replyParameters = new ReplyParameters
                {
                    MessageId = Message!.MessageId
                };

                var sentMessage = await BotClient.SendMessage(chatId: ChatId, text: replyText, replyParameters: replyParameters);

                await _chatMessageRepository.PersistBotSentAsync(sentMessage, replyText);
            }
        }
    }

    private AiRequest BuildAiRequest(string userName, string text) =>
        new(ChatId, User.Id, userName, text, Message.MessageId, BuildReplyContext());

    private AiReplyContext? BuildReplyContext()
    {
        var reply = Message.ReplyToMessage;
        if (reply is null) return null;

        var text = reply.Text ?? reply.Caption;
        if (reply.Photo != null) text = $"[image] {text}".TrimEnd();
        else if (reply.Video != null) text = $"[video] {text}".TrimEnd();

        if (string.IsNullOrWhiteSpace(text)) return null;

        var userName = reply.From?.Username ?? reply.From?.FirstName ?? "невідомо хто";
        return new AiReplyContext(reply.From?.Id ?? 0, userName, text, Message.Quote?.Text);
    }

    private async Task ReplyAiLimitExceeded(TimeSpan retryAfter)
    {
        var text = string.Format(Resources.AiRequestLimitExceeded,
            _aiRequestLimiter.Limit,
            AiRequestLimiter.FormatRetryAfter(retryAfter));

        var limitMessage = await BotClient.SendMessage(chatId: ChatId, text: text, replyParameters: new ReplyParameters
        {
            MessageId = Message.MessageId
        });

        // Keep the chat clean: the notice itself shouldn't become spam
        await _delayService.DelaySeconds(30);
        await BotClient.TryDeleteMessage(limitMessage);
    }
}