namespace Zhiwei.Core;

/// <summary>
/// 稳定错误码。规则：新增错误码只加不改；UI 按错误码给文案与建议动作，日志带错误码。
/// </summary>
public static class ErrorCodes
{
    // 输入/参数
    public const string InvalidArgument = "INVALID_ARGUMENT";
    public const string SelectionEmpty = "SELECTION_EMPTY";
    public const string SelectionTooLong = "SELECTION_TOO_LONG";

    // 知乎鉴权与额度
    public const string AuthRequired = "AUTH_REQUIRED";
    public const string AuthInvalid = "AUTH_INVALID";
    public const string QuotaExceeded = "QUOTA_EXCEEDED";
    public const string RateLimited = "RATE_LIMITED";
    public const string BudgetSoftLimit = "BUDGET_SOFT_LIMIT";

    // 网络
    public const string NetworkError = "NETWORK_ERROR";
    public const string Timeout = "TIMEOUT";
    public const string ServerError = "SERVER_ERROR";
    public const string StreamInterrupted = "STREAM_INTERRUPTED";

    // 本地能力
    public const string ClipboardBusy = "CLIPBOARD_BUSY";
    public const string ClipboardRestoreFailed = "CLIPBOARD_RESTORE_FAILED";
    public const string UiaUnavailable = "UIA_UNAVAILABLE";
    public const string AccessibleUnavailable = "ACCESSIBLE_UNAVAILABLE";
    public const string CaptureFailed = "CAPTURE_FAILED";

    // 浮条动作执行（docs/01 §8.4）
    public const string LinkInvalid = "LINK_INVALID";
    public const string PathNotFound = "PATH_NOT_FOUND";
    public const string ShellLaunchFailed = "SHELL_LAUNCH_FAILED";

    // 存储/配置
    public const string StorageError = "STORAGE_ERROR";
    public const string SecretStoreUnavailable = "SECRET_STORE_UNAVAILABLE";
    public const string ConfigInvalid = "CONFIG_INVALID";

    /// <summary>所有已定义错误码（测试/文档一致性用）。</summary>
    public static IReadOnlyCollection<string> All { get; } =
    [
        InvalidArgument, SelectionEmpty, SelectionTooLong,
        AuthRequired, AuthInvalid, QuotaExceeded, RateLimited, BudgetSoftLimit,
        NetworkError, Timeout, ServerError, StreamInterrupted,
        ClipboardBusy, ClipboardRestoreFailed, UiaUnavailable, AccessibleUnavailable, CaptureFailed,
        LinkInvalid, PathNotFound, ShellLaunchFailed,
        StorageError, SecretStoreUnavailable, ConfigInvalid,
    ];
}
