using System.Diagnostics;
using System.IO;
using Zhiwei.Core;
using Zhiwei.Core.Actions;

namespace Zhiwei.App;

/// <summary>
/// 浮条动作的真实执行层（docs/01 §8.4）：
/// <list type="bullet">
/// <item>链接：仍用 <see cref="LinkTargetNormalizer"/> 做二次校验，只把 http(s) 交给默认浏览器；</item>
/// <item>普通文件/文件夹：ShellExecute 打开；</item>
/// <item>可执行文件/脚本（exe/bat/cmd/ps1/msi/lnk）：只调用 explorer /select 定位，绝不执行；</item>
/// <item>失败返回统一错误码，由浮条显示轻量状态文字（不弹 MessageBox、不抢焦点）。</item>
/// </list>
/// 执行层位于 App 是因为进程启动属于 UI 运行时能力；Core 只负责「决定做什么」。
/// </summary>
public sealed class ShellLauncher : IShellLauncher
{
    private const string ExplorerExecutable = "explorer.exe";

    /// <inheritdoc />
    public ShellLaunchResult Launch(ShellAction action)
    {
        if (action is null || string.IsNullOrWhiteSpace(action.Target))
        {
            return ShellLaunchResult.Fail(ErrorCodes.InvalidArgument, "empty shell action");
        }

        try
        {
            return action.Kind switch
            {
                ShellActionKind.OpenUrl => OpenUrl(action.Target),
                ShellActionKind.OpenPath => OpenPath(action.Target),
                ShellActionKind.RevealPath => RevealPath(action.Target),
                _ => ShellLaunchResult.Fail(ErrorCodes.InvalidArgument, $"unknown action kind {action.Kind}"),
            };
        }
        catch (Exception ex)
        {
            // 不记录目标正文（可能含用户路径/链接），只记录错误本身。
            Trace.TraceError($"[action] shell launch failed kind={action.Kind}: {ex.GetType().Name}: {ex.Message}");
            return ShellLaunchResult.Fail(ErrorCodes.ShellLaunchFailed, ex.Message);
        }
    }

    private static ShellLaunchResult OpenUrl(string target)
    {
        if (!LinkTargetNormalizer.TryNormalize(target, out var uri))
        {
            return ShellLaunchResult.Fail(ErrorCodes.LinkInvalid, "target is not an http(s) url");
        }

        return StartShell(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
    }

    private static ShellLaunchResult OpenPath(string target)
    {
        var path = Environment.ExpandEnvironmentVariables(target);

        // 双保险：即使规划层漏判，危险后缀也只定位不运行。
        if (ExecutableFileTypes.IsPotentiallyRunnable(path))
        {
            return RevealPath(path);
        }

        if (!Directory.Exists(path) && !File.Exists(path))
        {
            return ShellLaunchResult.Fail(ErrorCodes.PathNotFound, "target path no longer exists");
        }

        return StartShell(new ProcessStartInfo { FileName = path, UseShellExecute = true });
    }

    private static ShellLaunchResult RevealPath(string target)
    {
        var path = Environment.ExpandEnvironmentVariables(target);
        if (!File.Exists(path))
        {
            return ShellLaunchResult.Fail(ErrorCodes.PathNotFound, "target file no longer exists");
        }

        // explorer 的 /select 参数格式是「/select,<path>」；路径整体加引号以支持空格。
        var startInfo = new ProcessStartInfo
        {
            FileName = ExplorerExecutable,
            Arguments = $"/select,\"{path.Replace("\"", string.Empty, StringComparison.Ordinal)}\"",
            UseShellExecute = true,
        };
        return StartShell(startInfo);
    }

    private static ShellLaunchResult StartShell(ProcessStartInfo startInfo)
    {
        _ = Process.Start(startInfo);
        return ShellLaunchResult.Ok;
    }
}
