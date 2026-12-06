using Zhiwei.Core.Recognition;

namespace Zhiwei.Core.Actions;

/// <summary>
/// 把识别结果翻译成可安全执行的 Shell 动作（docs/01 §8.4、D-019、D-032）：
/// <list type="bullet">
/// <item>链接：只允许 http(s)，裸域名补 https://，非法协议不产生动作；</item>
/// <item>路径：<c>%VAR%</c> 先展开；目录/普通文件用资源管理器打开；</item>
/// <item>危险后缀（exe/bat/cmd/ps1/msi/lnk）：只定位（explorer /select）绝不运行；</item>
/// <item>路径不存在：不产生动作（浮条不显示按钮），避免点了才报错。</item>
/// </list>
/// 本类不引用 WPF/Native，也不启动进程，可在无桌面环境下单测。
/// </summary>
public sealed class SelectionActionPlanner
{
    private readonly IRecognitionEngine _recognizer;
    private readonly IPathProbe _pathProbe;

    /// <summary>使用默认识别器与真实文件系统探测。</summary>
    public SelectionActionPlanner()
        : this(null, null)
    {
    }

    /// <summary>注入识别器与路径探测，便于单测。</summary>
    public SelectionActionPlanner(IRecognitionEngine? recognizer, IPathProbe? pathProbe)
    {
        _recognizer = recognizer ?? TextRecognizer.Default;
        _pathProbe = pathProbe ?? FileSystemPathProbe.Instance;
    }

    /// <summary>对选区文本分类并生成动作计划；永不抛出异常。</summary>
    public ActionPlan Plan(string? text)
    {
        RecognitionResult recognition;
        try
        {
            recognition = _recognizer.Recognize(text);
        }
        catch (Exception)
        {
            // 识别器异常不应让浮条流程崩溃（App 侧已在后台线程 + 异常保护中调用）。
            return ActionPlan.Empty;
        }

        return new ActionPlan(recognition, PlanShellAction(recognition));
    }

    private ShellAction? PlanShellAction(RecognitionResult recognition)
    {
        if (recognition.Matches.Count == 0)
        {
            return null;
        }

        return recognition.Matches[0] switch
        {
            LinkMatch link => PlanLink(link),
            PathMatch path => PlanPath(path),
            _ => null,
        };
    }

    private static ShellAction? PlanLink(LinkMatch link)
    {
        return LinkTargetNormalizer.TryNormalize(link.Payload, out var uri)
            ? new ShellAction(ShellActionKind.OpenUrl, uri.AbsoluteUri)
            : null;
    }

    private ShellAction? PlanPath(PathMatch path)
    {
        var target = ExpandPath(path.Payload);
        if (target.Length == 0)
        {
            return null;
        }

        if (_pathProbe.DirectoryExists(target))
        {
            return new ShellAction(ShellActionKind.OpenPath, target);
        }

        if (!_pathProbe.FileExists(target))
        {
            // docs/01 D-032：路径不存在时整个动作位不显示。
            return null;
        }

        var isRunnable = path.IsExecutable || ExecutableFileTypes.IsPotentiallyRunnable(target);
        return new ShellAction(
            isRunnable ? ShellActionKind.RevealPath : ShellActionKind.OpenPath,
            target);
    }

    private static string ExpandPath(string payload)
    {
        if (payload.IndexOf('%') < 0)
        {
            return payload;
        }

        var expanded = Environment.ExpandEnvironmentVariables(payload);
        // 环境变量不存在时 ExpandEnvironmentVariables 会原样保留 %NAME%，此时不执行。
        return expanded.Contains('%') ? string.Empty : expanded;
    }
}
