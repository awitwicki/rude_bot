using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using RudeBot.Services.Ai;

namespace RudeBot.Tests.Ai;

public class DeepSeekClientTests
{
    private class FakeHandler : HttpMessageHandler
    {
        private readonly Queue<(HttpStatusCode Status, string Body)> _responses = new();

        public List<JsonNode> Requests { get; } = new();
        public List<HttpRequestMessage> RawRequests { get; } = new();

        public void Enqueue(string body, HttpStatusCode status = HttpStatusCode.OK) => _responses.Enqueue((status, body));

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RawRequests.Add(request);
            Requests.Add(JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!);

            var (status, body) = _responses.Dequeue();

            return new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
        }
    }

    private class FakeToolSet : IAiToolSet
    {
        public List<(string Name, JsonNode? Args)> Calls { get; } = new();

        public IReadOnlyList<AiFunctionDefinition> Functions { get; } = new List<AiFunctionDefinition>
        {
            new("get_user_stats", "stats", new JsonObject { ["type"] = "object" }),
        };

        public Task<JsonNode> CallAsync(string name, JsonNode? args, CancellationToken cancellationToken = default)
        {
            Calls.Add((name, args));
            return Task.FromResult<JsonNode>(new JsonObject { ["karma"] = 12, ["name"] = "Петро" });
        }
    }

    private readonly FakeHandler _handler = new();

    private DeepSeekClient CreateClient(string? apiKey = "key", string? model = "test-model") =>
        new(new HttpClient(_handler), apiKey, model);

    private static string TextResponse(string text) =>
        new JsonObject
        {
            ["choices"] = new JsonArray
            {
                new JsonObject { ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = text } },
            },
        }.ToJsonString();

    private static string ToolCallResponse(string id, string name, string arguments) =>
        new JsonObject
        {
            ["choices"] = new JsonArray
            {
                new JsonObject
                {
                    ["message"] = new JsonObject
                    {
                        ["role"] = "assistant",
                        ["content"] = "",
                        ["tool_calls"] = new JsonArray
                        {
                            new JsonObject
                            {
                                ["id"] = id,
                                ["type"] = "function",
                                ["function"] = new JsonObject { ["name"] = name, ["arguments"] = arguments },
                            },
                        },
                    },
                },
            },
        }.ToJsonString();

    [Fact]
    public async Task CompleteAsync_SendsPromptAndReturnsText()
    {
        _handler.Enqueue(TextResponse("няв"));

        var result = await CreateClient().CompleteAsync("привіт");

        Assert.Equal("няв", result);

        var request = Assert.Single(_handler.Requests);
        Assert.Equal("test-model", request["model"]?.ToString());
        Assert.Equal("user", request["messages"]?[0]?["role"]?.ToString());
        Assert.Equal("привіт", request["messages"]?[0]?["content"]?.ToString());
        Assert.Equal("disabled", request["thinking"]?["type"]?.ToString());
        Assert.Null(request["tools"]);

        var raw = _handler.RawRequests[0];
        Assert.Equal("https://api.deepseek.com/chat/completions", raw.RequestUri!.ToString());
        Assert.Equal("Bearer", raw.Headers.Authorization!.Scheme);
        Assert.Equal("key", raw.Headers.Authorization.Parameter);
    }

    [Fact]
    public async Task CompleteAsync_UsesDefaultModelWhenNotConfigured()
    {
        _handler.Enqueue(TextResponse("ok"));

        await CreateClient(model: null).CompleteAsync("привіт");

        Assert.Equal(DeepSeekClient.DefaultModel, _handler.Requests[0]["model"]?.ToString());
    }

    [Fact]
    public async Task CompleteAsync_WithoutApiKey_ThrowsWithoutCallingApi()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => CreateClient(apiKey: "").CompleteAsync("привіт"));

        Assert.Empty(_handler.Requests);
    }

    [Fact]
    public async Task CompleteAsync_OnHttpError_Throws()
    {
        _handler.Enqueue("{\"error\":{\"message\":\"Insufficient Balance\"}}", HttpStatusCode.PaymentRequired);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => CreateClient().CompleteAsync("привіт"));

        Assert.Contains("402", ex.Message);
    }

    [Fact]
    public async Task CompleteAsync_RunsToolCallAndFeedsResultBack()
    {
        _handler.Enqueue(ToolCallResponse("call-1", "get_user_stats", "{\"user_name\":\"johndoe\"}"));
        _handler.Enqueue(TextResponse("у нього 12 карми"));
        var tools = new FakeToolSet();

        var result = await CreateClient().CompleteAsync("скільки карми у johndoe?", tools);

        Assert.Equal("у нього 12 карми", result);

        var call = Assert.Single(tools.Calls);
        Assert.Equal("get_user_stats", call.Name);
        Assert.Equal("johndoe", call.Args?["user_name"]?.ToString());

        Assert.Equal(2, _handler.Requests.Count);
        Assert.Equal("get_user_stats", _handler.Requests[0]["tools"]?[0]?["function"]?["name"]?.ToString());

        var followUp = _handler.Requests[1]["messages"]!.AsArray();
        Assert.Equal(3, followUp.Count);
        Assert.Equal("assistant", followUp[1]?["role"]?.ToString());
        Assert.Equal("call-1", followUp[1]?["tool_calls"]?[0]?["id"]?.ToString());
        Assert.Equal("tool", followUp[2]?["role"]?.ToString());
        Assert.Equal("call-1", followUp[2]?["tool_call_id"]?.ToString());
        Assert.Equal("{\"karma\":12,\"name\":\"Петро\"}", followUp[2]?["content"]?.ToString());
    }

    [Fact]
    public async Task CompleteAsync_PassesNullArgsWhenModelSendsBrokenJson()
    {
        _handler.Enqueue(ToolCallResponse("call-1", "get_user_stats", "{not json"));
        _handler.Enqueue(TextResponse("ok"));
        var tools = new FakeToolSet();

        await CreateClient().CompleteAsync("привіт", tools);

        Assert.Null(Assert.Single(tools.Calls).Args);
    }

    [Fact]
    public async Task CompleteAsync_StopsToolLoopAfterMaxRounds()
    {
        for (var i = 0; i <= DeepSeekClient.MaxToolRounds; i++)
        {
            _handler.Enqueue(ToolCallResponse($"call-{i}", "get_user_stats", "{}"));
        }

        var tools = new FakeToolSet();

        var result = await CreateClient().CompleteAsync("привіт", tools);

        Assert.Equal("", result);
        Assert.Equal(DeepSeekClient.MaxToolRounds, tools.Calls.Count);
        Assert.Equal(DeepSeekClient.MaxToolRounds + 1, _handler.Requests.Count);
        Assert.Equal("none", _handler.Requests[^1]["tool_choice"]?.ToString());
    }
}
