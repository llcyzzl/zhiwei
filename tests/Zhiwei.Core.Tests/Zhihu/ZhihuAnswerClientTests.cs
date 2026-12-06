using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Zhiwei.Core.Contracts;
using Zhiwei.Core.Zhihu;

namespace Zhiwei.Core.Tests.Zhihu;

/// <summary>
/// <see cref="ZhihuAnswerClient"/> 单测：请求 URL/方法/鉴权头/时间戳/请求体形状、SSE 分块解析顺序、
/// 来源并行搜索与 <see cref="IZhihuAnswerClient.LastSources"/> 时序、流中错误、取消与超时。
/// 全部通过假 <see cref="HttpMessageHandler"/> 与内存流完成，不触网、不耗额度。
/// </summary>
public sealed class ZhihuAnswerClientTests
{
    private const string Secret = "test-secret-value";

    [Fact]
    public async Task StreamAnswerAsync_SendsExpectedRequest()
    {
        var handler = FakeHttpMessageHandler.SseChunks(SseLines(
            """{"choices":[{"index":0,"delta":{},"finish_reason":"stop"}]}""",
            "[DONE]"));
        using var http = new HttpClient(handler);
        var client = new ZhihuAnswerClient(http, new StubSecretStore(Secret));

        await DrainAsync(client);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://developer.zhihu.com/v1/chat/completions", request.RequestUri!.AbsoluteUri);
        Assert.Equal("Bearer " + Secret, request.Header("Authorization"));
        Assert.Contains("text/event-stream", request.Header("Accept"));
        Assert.Contains("application/json", request.ContentHeader("Content-Type"));

        var timestamp = long.Parse(request.Header("X-Request-Timestamp")!, CultureInfo.InvariantCulture);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        Assert.InRange(timestamp, now - 60, now + 60);

        using var body = JsonDocument.Parse(request.Body!);
        var root = body.RootElement;
        Assert.Equal(["model", "messages", "stream"], root.EnumerateObject().Select(property => property.Name).ToArray());
        Assert.Equal("zhida-fast-1p5", root.GetProperty("model").GetString());
        Assert.True(root.GetProperty("stream").GetBoolean());

        var messages = root.GetProperty("messages");
        Assert.Equal(2, messages.GetArrayLength());
        Assert.Equal("system", messages[0].GetProperty("role").GetString());
        Assert.Contains("划词助手", messages[0].GetProperty("content").GetString());
        Assert.Equal("user", messages[1].GetProperty("role").GetString());
        var userContent = messages[1].GetProperty("content").GetString();
        Assert.Contains("什么是泛型？", userContent);
        Assert.Contains("模式：Fast（快速回答）", userContent);
    }

    [Fact]
    public async Task StreamAnswerAsync_ThinkingModel_UsesThinkingModelName()
    {
        var handler = FakeHttpMessageHandler.SseChunks(SseLines(
            """{"choices":[{"index":0,"delta":{},"finish_reason":"stop"}]}"""));
        using var http = new HttpClient(handler);
        var client = new ZhihuAnswerClient(http, new StubSecretStore(Secret));

        await DrainAsync(client, model: AnswerModel.Thinking);

        var request = Assert.Single(handler.Requests);
        using var body = JsonDocument.Parse(request.Body!);
        Assert.Equal("zhida-thinking-1p5", body.RootElement.GetProperty("model").GetString());
        var userContent = body.RootElement.GetProperty("messages")[1].GetProperty("content").GetString();
        Assert.Contains("模式：Thinking（深度思考）", userContent);
    }

    [Fact]
    public async Task StreamAnswerAsync_HistoryMappedIntoMessages()
    {
        var handler = FakeHttpMessageHandler.SseChunks(SseLines(
            """{"choices":[{"index":0,"delta":{},"finish_reason":"stop"}]}"""));
        using var http = new HttpClient(handler);
        var client = new ZhihuAnswerClient(http, new StubSecretStore(Secret));
        var history = new List<AnswerTurn>
        {
            new(IsUser: true, Text: "上一问"),
            new(IsUser: false, Text: "上一答"),
        };

        await DrainAsync(client, history: history);

        var request = Assert.Single(handler.Requests);
        using var body = JsonDocument.Parse(request.Body!);
        var messages = body.RootElement.GetProperty("messages");
        Assert.Equal(4, messages.GetArrayLength());
        Assert.Equal(["system", "user", "assistant", "user"], Enumerable.Range(0, messages.GetArrayLength())
            .Select(index => messages[index].GetProperty("role").GetString()!)
            .ToArray());
        Assert.Equal("上一问", messages[1].GetProperty("content").GetString());
        Assert.Equal("上一答", messages[2].GetProperty("content").GetString());
    }

    [Fact]
    public async Task StreamAnswerAsync_YieldsDeltasInOrder()
    {
        var handler = FakeHttpMessageHandler.SseChunks(SseLines(
            """{"choices":[{"index":0,"delta":{"reasoning_content":"先思考"},"finish_reason":null}]}""",
            """{"choices":[{"index":0,"delta":{"content":"回答一"},"finish_reason":null}]}""",
            """{"choices":[{"index":0,"delta":{"content":"回答二"},"finish_reason":null}]}""",
            """{"choices":[{"index":0,"delta":{},"finish_reason":"stop"}]}""",
            "[DONE]"));
        using var http = new HttpClient(handler);
        var client = new ZhihuAnswerClient(http, new StubSecretStore(Secret));

        var deltas = await DrainAsync(client);

        Assert.Equal(3, deltas.Count);
        Assert.Equal(new AnswerDelta("先思考", null), deltas[0]);
        Assert.Equal(new AnswerDelta(null, "回答一"), deltas[1]);
        Assert.Equal(new AnswerDelta(null, "回答二"), deltas[2]);
    }

    [Fact]
    public async Task StreamAnswerAsync_DoneWithoutFinishReason_CompletesNormally()
    {
        var handler = FakeHttpMessageHandler.SseChunks(SseLines(
            """{"choices":[{"index":0,"delta":{"content":"全文"},"finish_reason":null}]}""",
            "[DONE]"));
        using var http = new HttpClient(handler);
        var client = new ZhihuAnswerClient(http, new StubSecretStore(Secret));

        var deltas = await DrainAsync(client);

        var delta = Assert.Single(deltas);
        Assert.Equal("全文", delta.Content);
    }

    [Fact]
    public async Task StreamAnswerAsync_Utf8MultiByteSplitBetweenChunks_DecodesCorrectly()
    {
        const string payload = """{"choices":[{"index":0,"delta":{"content":"知乎"},"finish_reason":null}]}""";
        var full = Encoding.UTF8.GetBytes("data: " + payload + "\n\n");
        var markerIndex = full.AsSpan().IndexOf(Encoding.UTF8.GetBytes("知乎"));
        Assert.True(markerIndex > 0);
        var split = markerIndex + 2; // 切在「知」的 3 个 UTF-8 字节中间

        var handler = FakeHttpMessageHandler.SseByteChunks(full[..split], full[split..]);
        using var http = new HttpClient(handler);
        var client = new ZhihuAnswerClient(http, new StubSecretStore(Secret));

        var deltas = await DrainAsync(client);

        var delta = Assert.Single(deltas);
        Assert.Equal("知乎", delta.Content);
    }

    [Fact]
    public async Task StreamAnswerAsync_NonEventStreamContentType_StillParsesSse()
    {
        var handler = FakeHttpMessageHandler.SseChunks(
            SseLines("""{"choices":[{"index":0,"delta":{"content":"兼容"},"finish_reason":null}]}"""),
            "application/json");
        using var http = new HttpClient(handler);
        var client = new ZhihuAnswerClient(http, new StubSecretStore(Secret));

        var deltas = await DrainAsync(client);

        Assert.Equal("兼容", Assert.Single(deltas).Content);
    }

    [Fact]
    public async Task StreamAnswerAsync_EmptySseBody_CompletesWithNoDeltas()
    {
        var handler = FakeHttpMessageHandler.SseChunks();
        using var http = new HttpClient(handler);
        var client = new ZhihuAnswerClient(http, new StubSecretStore(Secret));

        var deltas = await DrainAsync(client);

        Assert.Empty(deltas);
        Assert.Empty(client.LastSources);
    }

    [Fact]
    public async Task StreamAnswerAsync_Http401_ThrowsAuthInvalid()
    {
        var handler = FakeHttpMessageHandler.Json(
            HttpStatusCode.Unauthorized,
            """{"error":{"message":"invalid token","type":"auth","code":"invalid_api_key"}}""");
        using var http = new HttpClient(handler);
        var client = new ZhihuAnswerClient(http, new StubSecretStore(Secret));

        var error = await Assert.ThrowsAsync<ZhihuApiException>(() => DrainAsync(client));

        Assert.Equal(ErrorCodes.AuthInvalid, error.ErrorCode);
        Assert.DoesNotContain(Secret, error.Message);
    }

    [Fact]
    public async Task StreamAnswerAsync_BadRequestWithApiCode20001_ThrowsAuthInvalid()
    {
        var handler = FakeHttpMessageHandler.Json(
            HttpStatusCode.BadRequest,
            """{"Code":20001,"Message":"鉴权失败","Data":null}""");
        using var http = new HttpClient(handler);
        var client = new ZhihuAnswerClient(http, new StubSecretStore(Secret));

        var error = await Assert.ThrowsAsync<ZhihuApiException>(() => DrainAsync(client));

        Assert.Equal(ErrorCodes.AuthInvalid, error.ErrorCode);
    }

    [Fact]
    public async Task StreamAnswerAsync_FinishReasonError_ThrowsMidStream()
    {
        var handler = FakeHttpMessageHandler.SseChunks(SseLines(
            """{"choices":[{"index":0,"delta":{"content":"部分答案"},"finish_reason":null}]}""",
            """{"choices":[{"index":0,"delta":{},"finish_reason":"error"}],"error":{"message":"模型繁忙","type":"overloaded","code":"busy"}}"""));
        using var http = new HttpClient(handler);
        var client = new ZhihuAnswerClient(http, new StubSecretStore(Secret));
        var deltas = new List<AnswerDelta>();

        var error = await Assert.ThrowsAsync<ZhihuApiException>(async () =>
        {
            await foreach (var delta in client.StreamAnswerAsync(
                "问题",
                AnswerModel.Fast,
                Array.Empty<AnswerTurn>(),
                CancellationToken.None))
            {
                deltas.Add(delta);
            }
        });

        Assert.Equal(ErrorCodes.StreamInterrupted, error.ErrorCode);
        Assert.Equal("部分答案", Assert.Single(deltas).Content);
    }

    [Fact]
    public async Task StreamAnswerAsync_ExternalCancellation_ThrowsOperationCanceledBeforeRequest()
    {
        var handler = FakeHttpMessageHandler.SseChunks(SseLines(
            """{"choices":[{"index":0,"delta":{},"finish_reason":"stop"}]}"""));
        var store = new StubSecretStore(Secret);
        using var http = new HttpClient(handler);
        var client = new ZhihuAnswerClient(http, store);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => DrainAsync(client, cts.Token));

        Assert.Empty(handler.Requests);
        Assert.Equal(0, store.GetCalls);
    }

    [Fact]
    public async Task StreamAnswerAsync_ExternalCancellationDuringStream_ThrowsOperationCanceled()
    {
        var handler = FakeHttpMessageHandler.Streaming(new BlockingReadStream());
        using var http = new HttpClient(handler);
        var client = new ZhihuAnswerClient(http, new StubSecretStore(Secret));
        using var cts = new CancellationTokenSource();
        var enumeration = DrainAsync(client, cts.Token);
        cts.CancelAfter(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => enumeration);
    }

    [Fact]
    public async Task StreamAnswerAsync_LastSources_FilledFromParallelSearch()
    {
        var search = FakeZhihuSearchClient.Returning(
            new ZhihuSearchItem("标题", "https://www.zhihu.com/question/9", "摘要", "作者"));
        var handler = FakeHttpMessageHandler.SseChunks(SseLines(
            """{"choices":[{"index":0,"delta":{"content":"答案"},"finish_reason":null}]}""",
            """{"choices":[{"index":0,"delta":{},"finish_reason":"stop"}]}"""));
        using var http = new HttpClient(handler);
        var client = new ZhihuAnswerClient(http, new StubSecretStore(Secret), search);

        await DrainAsync(client);

        var source = Assert.Single(client.LastSources);
        Assert.Equal("标题", source.Title);
        Assert.Equal("https://www.zhihu.com/question/9", source.Url);
        Assert.Equal("作者", source.AuthorName);
        Assert.Equal("摘要", source.AnswerExcerpt);

        var call = Assert.Single(search.Calls);
        Assert.Equal("什么是泛型？", call.Query);
        Assert.Equal(SearchScope.Zhihu, call.Scope);
    }

    [Fact]
    public async Task StreamAnswerAsync_SearchThrows_AnswerCompletesWithEmptySources()
    {
        var search = FakeZhihuSearchClient.Throwing(new InvalidOperationException("搜索失败"));
        var handler = FakeHttpMessageHandler.SseChunks(SseLines(
            """{"choices":[{"index":0,"delta":{"content":"答案"},"finish_reason":null}]}""",
            """{"choices":[{"index":0,"delta":{},"finish_reason":"stop"}]}"""));
        using var http = new HttpClient(handler);
        var client = new ZhihuAnswerClient(http, new StubSecretStore(Secret), search);

        var deltas = await DrainAsync(client);

        Assert.Equal("答案", Assert.Single(deltas).Content);
        Assert.Empty(client.LastSources);
    }

    [Fact]
    public async Task StreamAnswerAsync_WithoutSourceSearch_LastSourcesIsEmpty()
    {
        var handler = FakeHttpMessageHandler.SseChunks(SseLines(
            """{"choices":[{"index":0,"delta":{},"finish_reason":"stop"}]}"""));
        using var http = new HttpClient(handler);
        var client = new ZhihuAnswerClient(http, new StubSecretStore(Secret));

        await DrainAsync(client);

        Assert.Empty(client.LastSources);
    }

    [Fact]
    public async Task StreamAnswerAsync_FirstByteTimeout_ThrowsTimeout()
    {
        var handler = FakeHttpMessageHandler.Streaming(new BlockingReadStream());
        var options = ZhihuApiOptions.Default with
        {
            FirstByteTimeout = TimeSpan.FromMilliseconds(60),
            IdleTimeout = TimeSpan.FromMilliseconds(60),
            TotalTimeout = TimeSpan.FromSeconds(10),
        };
        using var http = new HttpClient(handler);
        var client = new ZhihuAnswerClient(http, new StubSecretStore(Secret), options: options);

        var error = await Assert.ThrowsAsync<ZhihuApiException>(() => DrainAsync(client));

        Assert.Equal(ErrorCodes.Timeout, error.ErrorCode);
        Assert.True(error.IsRetryable);
    }

    [Fact]
    public async Task StreamAnswerAsync_NoSecret_ThrowsAuthRequiredWithoutRequest()
    {
        var handler = FakeHttpMessageHandler.SseChunks(SseLines(
            """{"choices":[{"index":0,"delta":{},"finish_reason":"stop"}]}"""));
        var store = new StubSecretStore(null);
        using var http = new HttpClient(handler);
        var client = new ZhihuAnswerClient(http, store);

        var error = await Assert.ThrowsAsync<ZhihuApiException>(() => DrainAsync(client));

        Assert.Equal(ErrorCodes.AuthRequired, error.ErrorCode);
        Assert.Empty(handler.Requests);
        Assert.Equal(ZhihuApiOptions.SecretName, store.LastRequestedName);
    }

    [Fact]
    public async Task StreamAnswerAsync_EmptyQuestion_ThrowsInvalidArgument()
    {
        var handler = FakeHttpMessageHandler.SseChunks(SseLines(
            """{"choices":[{"index":0,"delta":{},"finish_reason":"stop"}]}"""));
        using var http = new HttpClient(handler);
        var client = new ZhihuAnswerClient(http, new StubSecretStore(Secret));

        var error = await Assert.ThrowsAsync<ZhihuApiException>(
            () => DrainAsync(client, question: "   "));

        Assert.Equal(ErrorCodes.InvalidArgument, error.ErrorCode);
        Assert.Empty(handler.Requests);
    }

    private static string[] SseLines(params string[] payloads)
        => payloads.Select(payload => "data: " + payload + "\n\n").ToArray();

    private static async Task<List<AnswerDelta>> DrainAsync(
        IZhihuAnswerClient client,
        CancellationToken cancellationToken = default,
        string question = "什么是泛型？",
        AnswerModel model = AnswerModel.Fast,
        IReadOnlyList<AnswerTurn>? history = null)
    {
        var deltas = new List<AnswerDelta>();
        await foreach (var delta in client.StreamAnswerAsync(
            question,
            model,
            history ?? Array.Empty<AnswerTurn>(),
            cancellationToken))
        {
            deltas.Add(delta);
        }

        return deltas;
    }
}
