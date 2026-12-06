using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Zhiwei.Core.Contracts;

namespace Zhiwei.Core.Zhihu;

/// <summary>
/// 知乎 API 公共 HTTP 辅助：请求头（Bearer + 秒级时间戳）、错误响应读取与错误码提取。
/// 所有调用均经过注入的 <see cref="HttpClient"/>，便于测试时替换 <see cref="HttpMessageHandler"/>。
/// </summary>
internal static class ZhihuHttp
{
    /// <summary>错误响应体读取上限：只用于提取错误信息，避免异常路径占用大量内存。</summary>
    internal const int MaxErrorBodyBytes = 64 * 1024;

    private const string TimestampHeaderName = "X-Request-Timestamp";

    private static readonly string UserAgentText = BuildUserAgentText();

    /// <summary>创建带知乎鉴权头的请求。</summary>
    /// <param name="method">HTTP 方法。</param>
    /// <param name="requestUri">请求地址。</param>
    /// <param name="secret">Access Secret（绝不写入日志或异常信息）。</param>
    /// <param name="accept">Accept 媒体类型。</param>
    /// <param name="jsonBody">可选 JSON 请求体。</param>
    internal static HttpRequestMessage CreateJsonRequest(
        HttpMethod method,
        Uri requestUri,
        string secret,
        string accept,
        string? jsonBody = null)
    {
        var request = new HttpRequestMessage(method, requestUri);
        ApplyAuthHeaders(request, secret, accept);
        if (jsonBody is not null)
        {
            request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
        }

        return request;
    }

    /// <summary>写入 Authorization / X-Request-Timestamp / Accept / User-Agent 头。</summary>
    /// <remarks>Secret 会被去除首尾空白（用户从剪贴板粘贴时偶有换行），但不会出现在任何错误信息中。</remarks>
    internal static void ApplyAuthHeaders(HttpRequestMessage request, string secret, string accept)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret.Trim());
        request.Headers.TryAddWithoutValidation(
            TimestampHeaderName,
            DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
        request.Headers.UserAgent.ParseAdd(UserAgentText);
    }

    /// <summary>把相对路径拼接到服务基地址（正确处理基地址是否带末尾斜杠/路径前缀）。</summary>
    internal static Uri Combine(Uri baseUri, string relative)
    {
        ArgumentNullException.ThrowIfNull(baseUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(relative);
        return new Uri(string.Concat(baseUri.AbsoluteUri.TrimEnd('/'), "/", relative.TrimStart('/')));
    }

    /// <summary>
    /// 读取非 2xx 响应并映射为 <see cref="ZhihuApiException"/>。
    /// 会尽力从响应体解析 <c>error.code</c> 或信封 <c>Code</c>，用于区分鉴权失败/限流/内部错误。
    /// </summary>
    internal static async Task<ZhihuApiException> CreateHttpExceptionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var status = (int)response.StatusCode;
        var content = response.Content;
        string? body = content is null
            ? null
            : await ReadBodyAsync(content, cancellationToken).ConfigureAwait(false);
        var apiCode = TryReadApiCode(body);
        var detail = TryReadErrorDetail(body) ?? response.ReasonPhrase;

        // 401/403/408/429/5xx 以 HTTP 状态为准；其它非 2xx（如 400）优先采用响应体中的知乎业务码，
        // 以便把 20001 等鉴权/限流错误识别出来。
        if (!string.IsNullOrWhiteSpace(apiCode)
            && status is not (401 or 403 or 408 or 429)
            && status < 500)
        {
            return ZhihuApiException.FromApiCode(apiCode, detail, status);
        }

        return ZhihuApiException.FromHttpStatus(status, detail, apiCode);
    }

    /// <summary>有上限地读取响应体（UTF-8），超过上限时截断。</summary>
    internal static async Task<string> ReadBodyAsync(HttpContent content, CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var buffer = new byte[16 * 1024];
        using var accumulator = new MemoryStream();
        int read;
        while (accumulator.Length < MaxErrorBodyBytes
            && (read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            accumulator.Write(buffer, 0, (int)Math.Min(read, MaxErrorBodyBytes - accumulator.Length));
        }

        return Encoding.UTF8.GetString(accumulator.GetBuffer(), 0, (int)accumulator.Length);
    }

    /// <summary>从错误响应体提取 <c>error.code</c> 或信封 <c>Code</c>；解析失败返回 <see langword="null"/>。</summary>
    internal static string? TryReadApiCode(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            return null;
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (ZhihuJson.GetProperty(root, "error") is { } error
                && error.ValueKind == JsonValueKind.Object)
            {
                var errorCode = ZhihuJson.ReadString(error, "code");
                if (!string.IsNullOrWhiteSpace(errorCode))
                {
                    return errorCode;
                }
            }

            var envelopeCode = ZhihuJson.ReadInt(root, "Code");
            return envelopeCode is > 0 ? envelopeCode.Value.ToString(CultureInfo.InvariantCulture) : null;
        }
    }

    /// <summary>从错误响应体提取可读错误描述（<c>error.message</c> 或信封 <c>Message</c>）。</summary>
    internal static string? TryReadErrorDetail(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            return Truncate(body.Trim());
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (ZhihuJson.GetProperty(root, "error") is { } error
                && error.ValueKind == JsonValueKind.Object)
            {
                var message = ZhihuJson.ReadString(error, "message");
                if (!string.IsNullOrWhiteSpace(message))
                {
                    return message;
                }
            }

            var envelopeMessage = ZhihuJson.ReadString(root, "Message");
            if (!string.IsNullOrWhiteSpace(envelopeMessage)
                && !string.Equals(envelopeMessage, "success", StringComparison.OrdinalIgnoreCase))
            {
                return envelopeMessage;
            }
        }

        return null;
    }

    /// <summary>截断错误描述，避免把超大响应体塞进异常消息。</summary>
    private static string? Truncate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var singleLine = value.ReplaceLineEndings(" ").Trim();
        return singleLine.Length <= 200 ? singleLine : string.Concat(singleLine.AsSpan(0, 200), "…");
    }

    /// <summary>构造 User-Agent：<c>zhiwei/&lt;版本&gt; (Windows)</c>。</summary>
    private static string BuildUserAgentText()
    {
        var version = typeof(ZhihuHttp).Assembly.GetName().Version;
        var versionText = version is null ? "0.0.0" : $"{version.Major}.{version.Minor}.{version.Build}";
        return $"zhiwei/{versionText} (Windows)";
    }
}

/// <summary>知乎 JSON 读取辅助：容忍字段大小写差异、数字/字符串混用。</summary>
internal static class ZhihuJson
{
    /// <summary>按名字查找对象属性：先精确匹配，再忽略大小写匹配；非对象或缺失返回 <see langword="null"/>。</summary>
    internal static JsonElement? GetProperty(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (element.TryGetProperty(name, out var exact))
        {
            return exact;
        }

        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return property.Value;
            }
        }

        return null;
    }

    /// <summary>读取字符串字段：字符串原样返回，数字/布尔用原始文本表示，null/对象/数组返回 <see langword="null"/>。</summary>
    internal static string? ReadString(JsonElement element, string name)
    {
        if (GetProperty(element, name) is not { } value)
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null,
        };
    }

    /// <summary>读取整数字段：兼容数字与数字字符串；无法解析返回 <see langword="null"/>。</summary>
    internal static int? ReadInt(JsonElement element, string name)
    {
        if (GetProperty(element, name) is not { } value)
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
        {
            return number;
        }

        if (value.ValueKind == JsonValueKind.String
            && int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }

        return null;
    }
}
