namespace Zhiwei.Core.Actions;

/// <summary>
/// 一个待执行的 Shell 动作。由纯逻辑层（<see cref="SelectionActionPlanner"/>）生成，
/// 由 App 层的 <see cref="IShellLauncher"/> 实现执行；Core 不直接触碰进程/资源管理器。
/// </summary>
/// <param name="Kind">动作种类。</param>
/// <param name="Target">已经过规范化/环境变量展开的目标：URL 为绝对 http(s) URI，路径为本地绝对路径或 UNC 路径。</param>
public sealed record ShellAction(ShellActionKind Kind, string Target);
