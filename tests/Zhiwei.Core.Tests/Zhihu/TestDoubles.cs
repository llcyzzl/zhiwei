using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Zhiwei.Core.Contracts;

namespace Zhiwei.Core.Tests.Zhihu;

/// <summary>
/// 测试用 <see cref="ISecretStore"/> 替身：返回预设 Secret，并记录调用次数与条目名。
/// 不触碰 Windows Credential Manager，因此测试可在无桌面环境下离线运行。
/// </summary>
internal sealed class StubSecretStore : ISecretStore
{
    /// <summary>创建替身。</summary>
    /// <param name="secret">要返回的 Secret；<see langword="null"/> 表示「未配置」。</param>
    public StubSecretStore(string? secret)
    {
        Secret = secret;
    }

    /// <summary>预设的 Secret 值。</summary>
    public string? Secret { get; }

    /// <summary><see cref="GetAsync"/> 被调用的次数。</summary>
    public int GetCalls { get; private set; }

    /// <summary>最近一次请求的条目名。</summary>
    public string? LastRequestedName { get; private set; }

    /// <inheritdoc />
    public Task<string?> GetAsync(string name, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        GetCalls++;
        LastRequestedName = name;
        return Task.FromResult(Secret);
    }

    /// <inheritdoc />
    public Task SetAsync(string name, string value, CancellationToken cancellationToken)
        => Task.CompletedTask;

    /// <inheritdoc />
    public Task DeleteAsync(string name, CancellationToken cancellationToken)
        => Task.CompletedTask;
}

/// <summary>已捕获的 HTTP 请求快照（仅在内存中用于断言，绝不写入日志或 fixture）。</summary>
/// <param name="Method">HTTP 方法。</param>
/// <param name="RequestUri">请求地址。</param>
/// <param name="Body">请求体文本（无请求体时为 <see langword="null"/>）。</param>
/// <param name="Headers">请求头。</param>
/// <param name="ContentHeaders">内容头（如 Content-Type）。</param>
internal sealed record CapturedHttpRequest(
    HttpMethod Method,
    Uri? RequestUri,
    string? Body,
    IReadOnlyDictionary<string, string> Headers,
    IReadOnlyDictionary<string, string> ContentHeaders)
{
    /// <summary>读取请求头的值；不存在时返回 <see langword="null"/>。</summary>
    public string? Header(string name)
        => Headers.TryGetValue(name, out var value) ? value : null;

    /// <summary>读取内容头的值；不存在时返回 <see langword="null"/>。</summary>
    public string? ContentHeader(string name)
        => ContentHeaders.TryGetValue(name, out var value) ? value : null;
}

/// <summary>
/// 测试用 <see cref="HttpMessageHandler"/>：由委托决定响应，并捕获所有请求供断言。
/// 提供 JSON / SSE / 字节分块流等工厂，保证测试完全离线。
/// </summary>
internal sealed class FakeHttpMessageHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

    /// <summary>创建替身。</summary>
    /// <param name="handler">响应工厂，可抛异常以模拟网络错误。</param>
    public FakeHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
    {
        _handler = handler ?? throw new ArgumentNullException(nameof(handler));
    }

    /// <summary>按发送顺序捕获的请求。</summary>
    public List<CapturedHttpRequest> Requests { get; } = [];

    /// <summary>返回固定状态码与 JSON 响应体。</summary>
    public static FakeHttpMessageHandler Json(HttpStatusCode statusCode, string body)
        => new((_, _) => Task.FromResult(JsonResponse(statusCode, body)));

    /// <summary>返回 200 + <c>text/event-stream</c>，每个字符串为一次流式读取得到的 chunk。</summary>
    public static FakeHttpMessageHandler SseChunks(params string[] chunks)
        => SseChunks((IEnumerable<string>)chunks, "text/event-stream");

    /// <summary>返回 200 + 指定 Content-Type 的 SSE 文本，每个字符串为一次流式读取得到的 chunk。</summary>
    public static FakeHttpMessageHandler SseChunks(IEnumerable<string> chunks, string mediaType)
        => new((_, _) => Task.FromResult(SseResponse(chunks.Select(Encoding.UTF8.GetBytes), mediaType)));

    /// <summary>返回 200 + <c>text/event-stream</c>，按字节分块（用于验证 UTF-8 多字节字符被切开）。</summary>
    public static FakeHttpMessageHandler SseByteChunks(params byte[][] chunks)
        => new((_, _) => Task.FromResult(SseResponse(chunks, "text/event-stream")));

    /// <summary>返回 200，响应体为传入的流（用于超时/中断测试）。</summary>
    public static FakeHttpMessageHandler Streaming(Stream stream, string mediaType = "text/event-stream")
        => new((_, _) => Task.FromResult(StreamResponse(stream, mediaType)));

    /// <summary>构造 JSON 响应。</summary>
    public static HttpResponseMessage JsonResponse(HttpStatusCode statusCode, string body)
    {
        var content = new StringContent(body, Encoding.UTF8);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        return new HttpResponseMessage(statusCode) { Content = content };
    }

    /// <summary>构造 SSE 响应（内容为字节分块流）。</summary>
    public static HttpResponseMessage SseResponse(IEnumerable<byte[]> chunks, string mediaType)
        => StreamResponse(new ChunkedReadStream(chunks), mediaType);

    private static HttpResponseMessage StreamResponse(Stream stream, string mediaType)
    {
        var content = new StreamContent(stream);
        content.Headers.ContentType = new MediaTypeHeaderValue(mediaType) { CharSet = "utf-8" };
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var body = request.Content is null
            ? null
            : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        Requests.Add(Capture(request, body));
        return await _handler(request, cancellationToken).ConfigureAwait(false);
    }

    private static CapturedHttpRequest Capture(HttpRequestMessage request, string? body)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var header in request.Headers)
        {
            headers[header.Key] = string.Join(",", header.Value);
        }

        var contentHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (request.Content is not null)
        {
            foreach (var header in request.Content.Headers)
            {
                contentHeaders[header.Key] = string.Join(",", header.Value);
            }
        }

        return new CapturedHttpRequest(request.Method, request.RequestUri, body, headers, contentHeaders);
    }
}

/// <summary>
/// 每次 <see cref="ReadAsync(Memory{byte}, CancellationToken)"/> 只返回一个预设分块的只读流。
/// 用于模拟 HTTP 响应体被任意切片到达，验证 SSE 解析不依赖 chunk 边界。
/// </summary>
internal sealed class ChunkedReadStream : Stream
{
    private readonly Queue<byte[]> _pending;
    private byte[]? _current;
    private int _currentOffset;

    /// <summary>创建分块流。</summary>
    /// <param name="chunks">依次返回的字节分块；空分块被跳过。</param>
    public ChunkedReadStream(IEnumerable<byte[]> chunks)
    {
        ArgumentNullException.ThrowIfNull(chunks);
        _pending = new Queue<byte[]>(chunks);
    }

    /// <inheritdoc />
    public override bool CanRead => true;

    /// <inheritdoc />
    public override bool CanSeek => false;

    /// <inheritdoc />
    public override bool CanWrite => false;

    /// <inheritdoc />
    public override long Length => throw new NotSupportedException();

    /// <inheritdoc />
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    /// <inheritdoc />
    public override int Read(byte[] buffer, int offset, int count)
        => Read(buffer.AsSpan(offset, count));

    /// <inheritdoc />
    public override int Read(Span<byte> buffer)
    {
        if (buffer.IsEmpty)
        {
            return 0;
        }

        while (true)
        {
            if (_current is null)
            {
                if (_pending.Count == 0)
                {
                    return 0;
                }

                _current = _pending.Dequeue();
                _currentOffset = 0;
                if (_current.Length == 0)
                {
                    _current = null;
                    continue;
                }
            }

            var take = Math.Min(_current.Length - _currentOffset, buffer.Length);
            _current.AsSpan(_currentOffset, take).CopyTo(buffer);
            _currentOffset += take;
            if (_currentOffset == _current.Length)
            {
                _current = null;
            }

            return take;
        }
    }

    /// <inheritdoc />
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Read(buffer.AsSpan(offset, count)));
    }

    /// <inheritdoc />
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        => new(Read(buffer.Span));

    /// <inheritdoc />
    public override void Flush()
    {
    }

    /// <inheritdoc />
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    /// <inheritdoc />
    public override void SetLength(long value) => throw new NotSupportedException();

    /// <inheritdoc />
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

/// <summary>
/// 永远阻塞的只读流：读取直到取消令牌触发，用于验证「静默/首包超时」路径。
/// </summary>
internal sealed class BlockingReadStream : Stream
{
    /// <inheritdoc />
    public override bool CanRead => true;

    /// <inheritdoc />
    public override bool CanSeek => false;

    /// <inheritdoc />
    public override bool CanWrite => false;

    /// <inheritdoc />
    public override long Length => throw new NotSupportedException();

    /// <inheritdoc />
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    /// <inheritdoc />
    public override int Read(byte[] buffer, int offset, int count)
        => throw new NotSupportedException("阻塞流只能异步读取。");

    /// <inheritdoc />
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
        return 0;
    }

    /// <inheritdoc />
    public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
        return 0;
    }

    /// <inheritdoc />
    public override void Flush()
    {
    }

    /// <inheritdoc />
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    /// <inheritdoc />
    public override void SetLength(long value) => throw new NotSupportedException();

    /// <inheritdoc />
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

/// <summary>
/// 测试用 <see cref="IZhihuSearchClient"/> 替身：直接返回结果或抛异常，并记录调用参数。
/// </summary>
internal sealed class FakeZhihuSearchClient : IZhihuSearchClient
{
    private readonly Func<string, SearchScope, CancellationToken, Task<IReadOnlyList<ZhihuSearchItem>>> _handler;

    /// <summary>创建替身。</summary>
    public FakeZhihuSearchClient(
        Func<string, SearchScope, CancellationToken, Task<IReadOnlyList<ZhihuSearchItem>>> handler)
    {
        _handler = handler ?? throw new ArgumentNullException(nameof(handler));
    }

    /// <summary>按调用顺序记录查询词与范围。</summary>
    public List<(string Query, SearchScope Scope)> Calls { get; } = [];

    /// <summary>固定返回指定条目。</summary>
    public static FakeZhihuSearchClient Returning(params ZhihuSearchItem[] items)
        => new((_, _, _) => Task.FromResult<IReadOnlyList<ZhihuSearchItem>>(items));

    /// <summary>调用即抛出指定异常。</summary>
    public static FakeZhihuSearchClient Throwing(Exception exception)
        => new((_, _, _) => Task.FromException<IReadOnlyList<ZhihuSearchItem>>(exception));

    /// <summary>返回空列表。</summary>
    public static FakeZhihuSearchClient Empty()
        => new((_, _, _) => Task.FromResult<IReadOnlyList<ZhihuSearchItem>>(Array.Empty<ZhihuSearchItem>()));

    /// <inheritdoc />
    public Task<IReadOnlyList<ZhihuSearchItem>> SearchAsync(
        string query,
        SearchScope scope,
        CancellationToken cancellationToken)
    {
        Calls.Add((query, scope));
        return _handler(query, scope, cancellationToken);
    }
}

/// <summary><see cref="IAsyncEnumerable{T}"/> 测试辅助：把流式结果收集为列表。</summary>
internal static class AsyncEnumerableTestExtensions
{
    /// <summary>枚举到底并收集所有元素。</summary>
    public static async Task<List<T>> ToListAsync<T>(
        this IAsyncEnumerable<T> source,
        CancellationToken cancellationToken = default)
    {
        var results = new List<T>();
        await foreach (var item in source.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            results.Add(item);
        }

        return results;
    }
}
