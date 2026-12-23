using NSubstitute;
using RudeBot.Domain.Interfaces;
using RudeBot.Handlers;
using RudeBot.Managers;
using RudeBot.Models;
using RudeBot.Services;
using RudeBot.Services.UserProfileService;
using RudeBot.Services.Ai;
using RudeBot.Services.RoastLimiter;
using RudeBot.Services.AiRequestLimiter;
using Telegram.Bot;
using Telegram.Bot.Requests;
using Telegram.Bot.Types;
using Microsoft.Extensions.Logging;

namespace RudeBot.Tests.HandlersTests;

public class BotHandlerTests
{
    private readonly IUserManager _userManager;
    private readonly IChatSettingsService _chatSettingsService;
    private readonly ITeslaChatCounterService _teslaChatCounterService;
    private readonly ICatService _catService;
    private readonly ITxtWordsDataset _advicesService;
    private readonly IDelayService _delayService;
    private readonly IChatMessageRepository _chatMessageRepository;
    private readonly IUserProfileService _userProfileService;
    private readonly IAiResponder _aiResponder;
    private readonly IRoastLimiter _roastLimiter;
    private readonly IAiRequestLimiter _aiRequestLimiter;
    private readonly ITelegramBotClient _telegramBotClient;
    private readonly ILogger<BotHandler> _logger;

    public BotHandlerTests()
    {
        _userManager = Substitute.For<IUserManager>();
        _chatSettingsService = Substitute.For<IChatSettingsService>();
        _teslaChatCounterService = Substitute.For<ITeslaChatCounterService>();
        _catService = Substitute.For<ICatService>();
        _advicesService = Substitute.For<ITxtWordsDataset>();
        _delayService = Substitute.For<IDelayService>();
        _chatMessageRepository = Substitute.For<IChatMessageRepository>();
        _userProfileService = Substitute.For<IUserProfileService>();
        _aiResponder = Substitute.For<IAiResponder>();
        _roastLimiter = Substitute.For<IRoastLimiter>();
        _aiRequestLimiter = Substitute.For<IAiRequestLimiter>();
        _aiRequestLimiter.Limit.Returns(10);
        _logger = Substitute.For<ILogger<BotHandler>>();
        _userProfileService.ListForChatAsync(Arg.Any<long>())
            .Returns(new List<RudeBot.Models.UserChatProfile>());
        _userProfileService.GetAsync(Arg.Any<long>(), Arg.Any<long>())
            .Returns((RudeBot.Models.UserChatProfile?)null);
        _telegramBotClient = Substitute.For<ITelegramBotClient>();

        _delayService.DelaySeconds(Arg.Any<int>())
            .Returns(Task.Delay(1));
    }
    
    [Fact]
    public async Task HandlePalanytsa_WithSettingsHaterussianLangAndForwardSelfMessage_ShouldNotifyAboutChatRules()
    {
        // Arrange
        _chatSettingsService.GetChatSettings(Arg.Any<long>())
            .Returns(Task.FromResult(new ChatSettings { HaterussianLang = true }));

        var handler = new BotHandler(_userManager,
            _chatSettingsService,
            _teslaChatCounterService,
            _catService,
            _advicesService,
            _delayService,
            _chatMessageRepository,
            _userProfileService,
            _aiResponder,
            _roastLimiter,
            _aiRequestLimiter,
            _logger)
        {
            BotClient = _telegramBotClient,
            Update = new Update {
                Id = 1,
                Message = new Message {
                    Id = 1, Chat = new Chat { Id = 1 },
                    From = new User { Id = 1 },
                    ForwardOrigin = new MessageOriginUser { SenderUser = new User { Id = 1 }}
                }
            }
        };

        // Act
        await handler.Palanytsa();

        // Assert
        await _telegramBotClient.Received().SendRequest(
            Arg.Any<SendAnimationRequest>()
        );
    }
    
    [Fact]
    public async Task HandlePalanytsa_WithSettingsHaterussianLang_ShouldNotifyAboutChatRules()
    {
        // Arrange
        _chatSettingsService.GetChatSettings(Arg.Any<long>())
            .Returns(Task.FromResult(new ChatSettings { HaterussianLang = true }));

        var handler = new BotHandler(_userManager,
            _chatSettingsService,
            _teslaChatCounterService,
            _catService,
            _advicesService,
            _delayService,
            _chatMessageRepository,
            _userProfileService,
            _aiResponder,
            _roastLimiter,
            _aiRequestLimiter,
            _logger)
        {
            BotClient = _telegramBotClient,
            Update = new Update {
                Id = 1,
                Message = new Message {
                    Id = 1, Chat = new Chat { Id = 1 },
                    From = new User { Id = 1 }
                }
            }
        };

        // Act
        await handler.Palanytsa();

        // Assert
        await _telegramBotClient.Received().SendRequest(
            Arg.Any<SendAnimationRequest>()
        );
    }
    
    [Fact]
    public async Task Karma_NoProfileExists_RepliesWithStatsOnly()
    {
        _userManager.GetUserChatStats(42, 1).Returns(new UserChatStats
        {
            Id = 42,
            ChatId = 1,
            UserId = 42,
            User = new TelegramUser { Id = 42, UserMention = "@alice", UserName = "alice" },
            Karma = 5,
            Warns = 0,
            TotalMessages = 100,
            TotalBadWords = 3,
        });
        _userProfileService.GetAsync(1, 42).Returns((RudeBot.Models.UserChatProfile?)null);

        var handler = new BotHandler(_userManager,
            _chatSettingsService,
            _teslaChatCounterService,
            _catService,
            _advicesService,
            _delayService,
            _chatMessageRepository,
            _userProfileService,
            _aiResponder,
            _roastLimiter,
            _aiRequestLimiter,
            _logger)
        {
            BotClient = _telegramBotClient,
            Update = new Update {
                Id = 1,
                Message = new Message {
                    Id = 7, Chat = new Chat { Id = 1 },
                    From = new User { Id = 42 },
                    Text = "карма"
                }
            }
        };

        await handler.Karma();

        await _telegramBotClient.Received(1).SendRequest(
            Arg.Is<SendMessageRequest>(r =>
                r.Text.Contains("@alice") &&
                r.Text.Contains("Карма") &&
                !r.Text.Contains(RudeBot.Domain.Resources.Resources.MyProfileEmpty)));
    }

    [Fact]
    public async Task Karma_ProfileExists_RepliesWithStatsAndProfile()
    {
        _userManager.GetUserChatStats(42, 1).Returns(new UserChatStats
        {
            Id = 42,
            ChatId = 1,
            UserId = 42,
            User = new TelegramUser { Id = 42, UserMention = "@alice", UserName = "alice" },
            Karma = 5,
            Warns = 0,
            TotalMessages = 100,
            TotalBadWords = 3,
        });
        _userProfileService.GetAsync(1, 42).Returns(new RudeBot.Models.UserChatProfile
        {
            ChatId = 1,
            UserId = 42,
            UserName = "alice",
            Profile = "Має пса Бобіка.",
            UpdatedAt = new DateTime(2026, 5, 7),
        });

        var handler = new BotHandler(_userManager,
            _chatSettingsService,
            _teslaChatCounterService,
            _catService,
            _advicesService,
            _delayService,
            _chatMessageRepository,
            _userProfileService,
            _aiResponder,
            _roastLimiter,
            _aiRequestLimiter,
            _logger)
        {
            BotClient = _telegramBotClient,
            Update = new Update {
                Id = 1,
                Message = new Message {
                    Id = 7, Chat = new Chat { Id = 1 },
                    From = new User { Id = 42 },
                    Text = "карма"
                }
            }
        };

        await handler.Karma();

        await _telegramBotClient.Received(1).SendRequest(
            Arg.Is<SendMessageRequest>(r =>
                r.Text.Contains("@alice") &&
                r.Text.Contains("Карма") &&
                r.Text.Contains("Має пса Бобіка.") &&
                r.Text.Contains("07.05.2026")));
    }

    [Fact]
    public async Task Karma_ProfileWithMarkdownChars_EscapesThemBeforeSending()
    {
        _userManager.GetUserChatStats(42, 1).Returns(new UserChatStats
        {
            Id = 42,
            ChatId = 1,
            UserId = 42,
            User = new TelegramUser { Id = 42, UserMention = "@alice", UserName = "alice" },
            Karma = 0,
            Warns = 0,
            TotalMessages = 1,
            TotalBadWords = 0,
        });
        _userProfileService.GetAsync(1, 42).Returns(new RudeBot.Models.UserChatProfile
        {
            ChatId = 1,
            UserId = 42,
            UserName = "alice",
            Profile = "Любить _підкреслення_ і *зірочки* та `код` і [дужки].",
            UpdatedAt = new DateTime(2026, 5, 7),
        });

        var handler = new BotHandler(_userManager,
            _chatSettingsService,
            _teslaChatCounterService,
            _catService,
            _advicesService,
            _delayService,
            _chatMessageRepository,
            _userProfileService,
            _aiResponder,
            _roastLimiter,
            _aiRequestLimiter,
            _logger)
        {
            BotClient = _telegramBotClient,
            Update = new Update {
                Id = 1,
                Message = new Message {
                    Id = 7, Chat = new Chat { Id = 1 },
                    From = new User { Id = 42 },
                    Text = "карма"
                }
            }
        };

        await handler.Karma();

        await _telegramBotClient.Received(1).SendRequest(
            Arg.Is<SendMessageRequest>(r =>
                r.Text.Contains("\\_підкреслення\\_") &&
                r.Text.Contains("\\*зірочки\\*") &&
                r.Text.Contains("\\`код\\`") &&
                r.Text.Contains("\\[дужки]")));
    }

    [Fact]
    public async Task MessageTrigger_WhenSendRandomMessagesOff_AndReplyingToBot_ShouldNotSendMessage()
    {
        // Arrange
        const long botId = 999L;
        _telegramBotClient.BotId.Returns(botId);
        _chatSettingsService.GetChatSettings(Arg.Any<long>())
            .Returns(Task.FromResult(new ChatSettings { SendRandomMessages = false }));

        // Ensure the failing (pre-fix) path doesn't NRE on .PickRandom() before our assertion runs.
        _advicesService.GetWords().Returns(new List<string> { "any advice" });

        var handler = new BotHandler(_userManager,
            _chatSettingsService,
            _teslaChatCounterService,
            _catService,
            _advicesService,
            _delayService,
            _chatMessageRepository,
            _userProfileService,
            _aiResponder,
            _roastLimiter,
            _aiRequestLimiter,
            _logger)
        {
            BotClient = _telegramBotClient,
            Update = new Update {
                Id = 1,
                Message = new Message {
                    Id = 1,
                    Chat = new Chat { Id = 1 },
                    From = new User { Id = 1 },
                    Text = "hello bot",
                    ReplyToMessage = new Message {
                        Id = 0,
                        Chat = new Chat { Id = 1 },
                        From = new User { Id = botId }
                    }
                }
            }
        };

        // Act
        await handler.MessageTrigger();

        // Assert
        await _telegramBotClient.DidNotReceive().SendRequest(
            Arg.Any<SendMessageRequest>(),
            Arg.Any<CancellationToken>()
        );
    }

    private BotHandler CreateRoastMeHandler() => new(_userManager,
        _chatSettingsService,
        _teslaChatCounterService,
        _catService,
        _advicesService,
        _delayService,
        _chatMessageRepository,
        _userProfileService,
        _aiResponder,
        _roastLimiter,
        _aiRequestLimiter,
        _logger)
    {
        BotClient = _telegramBotClient,
        Update = new Update {
            Id = 1,
            Message = new Message {
                Id = 1,
                Chat = new Chat { Id = 1 },
                From = new User { Id = 7, Username = "vasya" },
                Text = "/roastme"
            }
        }
    };

    [Fact]
    public async Task RoastMe_FirstTimeToday_SendsRoast()
    {
        // Arrange
        _roastLimiter.TryAcquire(1, 7).Returns(true);
        _aiResponder.RoastAsync(1, 7, "vasya", Arg.Any<CancellationToken>()).Returns("засмажений");

        // Act
        await CreateRoastMeHandler().RoastMe();

        // Assert
        await _telegramBotClient.Received(1).SendRequest(
            Arg.Is<SendMessageRequest>(r => r.Text == "засмажений" && r.ParseMode == default),
            Arg.Any<CancellationToken>());
        _roastLimiter.DidNotReceive().Release(Arg.Any<long>(), Arg.Any<long>());
    }

    [Fact]
    public async Task RoastMe_AlreadyUsedToday_DoesNotCallAi()
    {
        // Arrange
        _roastLimiter.TryAcquire(1, 7).Returns(false);

        // Act
        await CreateRoastMeHandler().RoastMe();

        // Assert
        await _aiResponder.DidNotReceive().RoastAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _telegramBotClient.Received(1).SendRequest(
            Arg.Is<SendMessageRequest>(r => r.Text == RudeBot.Domain.Resources.Resources.RoastMeAlreadyUsed),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RoastMe_AiFails_ReleasesSlot()
    {
        // Arrange
        _roastLimiter.TryAcquire(1, 7).Returns(true);
        _aiResponder.RoastAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<string>(_ => throw new HttpRequestException("boom"));

        // Act
        await CreateRoastMeHandler().RoastMe();

        // Assert
        _roastLimiter.Received(1).Release(1, 7);
        await _telegramBotClient.Received(1).SendRequest(
            Arg.Is<SendMessageRequest>(r => r.Text == RudeBot.Domain.Resources.Resources.OopsIDidntAgain),
            Arg.Any<CancellationToken>());
    }

    private BotHandler CreateAiHandler(string text, long? replyToUserId = null) => new(_userManager,
        _chatSettingsService,
        _teslaChatCounterService,
        _catService,
        _advicesService,
        _delayService,
        _chatMessageRepository,
        _userProfileService,
        _aiResponder,
        _roastLimiter,
        _aiRequestLimiter,
        _logger)
    {
        BotClient = _telegramBotClient,
        Update = new Update {
            Id = 1,
            Message = new Message {
                Id = 1,
                Chat = new Chat { Id = 1 },
                From = new User { Id = 7, Username = "vasya" },
                Text = text,
                ReplyToMessage = replyToUserId is null ? null : new Message {
                    Id = 0,
                    Chat = new Chat { Id = 1 },
                    From = new User { Id = replyToUserId.Value }
                }
            }
        }
    };

    private void AiLimiterAllows() =>
        _aiRequestLimiter.TryAcquire(1, 7, out Arg.Any<TimeSpan>()).Returns(true);

    private void AiLimiterRejects(TimeSpan retryAfter) =>
        _aiRequestLimiter.TryAcquire(1, 7, out Arg.Any<TimeSpan>()).Returns(x =>
        {
            x[2] = retryAfter;
            return false;
        });

    [Fact]
    public async Task ChatGptAsk_WithinLimit_SendsAiReply()
    {
        // Arrange
        AiLimiterAllows();
        _aiResponder.RespondAsync(new AiRequest(1, 7, "vasya", "як справи", 1), Arg.Any<CancellationToken>()).Returns("няв");

        // Act
        await CreateAiHandler("кіт як справи").ChatGptAsk();

        // Assert
        await _telegramBotClient.Received(1).SendRequest(
            Arg.Is<SendMessageRequest>(r => r.Text == "няв"),
            Arg.Any<CancellationToken>());
        _aiRequestLimiter.DidNotReceive().Release(Arg.Any<long>(), Arg.Any<long>());
    }

    [Fact]
    public async Task ChatGptAsk_LimitExceeded_DoesNotCallAiAndTellsHowLongToWait()
    {
        // Arrange
        AiLimiterRejects(new TimeSpan(5, 12, 0));

        // Act
        await CreateAiHandler("кіт як справи").ChatGptAsk();

        // Assert
        await _aiResponder.DidNotReceive().RespondAsync(Arg.Any<AiRequest>(), Arg.Any<CancellationToken>());
        await _telegramBotClient.Received(1).SendRequest(
            Arg.Is<SendMessageRequest>(r => r.Text.Contains("10") && r.Text.Contains("5 год 12 хв")),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ChatGptAsk_AiFails_ReleasesSlot()
    {
        // Arrange
        AiLimiterAllows();
        _aiResponder.RespondAsync(Arg.Any<AiRequest>(), Arg.Any<CancellationToken>())
            .Returns<string>(_ => throw new HttpRequestException("boom"));

        // Act
        await CreateAiHandler("кіт як справи").ChatGptAsk();

        // Assert
        _aiRequestLimiter.Received(1).Release(1, 7);
        await _telegramBotClient.Received(1).SendRequest(
            Arg.Is<SendMessageRequest>(r => r.Text == RudeBot.Domain.Resources.Resources.OopsIDidntAgain),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MessageTrigger_ReplyToBot_LimitExceeded_DoesNotCallAiAndTellsHowLongToWait()
    {
        // Arrange
        const long botId = 999L;
        _telegramBotClient.BotId.Returns(botId);
        _chatSettingsService.GetChatSettings(Arg.Any<long>())
            .Returns(Task.FromResult(new ChatSettings { SendRandomMessages = true, UseChatGpt = true }));
        AiLimiterRejects(TimeSpan.FromMinutes(40));
        _aiResponder.RespondAsync(Arg.Any<AiRequest>(), Arg.Any<CancellationToken>())
            .Returns("няв");

        // Act: the 1.5% random trigger legitimately bypasses the limit, so retry until we hit the limited path
        for (var attempt = 0; attempt < 20; attempt++)
        {
            _telegramBotClient.ClearReceivedCalls();
            _aiResponder.ClearReceivedCalls();

            await CreateAiHandler("а що скажеш?", replyToUserId: botId).MessageTrigger();

            if (!_aiResponder.ReceivedCalls().Any()) break;
        }

        // Assert
        await _aiResponder.DidNotReceive().RespondAsync(Arg.Any<AiRequest>(), Arg.Any<CancellationToken>());
        await _telegramBotClient.Received(1).SendRequest(
            Arg.Is<SendMessageRequest>(r => r.Text.Contains("40 хв")),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MessageTrigger_ReplyToBot_WithinLimit_SendsAiReply()
    {
        // Arrange
        const long botId = 999L;
        _telegramBotClient.BotId.Returns(botId);
        _chatSettingsService.GetChatSettings(Arg.Any<long>())
            .Returns(Task.FromResult(new ChatSettings { SendRandomMessages = true, UseChatGpt = true }));
        AiLimiterAllows();
        _aiResponder.RespondAsync(new AiRequest(1, 7, "vasya", "а що скажеш?", 1), Arg.Any<CancellationToken>()).Returns("няв");

        // Act
        await CreateAiHandler("а що скажеш?", replyToUserId: botId).MessageTrigger();

        // Assert
        await _telegramBotClient.Received(1).SendRequest(
            Arg.Is<SendMessageRequest>(r => r.Text == "няв"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ChatGptAsk_PassesRepliedMessageAndStripsOnlyThePrefix()
    {
        AiLimiterAllows();
        _aiResponder.RespondAsync(Arg.Any<AiRequest>(), Arg.Any<CancellationToken>()).Returns("няв");
        var handler = CreateAiHandler("кіт чий кіт кращий?", replyToUserId: 8);
        handler.Update.Message!.ReplyToMessage!.From!.Username = "petro";
        handler.Update.Message.ReplyToMessage.Text = "мій кіт кращий";

        await handler.ChatGptAsk();

        await _aiResponder.Received(1).RespondAsync(
            new AiRequest(1, 7, "vasya", "чий кіт кращий?", 1, new AiReplyContext(8, "petro", "мій кіт кращий")),
            Arg.Any<CancellationToken>());
    }
}
