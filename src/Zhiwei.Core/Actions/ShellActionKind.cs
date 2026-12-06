namespace Zhiwei.Core.Actions;

/// <summary>
/// Shell 动作种类（docs/01 §8.4）：
/// 链接用默认浏览器打开；普通文件夹/文件直接打开；可执行文件/脚本只定位不运行。
/// </summary>
public enum ShellActionKind
{
    /// <summary>用系统默认浏览器打开 http(s) 链接。</summary>
    OpenUrl = 1,

    /// <summary>用资源管理器打开文件夹，或用关联程序打开普通文件。</summary>
    OpenPath = 2,

    /// <summary>在资源管理器中定位（explorer /select），绝不执行目标。</summary>
    RevealPath = 3,
}
