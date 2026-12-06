using System.Text.Json;

namespace Zhiwei.Core.Zhihu;

/// <summary>
/// 知乎 API 调用失败。UI 只按 <see cref="ErrorCode"/>（<see cref="ErrorCodes"/> 常量）映射文案与动作，
/// <see cref="Exception.Message"/> 仅用于本地日志/诊断，绝不包含 Access Secret 等敏感信息。
/// </summary>
public sealed class ZhihuApiException : Exception
{
    private const int MaxDetailLength = 200;

    private ZhihuApiException(
        string errorCode,
        string message,
        int httpStatus,
        string? apiCode,
        bool isRetryable,
        Exception? innerException)
        : base(message, innerException)
    {
        ErrorCode = errorCode;
        HttpStatus = httpStatus;
        ApiCode = apiCode;
        IsRetryable = isRetryable;
    }

    /// <summary>稳定错误码，取值见 <see cref="ErrorCodes"/>。</summary>
    public string ErrorCode { get; }

    /// <summary>HTTP 状态码；0 表示请求尚未拿到 HTTP 响应（或响应为 200 的接口级错误）。</summary>
    public int HttpStatus { get; }

    /// <summary>知乎接口返回的业务 Code（字符串形式）；无则为 <see langword="null"/>。</summary>
    public string? ApiCode { get; }

    /// <summary>是否值得重试（UI 可据此展示「重试」）。直答与上传类请求本层绝不自动重试。</summary>
    public bool IsRetryable { get; }

    /// <summary>未配置 Access Secret（凭据缺失或为空）。</summary>
    /// <returns>错误码为 <see cref="ErrorCodes.AuthRequired"/> 的异常。</returns>
    public static ZhihuApiException AuthRequired()
        => new(ErrorCodes.AuthRequired, "未配置知乎 Access Secret，请到设置中填写。", 0, null, false, null);

    /// <summary>Access Secret 无效或已失效（HTTP 401/403、业务码 20001）。</summary>
    /// <param name="detail">可选的诊断信息（不会包含密钥）。</param>
    /// <returns>错误码为 <see cref="ErrorCodes.AuthInvalid"/> 的异常。</returns>
    public static ZhihuApiException AuthInvalid(string? detail = null)
        => new(ErrorCodes.AuthInvalid, WithDetail("知乎 Access Secret 无效或已失效，请到设置中更新。", detail), 0, null, false, null);

    /// <summary>按知乎业务错误码映射异常。</summary>
    /// <list type="bullet">
    /// <item>10001 → <see cref="ErrorCodes.InvalidArgument"/>；</item>
    /// <item>20001 → <see cref="ErrorCodes.AuthInvalid"/>；</item>
    /// <item>30001 → <see cref="ErrorCodes.RateLimited"/>（可重试）；</item>
    /// <item>30002 → <see cref="ErrorCodes.QuotaExceeded"/>（当日额度耗尽，不可重试）；</item>
    /// <item>90001 / 未知非零 → <see cref="ErrorCodes.ServerError"/>（90001 可重试）。</item>
    /// </list>
    /// <param name="apiCode">知乎业务 Code（字符串或数字均可，空白视为未知）。</param>
    /// <param name="message">知乎返回的 Message，用于补充诊断信息。</param>
    /// <param name="httpStatus">可选的 HTTP 状态码。</param>
    /// <returns>映射后的异常。</returns>
    public static ZhihuApiException FromApiCode(string? apiCode, string? message = null, int httpStatus = 0)
    {
        var code = apiCode?.Trim();
        return code switch
        {
            "10001" => new(
                ErrorCodes.InvalidArgument,
                string.IsNullOrWhiteSpace(message) ? "知乎接口参数错误。" : WithDetail("知乎接口参数错误。", message),
                httpStatus, code, false, null),
            "20001" => new(
                ErrorCodes.AuthInvalid,
                "知乎 Access Secret 无效或已失效，请到设置中更新。",
                httpStatus, code, false, null),
            "30001" => new(
                ErrorCodes.RateLimited,
                "请求太频繁，请稍后重试。",
                httpStatus, code, true, null),
            "30002" => new(
                ErrorCodes.QuotaExceeded,
                "知乎接口今日额度已用完，请明天再试。",
                httpStatus, code, false, null),
            "90001" => new(
                ErrorCodes.ServerError,
                "知乎服务暂时不可用，请稍后重试。",
                httpStatus, code, true, null),
            _ => new(
                ErrorCodes.ServerError,
                string.IsNullOrWhiteSpace(message) ? "知乎接口返回未知错误。" : WithDetail("知乎接口返回未知错误。", message),
                httpStatus,
                string.IsNullOrWhiteSpace(code) ? null : code,
                true,
                null),
        };
    }

    /// <summary>按知乎业务错误码（数字）映射异常，见 <see cref="FromApiCode(string?, string?, int)"/>。</summary>
    /// <param name="apiCode">知乎业务 Code。</param>
    /// <param name="message">知乎返回的 Message。</param>
    /// <param name="httpStatus">可选的 HTTP 状态码。</param>
    /// <returns>映射后的异常。</returns>
    public static ZhihuApiException FromApiCode(int apiCode, string? message = null, int httpStatus = 0)
        => FromApiCode(apiCode.ToString(System.Globalization.CultureInfo.InvariantCulture), message, httpStatus);

    /// <summary>按 HTTP 状态码映射异常。</summary>
    /// <list type="bullet">
    /// <item>401/403 → <see cref="ErrorCodes.AuthInvalid"/>；</item>
    /// <item>408 → <see cref="ErrorCodes.Timeout"/>；</item>
    /// <item>429 → <see cref="ErrorCodes.RateLimited"/>；</item>
    /// <item>5xx → <see cref="ErrorCodes.ServerError"/>（可重试）；</item>
    /// <item>其它非 2xx → <see cref="ErrorCodes.ServerError"/>（不可重试，通常为请求不被接受）。</item>
    /// </list>
    /// <param name="httpStatus">HTTP 状态码。</param>
    /// <param name="message">可选的接口 Message（用于诊断）。</param>
    /// <param name="apiCode">可选的知乎业务 Code。</param>
    /// <returns>映射后的异常。</returns>
    public static ZhihuApiException FromHttpStatus(int httpStatus, string? message = null, string? apiCode = null)
    {
        return httpStatus switch
        {
            401 or 403 => new(
                ErrorCodes.AuthInvalid,
                "知乎 Access Secret 无效或已失效，请到设置中更新。",
                httpStatus, apiCode, false, null),
            408 => new(ErrorCodes.Timeout, "请求超时，请稍后重试。", httpStatus, apiCode, true, null),
            429 => new(ErrorCodes.RateLimited, "请求太频繁，请稍后重试。", httpStatus, apiCode, true, null),
            >= 500 => new(ErrorCodes.ServerError, "知乎服务暂时不可用，请稍后重试。", httpStatus, apiCode, true, null),
            _ => new(
                ErrorCodes.ServerError,
                string.IsNullOrWhiteSpace(message) ? "知乎接口调用失败。" : WithDetail("知乎接口调用失败。", message),
                httpStatus, apiCode, false, null),
        };
    }

    /// <summary>把任意异常映射为本异常（已是本类型则原样返回）。</summary>
    /// <param name="exception">原始异常。</param>
    /// <returns>映射后的异常。</returns>
    public static ZhihuApiException FromException(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception switch
        {
            ZhihuApiException known => known,
            OperationCanceledException => Timeout(exception),
            HttpRequestException => NetworkError(exception),
            IOException => NetworkError(exception),
            JsonException => ServerError("响应解析失败。", exception),
            _ => ServerError("知乎接口调用失败。", exception),
        };
    }

    /// <summary>请求频率受限（HTTP 429 或业务码 30001），可稍后重试。</summary>
    /// <param name="detail">可选的诊断信息。</param>
    /// <returns>错误码为 <see cref="ErrorCodes.RateLimited"/> 的异常。</returns>
    public static ZhihuApiException RateLimited(string? detail = null)
        => new(ErrorCodes.RateLimited, WithDetail("请求太频繁，请稍后重试。", detail), 0, null, true, null);

    /// <summary>请求超时。</summary>
    /// <param name="innerException">可选的内部异常。</param>
    /// <returns>错误码为 <see cref="ErrorCodes.Timeout"/> 的异常。</returns>
    public static ZhihuApiException Timeout(Exception? innerException = null)
        => new(ErrorCodes.Timeout, "请求超时，请稍后重试。", 0, null, true, innerException);

    /// <summary>网络不可用（断网 / DNS / 连接失败 / 读取中断）。</summary>
    /// <param name="innerException">可选的内部异常。</param>
    /// <returns>错误码为 <see cref="ErrorCodes.NetworkError"/> 的异常。</returns>
    public static ZhihuApiException NetworkError(Exception? innerException = null)
        => new(ErrorCodes.NetworkError, "网络不可用或请求失败，请检查网络后重试。", 0, null, true, innerException);

    /// <summary>知乎服务端错误（HTTP 5xx、业务码 90001、响应解析失败）。</summary>
    /// <param name="detail">可选的诊断信息。</param>
    /// <param name="innerException">可选的内部异常。</param>
    /// <returns>错误码为 <see cref="ErrorCodes.ServerError"/> 的异常。</returns>
    public static ZhihuApiException ServerError(string? detail = null, Exception? innerException = null)
        => new(ErrorCodes.ServerError, WithDetail("知乎服务暂时不可用，请稍后重试。", detail), 0, null, true, innerException);

    /// <summary>直答流式传输中断（finish_reason=error、流异常结束等）。</summary>
    /// <param name="detail">可选的诊断信息。</param>
    /// <returns>错误码为 <see cref="ErrorCodes.StreamInterrupted"/> 的异常。</returns>
    public static ZhihuApiException StreamInterrupted(string? detail = null)
        => new(ErrorCodes.StreamInterrupted, WithDetail("回答流式传输中断，请重试。", detail), 0, null, true, null);

    /// <summary>调用参数不合法（空搜索词、空直答原文等）。</summary>
    /// <param name="message">中文错误说明。</param>
    /// <returns>错误码为 <see cref="ErrorCodes.InvalidArgument"/> 的异常。</returns>
    public static ZhihuApiException InvalidArgument(string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        return new(ErrorCodes.InvalidArgument, message, 0, null, false, null);
    }

    /// <summary>拼接诊断信息：折叠换行/连续空白并截断，避免异常消息被注入排版或无限变长。</summary>
    private static string WithDetail(string message, string? detail)
    {
        if (string.IsNullOrWhiteSpace(detail))
        {
            return message;
        }

        var builder = new System.Text.StringBuilder(Math.Min(detail.Length, MaxDetailLength));
        var lastWasSpace = false;
        foreach (var ch in detail)
        {
            if (char.IsWhiteSpace(ch) || char.IsControl(ch))
            {
                if (!lastWasSpace && builder.Length > 0)
                {
                    builder.Append(' ');
                    lastWasSpace = true;
                }

                continue;
            }

            builder.Append(ch);
            lastWasSpace = false;
            if (builder.Length >= MaxDetailLength)
            {
                break;
            }
        }

        var cleaned = builder.ToString().Trim();
        return cleaned.Length == 0 ? message : $"{message}（{cleaned}）";
    }
}
