namespace Zhiwei.Core.Actions;

/// <summary>
/// 动作执行抽象：真实实现位于 App 层（Process.Start + UseShellExecute / explorer /select），
/// 纯逻辑层只决定「做什么」，单测用假实现验证「不执行/不误运行」。
/// </summary>
public interface IShellLauncher
{
    /// <summary>执行动作；实现方不得抛出异常，失败时返回带错误码的 <see cref="ShellLaunchResult"/>。</summary>
    ShellLaunchResult Launch(ShellAction action);
}
