using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using RudeBot.Models;
using RudeBot.Services;
using RudeBot.Services.Ai;
using RudeBot.Services.UserProfileService;

namespace RudeBot.Tests.Ai;

public class ChatRagToolTests
{
    private const long ChatId = 100;

    private readonly IChatMessageRepository _messages = Substitute.For<IChatMessageRepository>();
    private readonly IUserProfileService _profiles = Substitute.For<IUserProfileService>();

    private static readonly RosterEntry[] Roster =
    {
        new()
        {
            UserId = 7, DisplayName = "John Doe", Aliases = new[] { "johndoe" },
            Karma = 12, Warns = 1, TotalMessages = 340, TotalBadWords = 25,
        },
        new() { UserId = 8, DisplayName = "Petro Petrenko" },
        new() { UserId = 9, DisplayName = "Petro Ivanenko", Aliases = new[] { "petya" } },
    };

    private ChatRagTool CreateTool(int callBudget = 6) =>
        new(ChatId, Roster, _messages, _profiles, NullLogger.Instance, callBudget);

    private static (string Name, JsonNode? Args) Call(string name, params (string Key, object Value)[] args)
    {
        var node = new JsonObject();

        foreach (var (key, value) in args)
        {
            node[key] = value switch
            {
                string s => JsonValue.Create(s),
                int i => JsonValue.Create(i),
                _ => JsonValue.Create(value),
            };
        }

        return (name, node);
    }

    private static string Field(JsonNode response, string name) =>
        response[name]?.ToString() ?? "";

    [Fact]
    public void Functions_DeclaresAllFourFunctions()
    {
        var declarations = CreateTool().Functions;

        Assert.Equal(
            new[] { "get_user_messages", "get_user_profile", "get_user_stats", "search_messages" },
            declarations.Select(d => d.Name).OrderBy(n => n, StringComparer.Ordinal));
        Assert.All(declarations, d => Assert.False(string.IsNullOrWhiteSpace(d.Description)));
        Assert.All(declarations, d => Assert.Equal("object", d.Parameters["type"]?.ToString()));
        Assert.All(declarations, d => Assert.NotEmpty(d.Parameters["properties"]!.AsObject()));
    }

    [Theory]
    [InlineData("get_user_profile", true)]
    [InlineData("get_user_messages", true)]
    [InlineData("get_user_stats", true)]
    [InlineData("search_messages", true)]
    [InlineData("drop_database", false)]
    public void IsContainFunction_RecognisesOnlyOwnFunctions(string name, bool expected)
    {
        Assert.Equal(expected, CreateTool().IsContainFunction(name));
    }

    [Fact]
    public async Task CallAsync_ReturnsProfileForResolvedUser()
    {
        _profiles.GetAsync(ChatId, 7).Returns(new UserChatProfile
        {
            ChatId = ChatId, UserId = 7, UserName = "johndoe",
            Profile = "Любить теслу", UpdatedAt = new DateTime(2026, 7, 1, 10, 30, 0, DateTimeKind.Utc),
        });

        var response = await CreateTool().CallAsync(Call("get_user_profile", ("user_name", "@johndoe")));

        Assert.Equal("John Doe", Field(response, "user_name"));
        Assert.Equal("Любить теслу", Field(response, "profile"));
    }

    [Fact]
    public async Task CallAsync_ReturnsNoProfileWhenDigestHasNotBuiltOneYet()
    {
        _profiles.GetAsync(ChatId, 7).Returns((UserChatProfile?)null);

        var response = await CreateTool().CallAsync(Call("get_user_profile", ("user_name", "johndoe")));

        Assert.Equal("no_profile", Field(response, "error"));
    }

    [Fact]
    public async Task CallAsync_ReturnsStatsFromRosterWithoutTouchingDatabase()
    {
        var response = await CreateTool().CallAsync(Call("get_user_stats", ("user_name", "John Doe")));

        Assert.Equal("12", Field(response, "karma"));
        Assert.Equal("1", Field(response, "warns"));
        Assert.Equal("340", Field(response, "total_messages"));
        Assert.Equal("25", Field(response, "total_bad_words"));
        await _profiles.DidNotReceive().GetAsync(Arg.Any<long>(), Arg.Any<long>());
    }

    [Fact]
    public async Task CallAsync_ReturnsCandidatesForAmbiguousName()
    {
        var response = await CreateTool().CallAsync(Call("get_user_stats", ("user_name", "petro")));

        Assert.Equal("ambiguous", Field(response, "error"));
        Assert.Equal(2, response["candidates"]?.AsArray().Count);
    }

    [Fact]
    public async Task CallAsync_ReturnsKnownUsersForUnknownName()
    {
        var response = await CreateTool().CallAsync(Call("get_user_stats", ("user_name", "хтось")));

        Assert.Equal("not_found", Field(response, "error"));
        Assert.Equal(3, response["known_users"]?.AsArray().Count);
    }

    [Fact]
    public async Task CallAsync_ReturnsUnknownFunctionForUnexpectedName()
    {
        var response = await CreateTool().CallAsync(Call("drop_database"));

        Assert.Equal("unknown_function", Field(response, "error"));
    }

    [Fact]
    public async Task CallAsync_StopsServingDataOnceBudgetIsSpent()
    {
        var tool = CreateTool(callBudget: 2);
        var call = Call("get_user_stats", ("user_name", "John Doe"));

        Assert.Equal("", Field(await tool.CallAsync(call.Name, call.Args), "error"));
        Assert.Equal("", Field(await tool.CallAsync(call.Name, call.Args), "error"));
        Assert.Equal("call_budget_exceeded", Field(await tool.CallAsync(call.Name, call.Args), "error"));
    }

    [Fact]
    public async Task CallAsync_EnforcesBudgetAtomicallyUnderConcurrency()
    {
        var tool = CreateTool(callBudget: 3);
        var call = Call("get_user_stats", ("user_name", "John Doe"));

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => tool.CallAsync(call.Name, call.Args)));

        var succeeded = responses.Count(r => Field(r, "error") == "");
        var exceeded = responses.Count(r => Field(r, "error") == "call_budget_exceeded");

        Assert.Equal(3, succeeded);
        Assert.Equal(7, exceeded);
    }

    [Fact]
    public async Task CallAsync_SwallowsRepositoryFailures()
    {
        _profiles.GetAsync(ChatId, 7).Throws(new InvalidOperationException("db down"));

        var response = await CreateTool().CallAsync(Call("get_user_profile", ("user_name", "johndoe")));

        Assert.Equal("internal", Field(response, "error"));
    }

    [Fact]
    public async Task CallAsync_HandlesMissingArguments()
    {
        var response = await CreateTool().CallAsync("get_user_stats", null);

        Assert.Equal("not_found", Field(response, "error"));
    }

    private static ChatMessage Msg(long userId, string userName, string text, DateTime createdAt) =>
        new() { ChatId = ChatId, UserId = userId, UserName = userName, Text = text, CreatedAt = createdAt };

    [Fact]
    public async Task CallAsync_ReturnsUserMessagesWithDefaultCount()
    {
        var t0 = new DateTime(2026, 7, 1, 12, 0, 0, DateTimeKind.Utc);
        _messages.GetLastNByUserAsync(ChatId, 7, ChatRagTool.DefaultUserMessages, Arg.Any<bool>())
            .Returns(new List<ChatMessage> { Msg(7, "johndoe", "привіт", t0) });

        var response = await CreateTool().CallAsync(Call("get_user_messages", ("user_name", "johndoe")));

        Assert.Equal("John Doe", Field(response, "user_name"));
        var messages = response["messages"]?.AsArray();
        Assert.Single(messages!);
        Assert.Equal("привіт", messages![0]?["text"]?.ToString());
        Assert.Equal("2026-07-01 15:00", messages[0]?["created_at"]?.ToString());
    }

    [Fact]
    public async Task CallAsync_ClampsUserMessageCount()
    {
        _messages.GetLastNByUserAsync(ChatId, 7, Arg.Any<int>(), Arg.Any<bool>()).Returns(new List<ChatMessage>());
        var tool = CreateTool();

        await tool.CallAsync(Call("get_user_messages", ("user_name", "johndoe"), ("count", 999)));
        await tool.CallAsync(Call("get_user_messages", ("user_name", "johndoe"), ("count", 0)));

        await _messages.Received(1).GetLastNByUserAsync(ChatId, 7, ChatRagTool.MaxUserMessages, Arg.Any<bool>());
        await _messages.Received(1).GetLastNByUserAsync(ChatId, 7, 1, Arg.Any<bool>());
    }

    [Fact]
    public async Task CallAsync_TruncatesLongMessageText()
    {
        var longText = new string('я', ChatRagTool.MaxTextLength + 50);
        _messages.GetLastNByUserAsync(ChatId, 7, Arg.Any<int>(), Arg.Any<bool>())
            .Returns(new List<ChatMessage> { Msg(7, "johndoe", longText, DateTime.UtcNow) });

        var response = await CreateTool().CallAsync(Call("get_user_messages", ("user_name", "johndoe")));

        var text = response["messages"]?.AsArray()[0]?["text"]?.ToString();
        Assert.Equal(ChatRagTool.MaxTextLength + 1, text!.Length);
        Assert.EndsWith("…", text);
    }

    private void SearchReturns(params ChatMessage[] hits)
    {
        _messages.SearchAsync(Arg.Any<long>(), Arg.Any<ChatMessageSearch>()).Returns(hits.ToList());
        _messages.GetAroundAsync(Arg.Any<ChatMessage>(), Arg.Any<int>(), Arg.Any<TimeSpan>()).Returns(new List<ChatMessage>());
    }

    private ChatMessageSearch LastSearch() =>
        (ChatMessageSearch)_messages.ReceivedCalls()
            .Last(c => c.GetMethodInfo().Name == nameof(IChatMessageRepository.SearchAsync)).GetArguments()[1]!;

    private static JsonNode Args(string json) => JsonNode.Parse(json)!;

    [Fact]
    public async Task Search_ReturnsHitWithNeighboursInOneFragment()
    {
        var t0 = new DateTime(2026, 7, 1, 9, 15, 0, DateTimeKind.Utc);
        var before = Msg(999999, "colduser", "що купив?", t0.AddMinutes(-1));
        var hit = Msg(8, "petro", "теслу", t0);
        var secondHit = Msg(8, "petro", "тесла топ", t0.AddMinutes(1));
        (before.Id, hit.Id, secondHit.Id) = (1, 2, 3);
        SearchReturns(hit, secondHit);
        _messages.GetAroundAsync(hit, Arg.Any<int>(), Arg.Any<TimeSpan>()).Returns(new List<ChatMessage> { before, secondHit });

        var response = await CreateTool().CallAsync("search_messages", Args("""{"keywords":["тесла"]}"""));

        Assert.Equal("2", Field(response, "found"));
        var fragment = Assert.Single(response["fragments"]!.AsArray())!.AsArray();
        Assert.Equal(new[] { "що купив?", "теслу", "тесла топ" }, fragment.Select(m => Field(m!, "text")));
        Assert.Equal(new[] { "false", "true", "true" }, fragment.Select(m => Field(m!, "match")));
        Assert.Equal("colduser", Field(fragment[0]!, "user_name"));
        Assert.Equal("Petro Petrenko", Field(fragment[1]!, "user_name"));
        Assert.Equal("2026-07-01 12:15", Field(fragment[1]!, "created_at"));
    }

    [Fact]
    public async Task Search_PassesAllFiltersToRepository()
    {
        SearchReturns();
        var tool = new ChatRagTool(ChatId, Roster, _messages, _profiles, NullLogger.Instance, currentMessageId: 55);

        await tool.CallAsync("search_messages", Args(
            """{"keywords":["тесла","купив машину"],"user_name":"johndoe","date_from":"2026-07-01","date_to":"2026-07-01","count":999}"""));

        var search = LastSearch();
        Assert.Equal(new[] { "тесл", "купив", "машин" }, search.Terms);
        Assert.Equal(7, search.UserId);
        Assert.Equal(new DateTime(2026, 6, 30, 21, 0, 0), search.FromUtc);
        Assert.Equal(new DateTime(2026, 7, 1, 21, 0, 0), search.ToUtc);
        Assert.Equal(55, search.ExcludeMessageId);
        Assert.Equal(ChatRagTool.MaxSearchResults, search.Count);
        await _messages.DidNotReceive().SearchAsync(Arg.Is<long>(id => id != ChatId), Arg.Any<ChatMessageSearch>());
    }

    [Fact]
    public async Task Search_ByDateOnly_ReturnsChronologicalFeed()
    {
        var t0 = DateTime.UtcNow;
        SearchReturns(Msg(8, "petro", "друге", t0), Msg(8, "petro", "перше", t0.AddMinutes(-5)));

        var response = await CreateTool().CallAsync("search_messages", Args("""{"date_from":"2026-07-01"}"""));

        var fragment = Assert.Single(response["fragments"]!.AsArray())!.AsArray();
        Assert.Equal(new[] { "перше", "друге" }, fragment.Select(m => Field(m!, "text")));
        await _messages.DidNotReceive().GetAroundAsync(Arg.Any<ChatMessage>(), Arg.Any<int>(), Arg.Any<TimeSpan>());
    }

    [Theory]
    [InlineData("""{"keywords":["  "]}""", "empty_query")]
    [InlineData("""{}""", "empty_query")]
    [InlineData("""{"keywords":["тесла"],"date_from":"вчора"}""", "bad_date")]
    [InlineData("""{"keywords":["тесла"],"user_name":"хтось"}""", "not_found")]
    public async Task Search_RejectsBadArguments(string args, string error)
    {
        var response = await CreateTool().CallAsync("search_messages", Args(args));

        Assert.Equal(error, Field(response, "error"));
        await _messages.DidNotReceive().SearchAsync(Arg.Any<long>(), Arg.Any<ChatMessageSearch>());
    }

    [Fact]
    public async Task Search_AcceptsKeywordsAsPlainString()
    {
        SearchReturns();

        await CreateTool().CallAsync("search_messages", Args("""{"keywords":"тесла, зп"}"""));

        Assert.Equal(new[] { "тесл", "зп" }, LastSearch().Terms);
    }
}

internal static class ChatRagToolTestExtensions
{
    public static Task<JsonNode> CallAsync(this ChatRagTool tool, (string Name, JsonNode? Args) call) =>
        tool.CallAsync(call.Name, call.Args);
}
