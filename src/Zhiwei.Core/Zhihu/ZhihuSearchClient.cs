using System.Globalization;
using System.IO;
using System.Text.Json;
using Zhiwei.Core.Contracts;

namespace Zhiwei.Core.Zhihu;

/// <summary>
/// 知乎开放搜索客户端：调用 <c>GET /api/v1/content/zhihu_search</c>（站内）或
/// <c>GET /api/v1/content/global_search</c>（全网），解析统一响应信封。
/// </summary>
/// <remarks>
/// <para>Secret 每次调用都从 <see cref="ISecretStore"/> 读取（不缓存、不落日志）；缺失时抛 <see cref="ZhihuApiException.AuthRequired"/>。</para>
/// <para>错误映射：HTTP 401/403 → AUTH_INVALID，429 → RATE_LIMITED，408 → TIMEOUT，5xx → SERVER_ERROR，其它非 2xx → NETWORK_ERROR；
/// 信封 Code：10001 → INVALID_ARGUMENT、20001 → AUTH_INVALID、30001 → RATE_LIMITED、30002 → QUOTA_EXCEEDED、90001 → SERVER_ERROR，未知非零 → SERVER_ERROR。</para>
/// <para>全部请求经注入的 <see cref="HttpClient"/> 发出，单测时替换 <see cref="HttpMessageHandler"/> 即可完全离线。</para>
/// </remarks>
public sealed class ZhihuSearchClient : IZhihuSearchClient
{
    /// <summary>每次搜索请求的条数（接口默认值，也是上限之一）。</summary>
    public const int DefaultCount = 10;

    private const string ZhihuSearchPath = "api/v1/content/zhihu_search";
    private const string GlobalSearchPath = "api/v1/content/global_search";
    private const string JsonMediaType = "application/json";

    private readonly HttpClient _http;
    private readonly ISecretStore _secrets;
    private readonly ZhihuApiOptions _options;

    /// <summary>创建搜索客户端。</summary>
    /// <param name="http">注入的 <see cref="HttpClient"/>（通常由统一的 HttpClientFactory/Handler 提供）。</param>
    /// <param name="secrets">Secret 存储，用于读取 <c>zhiwei/zhihu_access_secret</c>。</param>
    /// <param name="options">可选配置，默认 <see cref="ZhihuApiOptions.Default"/>。</param>
    /// <exception cref="ArgumentNullException"><paramref name="http"/> 或 <paramref name="secrets"/> 为 <see langword="null"/>。</exception>
    public ZhihuSearchClient(HttpClient http, ISecretStore secrets, ZhihuApiOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(secrets);
        _http = http;
        _secrets = secrets;
        _options = options ?? ZhihuApiOptions.Default;
    }

    /// <summary>执行一次搜索。</summary>
    /// <param name="query">搜索关键词，不能为空白。</param>
    /// <param name="scope">搜索范围：站内（<see cref="SearchScope.Zhihu"/>）或全网（<see cref="SearchScope.Global"/>）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>过滤掉空标题/空链接后的结果；<c>Data</c> 为 null 时返回空列表。</returns>
    /// <exception cref="ZhihuApiException">参数、鉴权、网络、超时或服务端错误。</exception>
    public async Task<IReadOnlyList<ZhihuSearchItem>> SearchAsync(
        string query,
        SearchScope scope,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            throw ZhihuApiException.InvalidArgument("搜索关键词不能为空。");
        }

        cancellationToken.ThrowIfCancellationRequested();
        var path = scope switch
        {
            SearchScope.Zhihu => ZhihuSearchPath,
            SearchScope.Global => GlobalSearchPath,
            _ => throw ZhihuApiException.InvalidArgument("未知的搜索范围。"),
        };

        var secret = await _secrets.GetAsync(ZhihuApiOptions.SecretName, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(secret))
        {
            throw ZhihuApiException.AuthRequired();
        }

        using var request = ZhihuHttp.CreateJsonRequest(
            HttpMethod.Get,
            BuildRequestUri(path, query),
            secret,
            JsonMediaType);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(_options.TotalTimeout);

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw ZhihuApiException.Timeout();
        }
        catch (HttpRequestException ex)
        {
            throw ZhihuApiException.NetworkError(ex);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                throw await ZhihuHttp.CreateHttpExceptionAsync(response, cancellationToken).ConfigureAwait(false);
            }

            var content = response.Content;
            if (content is null)
            {
                throw ZhihuApiException.ServerError("知乎搜索响应为空。");
            }

            string body;
            try
            {
                body = await ZhihuHttp.ReadBodyAsync(content, timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw ZhihuApiException.Timeout();
            }
            catch (HttpRequestException ex)
            {
                throw ZhihuApiException.NetworkError(ex);
            }
            catch (IOException ex)
            {
                throw ZhihuApiException.NetworkError(ex);
            }

            return ParseResponse(body);
        }
    }

    /// <summary>拼装请求地址（Query 做 URL 转义，Count 固定 10）。</summary>
    private Uri BuildRequestUri(string path, string query)
    {
        var relative = string.Create(
            CultureInfo.InvariantCulture,
            $"{path}?Query={Uri.EscapeDataString(query)}&Count={DefaultCount}");
        return ZhihuHttp.Combine(_options.GetBaseUri(), relative);
    }

    /// <summary>解析统一信封：Code=0 成功；Data 为 null 返回空列表；逐项映射并过滤空标题/空链接。</summary>
    /// <exception cref="ZhihuApiException">响应不是合法 JSON、信封非零 Code 或 Data 结构异常。</exception>
    private static IReadOnlyList<ZhihuSearchItem> ParseResponse(string body)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            throw ZhihuApiException.ServerError("知乎搜索响应不是合法 JSON。");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw ZhihuApiException.ServerError("知乎搜索响应格式不符合预期。");
            }

            var code = ZhihuJson.ReadInt(root, "Code");
            if (code is not null and not 0)
            {
                var message = ZhihuJson.ReadString(root, "Message");
                throw ZhihuApiException.FromApiCode(code.Value, message);
            }

            if (ZhihuJson.GetProperty(root, "Data") is not { } data
                || data.ValueKind == JsonValueKind.Null)
            {
                return Array.Empty<ZhihuSearchItem>();
            }

            if (data.ValueKind != JsonValueKind.Object)
            {
                throw ZhihuApiException.ServerError("知乎搜索响应的 Data 不是对象。");
            }

            if (ZhihuJson.GetProperty(data, "Items") is not { } items
                || items.ValueKind == JsonValueKind.Null)
            {
                return Array.Empty<ZhihuSearchItem>();
            }

            if (items.ValueKind != JsonValueKind.Array)
            {
                throw ZhihuApiException.ServerError("知乎搜索响应的 Items 不是数组。");
            }

            var results = new List<ZhihuSearchItem>(items.GetArrayLength());
            foreach (var item in items.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var title = ZhihuJson.ReadString(item, "Title");
                var url = ZhihuJson.ReadString(item, "Url");
                if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(url))
                {
                    continue;
                }

                var excerpt = ZhihuJson.ReadString(item, "ContentText");
                var author = ZhihuJson.ReadString(item, "AuthorName");
                results.Add(new ZhihuSearchItem(
                    title.Trim(),
                    url.Trim(),
                    string.IsNullOrWhiteSpace(excerpt) ? null : excerpt,
                    string.IsNullOrWhiteSpace(author) ? null : author));
            }

            return results;
        }
    }
}
