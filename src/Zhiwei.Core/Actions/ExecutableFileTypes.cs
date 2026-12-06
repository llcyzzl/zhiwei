namespace Zhiwei.Core.Actions;

/// <summary>
/// 可能被 ShellExecute 直接执行、或会被解释器加载执行的扩展名（docs/01 §8.4「危险后缀只定位不运行」）。
/// 除 .exe/.bat/.cmd/.ps1/.msi 外，还包含 .lnk：快捷方式可能指向任意可执行目标，同样只定位。
/// 规划层对 <c>PathMatch.IsExecutable</c> 与本类做「或」判断，执行层再做一次双保险。
/// </summary>
public static class ExecutableFileTypes
{
    private static readonly HashSet<string> RunnableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe",
        ".bat",
        ".cmd",
        ".ps1",
        ".msi",
        ".lnk",
    };

    /// <summary>判断路径是否属于「危险后缀」。</summary>
    public static bool IsPotentiallyRunnable(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var text = path.Trim().TrimEnd('\\', '/');
        var lastDot = text.LastIndexOf('.');
        if (lastDot < 0 || lastDot == text.Length - 1)
        {
            return false;
        }

        // 点必须落在最后一段路径内；".\dir.exe\file" 这类目录名里的点不算扩展名。
        var lastSeparator = text.LastIndexOfAny(['\\', '/']);
        if (lastSeparator > lastDot)
        {
            return false;
        }

        return RunnableExtensions.Contains(text[lastDot..]);
    }
}
