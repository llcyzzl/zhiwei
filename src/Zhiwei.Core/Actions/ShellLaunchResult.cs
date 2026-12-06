namespace Zhiwei.Core.Actions;

/// <summary>Shell 动作执行结果；失败时携带统一错误码（见 <see cref="ErrorCodes"/>），供浮条显示轻量提示。</summary>
/// <param name="Success">是否已成功交给系统 Shell。</param>
/// <param name="ErrorCode">失败时的 ErrorCodes 常量；成功为 null。</param>
/// <param name="Detail">失败细节（仅用于 Trace，禁止包含选中文本等敏感内容）。</param>
public sealed record ShellLaunchResult(bool Success, string? ErrorCode, string? Detail)
{
    /// <summary>动作已成功交给系统。</summary>
    public static ShellLaunchResult Ok { get; } = new(true, null, null);

    /// <summary>动作被拒绝或执行失败。</summary>
    public static ShellLaunchResult Fail(string errorCode, string? detail = null) => new(false, errorCode, detail);
}
