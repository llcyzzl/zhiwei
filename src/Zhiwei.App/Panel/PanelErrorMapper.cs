using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using Zhiwei.Core;

namespace Zhiwei.App.Panel;

/// <summary>错误卡展示内容（错误码 + 人话 + 是否可重试）。</summary>
internal sealed record PanelError(string Code, string Title, string Message, bool Retryable);

/// <summary>
/// 把异常 / 错误码映射成人话错误卡。
/// 知乎客户端（另一路实现）可能抛自定义异常：优先从异常 Data、ErrorCode/Code 属性、Message 中识别 <see cref="ErrorCodes"/> 常量。
/// </summary>
internal static class PanelErrorMapper
{
    private static readonly string[] CodeKeys = ["ErrorCode", "Code"];

    /// <summary>从异常映射展示内容。</summary>
    public static PanelError FromException(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return FromCode(ExtractCode(exception) ?? Classify(exception));
    }

    /// <summary>按错误码映射展示内容（未知码回落「操作失败」）。</summary>
    public static PanelError FromCode(string? code)
    {
        var displayCode = string.IsNullOrWhiteSpace(code) ? "UNKNOWN" : code.Trim();
        return displayCode switch
        {
            ErrorCodes.AuthRequired or ErrorCodes.AuthInvalid => new PanelError(
                displayCode,
                "需要配置知乎 Secret",
                "请先在设置中填入知乎 Access Secret，然后再试。",
                Retryable: false),
            ErrorCodes.QuotaExceeded or ErrorCodes.BudgetSoftLimit => new PanelError(
                displayCode,
                "今日额度不足",
                "知乎接口额度已用完，明天 0 点重置。",
                Retryable: false),
            ErrorCodes.RateLimited => new PanelError(
                displayCode,
                "请求太频繁",
                "稍等片刻再重试。",
                Retryable: true),
            ErrorCodes.Timeout => new PanelError(
                displayCode,
                "请求超时",
                "网络较慢或服务没有响应，请重试。",
                Retryable: true),
            ErrorCodes.NetworkError => new PanelError(
                displayCode,
                "网络不可用",
                "请检查网络连接后重试。",
                Retryable: true),
            ErrorCodes.ServerError => new PanelError(
                displayCode,
                "知乎服务异常",
                "服务暂时不可用，请稍后重试。",
                Retryable: true),
            ErrorCodes.StreamInterrupted => new PanelError(
                displayCode,
                "回答生成中断",
                "已保留已生成的内容，可重试。",
                Retryable: true),
            ErrorCodes.InvalidArgument or ErrorCodes.SelectionEmpty => new PanelError(
                displayCode,
                "内容无法处理",
                "选中的内容为空或格式不支持。",
                Retryable: false),
            ErrorCodes.SelectionTooLong => new PanelError(
                displayCode,
                "内容过长",
                "选中的文字过长，请缩短后重试。",
                Retryable: false),
            _ => new PanelError(
                displayCode,
                "操作失败",
                "服务暂时不可用，请稍后重试。",
                Retryable: true),
        };
    }

    /// <summary>按异常类型粗分类（客户端没有抛出错误码时的兜底）。</summary>
    private static string? Classify(Exception exception) => exception switch
    {
        TimeoutException => ErrorCodes.Timeout,
        HttpRequestException => ErrorCodes.NetworkError,
        SocketException => ErrorCodes.NetworkError,
        IOException => ErrorCodes.NetworkError,
        OperationCanceledException => ErrorCodes.Timeout,
        _ => null,
    };

    /// <summary>从异常中提取已知错误码（Data → Message → 公共属性）。</summary>
    private static string? ExtractCode(Exception exception)
    {
        foreach (var key in CodeKeys)
        {
            try
            {
                if (exception.Data.Contains(key) && exception.Data[key] is string dataCode)
                {
                    var normalized = Normalize(dataCode);
                    if (normalized is not null)
                    {
                        return normalized;
                    }
                }
            }
            catch (Exception extractionException) when (extractionException is InvalidOperationException)
            {
                // 个别异常类型的 Data 不可枚举，忽略即可。
            }
        }

        var message = exception.Message;
        foreach (var known in ErrorCodes.All)
        {
            if (message.Contains(known, StringComparison.OrdinalIgnoreCase))
            {
                return known;
            }
        }

        foreach (var key in CodeKeys)
        {
            try
            {
                var property = exception.GetType().GetProperty(key, BindingFlags.Public | BindingFlags.Instance);
                if (property?.GetValue(exception) is string propertyCode && Normalize(propertyCode) is { } normalized)
                {
                    return normalized;
                }
            }
            catch (Exception propertyException) when (propertyException is TargetInvocationException or MethodAccessException or NotSupportedException)
            {
                // 读取属性失败时继续尝试下一个来源。
            }
        }

        return null;
    }

    /// <summary>把任意写法归一化为 <see cref="ErrorCodes"/> 中的常量；未知码返回 null。</summary>
    private static string? Normalize(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return null;
        }

        var trimmed = code.Trim();
        foreach (var known in ErrorCodes.All)
        {
            if (string.Equals(known, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return known;
            }
        }

        return null;
    }
}
