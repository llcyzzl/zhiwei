using Zhiwei.Core.Recognition;

namespace Zhiwei.Core.Actions;

/// <summary>
/// 一次选区文本的完整动作计划：识别结果（决定浮条显示哪些按钮）+ 可执行的 Shell 动作。
/// </summary>
/// <param name="Recognition">识别结果；没有匹配时 <see cref="RecognitionResult.Matches"/> 为空。</param>
/// <param name="ShellAction">链接/路径动作；无法安全执行（协议非法、路径不存在等）时为 null。</param>
public sealed record ActionPlan(RecognitionResult Recognition, ShellAction? ShellAction)
{
    /// <summary>空计划（未识别到任何动作）。</summary>
    public static ActionPlan Empty { get; } = new(RecognitionResult.Empty, null);

    /// <summary>是否有可执行的链接/路径动作；浮条据此显示或隐藏第二个按钮。</summary>
    public bool HasShellAction => ShellAction is not null;

    /// <summary>按钮 tooltip 用的简短目标描述（域名/文件名）；没有匹配时为 null。</summary>
    public string? TargetDisplayText =>
        Recognition.Matches.Count == 0 ? null : Recognition.Matches[0].DisplayText;
}
