using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Zhiwei.Core.Contracts;

namespace Zhiwei.Core.Zhihu;

/// <summary>
/// 知乎直答客户端：<c>POST /v1/chat/completions</c>（stream=true），把 SSE 流解析为
/// <see cref="AnswerDelta"/> 序列；并在流结束后通过 <see cref="LastSources"/> 提供本次答案引用的站内搜索结果。
/// </summary>
/// <remarks>
/// <para>超时：连接+首包各 8 秒（发送阶段共享 16 秒预算）、流静默 20 秒、总时长 120 秒；用户取消原样抛 <see cref="OperationCanceledException"/>。</para>
/// <para>来源搜索与答案流并行启动、不阻塞答案；搜索失败静默降级为空来源，不影响答案本身。</para>
/// <para>全部请求经注入的 <see cref="HttpClient"/> 发出，单测用 <see cref="HttpMessageHandler"/> + 内存流完全离线。</para>
/// </remarks>
public sealed class ZhihuAnswerClient : IZhihuAnswerClient
{
    private const string ChatCompletionsPath = "v1/chat/completions";
    private const string EventStreamMediaType = "text/event-stream";

    private static readonly IReadOnlyList<AnswerSource> EmptySources = Array.Empty<AnswerSource>();

    private readonly HttpClient _http;
    private readonly ISecretStore _secrets;
    private readonly IZhihuSearchClient? _sourceSearch;
    private readonly ZhihuApiOptions _options;

    /// <summary>创建直答客户端。</summary>
    /// <param name="http">注入的 <see cref="HttpClient"/>。</param>
    /// <param name="secrets">Secret 存储，用于读取 <c>zhiwei/zhihu_access_secret</c>。</param>
    /// <param name="sourceSearch">可选站内搜索客户端；传入后会在直答开始时并行检索来源并填入 <see cref="LastSources"/>。</param>
    /// <param name="options">可选配置，默认 <see cref="ZhihuApiOptions.Default"/>。</param>
    /// <exception cref="ArgumentNullException"><paramref name="http"/> 或 <paramref name="secrets"/> 为 <see langword="null"/>。</exception>
    public ZhihuAnswerClient(
        HttpClient http,
        ISecretStore secrets,
        IZhihuSearchClient? sourceSearch = null,
        ZhihuApiOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(secrets);
        _http = http;
        _secrets = secrets;
        _sourceSearch = sourceSearch;
        _options = options ?? ZhihuApiOptions.Default;
    }

    /// <summary>
    /// 本次直答流结束后可用（含正常结束与流中断）的引用来源；无来源或尚未完成时为只读空数组。
    /// </summary>
    /// <remarks>
    /// 时序：客户端在流结束后（包括 <see cref="OperationCanceledException"/> 之外的正常结束）才写入；
    /// 若在枚举过程中提前 <c>break</c>，客户端不会等待搜索结果，属性保持空数组。
    /// 因此 UI 必须在枚举完成后读取本属性。
    /// </remarks>
    public IReadOnlyList<AnswerSource> LastSources { get; private set; } = EmptySources;

    /// <summary>
    /// 流式请求直答。每个 <see cref="AnswerDelta"/> 只包含本次增量中非空的部分；
    /// 服务端 <c>finish_reason=stop</c>、<c>data: [DONE]</c> 或流自然结束都会正常结束枚举。
    /// </summary>
    /// <param name="question">当前问题/选中文本，不能为空白。</param>
    /// <param name="model">回答模型。</param>
    /// <param name="history">历史对话轮（可为空集合）；空文本轮在构造消息时被过滤。</param>
    /// <param name="cancellationToken">取消令牌；取消时抛出 <see cref="OperationCanceledException"/>。</param>
    /// <exception cref="ZhihuApiException">参数、鉴权、网络、超时、限流、服务端或流中断错误。</exception>
    public async IAsyncEnumerable<AnswerDelta> StreamAnswerAsync(
        string question,
        AnswerModel model,
        IReadOnlyList<AnswerTurn> history,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(question))
        {
            throw ZhihuApiException.InvalidArgument("问题不能为空。");
        }

        if (model is not AnswerModel.Fast and not AnswerModel.Thinking)
        {
            throw ZhihuApiException.InvalidArgument("未知的直答模型。");
        }

        cancellationToken.ThrowIfCancellationRequested();
        LastSources = EmptySources;

        var secret = await _secrets.GetAsync(ZhihuApiOptions.SecretName, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(secret))
        {
            throw ZhihuApiException.AuthRequired();
        }

        var payload = BuildRequestBody(question, model, history ?? Array.Empty<AnswerTurn>());
        var requestUri = ZhihuHttp.Combine(_options.GetBaseUri(), ChatCompletionsPath);

        using var totalCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        totalCts.CancelAfter(_options.TotalTimeout);

        // 来源搜索与答案流并行：只用于 LastSources，答案流不等待它（低延迟优先）。
        using var searchCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var searchTask = StartSourceSearchAsync(question, searchCts.Token);

        HttpResponseMessage? response = null;
        var completedNaturally = false;
        try
        {
            using var request = ZhihuHttp.CreateJsonRequest(
                HttpMethod.Post,
                requestUri,
                secret,
                EventStreamMediaType,
                payload);

            using var sendCts = CancellationTokenSource.CreateLinkedTokenSource(totalCts.Token);
            sendCts.CancelAfter(_options.GetSendBudget());
            try
            {
                response = await _http
                    .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, sendCts.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw ZhihuApiException.Timeout();
            }
            catch (HttpRequestException ex)
            {
                throw ZhihuApiException.NetworkError(ex);
            }

            if (!response.IsSuccessStatusCode)
            {
                throw await ZhihuHttp.CreateHttpExceptionAsync(response, cancellationToken).ConfigureAwait(false);
            }

            var responseContent = response.Content;
            if (responseContent is null)
            {
                throw ZhihuApiException.StreamInterrupted("直答响应为空。");
            }

            // 规范要求 text/event-stream；为兼容网关包装层，Content-Type 不符时仍尝试按 SSE 解析。
            await using var stream = await responseContent
                .ReadAsStreamAsync(totalCts.Token)
                .ConfigureAwait(false);

            var reader = new SseReader();
            var buffer = new byte[8192];
            var firstRead = true;
            var finished = false;
            while (!finished)
            {
                if (reader.IsDone)
                {
                    break;
                }

                var read = await ReadChunkAsync(
                        stream,
                        buffer,
                        firstRead ? _options.FirstByteTimeout : _options.IdleTimeout,
                        cancellationToken,
                        totalCts.Token)
                    .ConfigureAwait(false);
                firstRead = false;

                if (read == 0)
                {
                    // 服务端未以空行收尾就关闭连接：派发最后一个不完整事件后正常结束。
                    foreach (var tailPayload in reader.Complete())
                    {
                        var tailChunk = ChatCompletionStreamParser.Parse(tailPayload);
                        if (tailChunk.Error is not null)
                        {
                            throw tailChunk.Error;
                        }

                        if (tailChunk.Delta is not null)
                        {
                            yield return tailChunk.Delta;
                        }

                        if (tailChunk.IsStopped)
                        {
                            finished = true;
                        }
                    }

                    break;
                }

                foreach (var dataPayload in reader.Append(buffer.AsSpan(0, read)))
                {
                    var chunk = ChatCompletionStreamParser.Parse(dataPayload);
                    if (chunk.Error is not null)
                    {
                        throw chunk.Error;
                    }

                    if (chunk.Delta is not null)
                    {
                        yield return chunk.Delta;
                    }

                    if (chunk.IsStopped)
                    {
                        finished = true;
                        break;
                    }
                }
            }

            completedNaturally = true;
        }
        finally
        {
            response?.Dispose();
            await FinalizeSourcesAsync(searchTask, searchCts, completedNaturally, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>启动来源搜索：无搜索客户端时返回空结果，异常全部吞掉（不影响答案）。</summary>
    private Task<IReadOnlyList<AnswerSource>> StartSourceSearchAsync(string question, CancellationToken cancellationToken)
    {
        if (_sourceSearch is null)
        {
            return Task.FromResult(EmptySources);
        }

        return SearchSourcesAsync(_sourceSearch, question, cancellationToken);
    }

    /// <summary>调用站内搜索并映射为 <see cref="AnswerSource"/>；任何异常（含取消）都返回空列表。</summary>
    private static async Task<IReadOnlyList<AnswerSource>> SearchSourcesAsync(
        IZhihuSearchClient search,
        string question,
        CancellationToken cancellationToken)
    {
        try
        {
            var items = await search
                .SearchAsync(question, SearchScope.Zhihu, cancellationToken)
                .ConfigureAwait(false);
            if (items is null || items.Count == 0)
            {
                return EmptySources;
            }

            var sources = new List<AnswerSource>(items.Count);
            foreach (var item in items)
            {
                if (string.IsNullOrWhiteSpace(item.Title) || string.IsNullOrWhiteSpace(item.Url))
                {
                    continue;
                }

                sources.Add(new AnswerSource(
                    item.Title.Trim(),
                    item.Url.Trim(),
                    string.IsNullOrWhiteSpace(item.AuthorName) ? null : item.AuthorName,
                    string.IsNullOrWhiteSpace(item.Excerpt) ? null : item.Excerpt));
            }

            return sources.Count == 0 ? EmptySources : sources;
        }
        catch (Exception)
        {
            return EmptySources;
        }
    }

    /// <summary>
    /// 流结束时收尾来源：正常结束则等待搜索结果并写入 <see cref="LastSources"/>；
    /// 取消或提前终止时不等待，只确保后台任务异常被观察（不产生 UnobservedTaskException）。
    /// </summary>
    private async Task FinalizeSourcesAsync(
        Task<IReadOnlyList<AnswerSource>> searchTask,
        CancellationTokenSource searchCts,
        bool completedNaturally,
        CancellationToken cancellationToken)
    {
        if (searchTask.IsCompleted)
        {
            if (searchTask.Status == TaskStatus.RanToCompletion)
            {
                LastSources = searchTask.Result;
            }
            else
            {
                _ = searchTask.Exception;
            }

            return;
        }

        if (completedNaturally && !cancellationToken.IsCancellationRequested)
        {
            try
            {
                LastSources = await searchTask.ConfigureAwait(false);
            }
            catch (Exception)
            {
                LastSources = EmptySources;
            }

            return;
        }

        searchCts.Cancel();
        _ = searchTask.ContinueWith(
            static task => _ = task.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    /// <summary>构造请求体：只包含 model / messages / stream 三个顶层字段。</summary>
    private string BuildRequestBody(string question, AnswerModel model, IReadOnlyList<AnswerTurn> history)
    {
        var messages = ZhidaMessageBuilder.Build(question, model, history);
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("model", _options.GetModel(model));
            writer.WriteStartArray("messages");
            foreach (var message in messages)
            {
                writer.WriteStartObject();
                writer.WriteString("role", message.Role);
                writer.WriteString("content", message.Content);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteBoolean("stream", true);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>从流读取一块字节；空闲/首包超时抛 <see cref="ZhihuApiException.Timeout"/>，外部取消原样抛出。</summary>
    private static async Task<int> ReadChunkAsync(
        Stream stream,
        byte[] buffer,
        TimeSpan timeout,
        CancellationToken externalToken,
        CancellationToken timeoutToken)
    {
        using var idleCts = CancellationTokenSource.CreateLinkedTokenSource(timeoutToken);
        idleCts.CancelAfter(timeout);
        try
        {
            return await stream.ReadAsync(buffer.AsMemory(), idleCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!externalToken.IsCancellationRequested)
        {
            throw ZhihuApiException.Timeout();
        }
        catch (IOException ex)
        {
            throw ZhihuApiException.NetworkError(ex);
        }
    }
}
