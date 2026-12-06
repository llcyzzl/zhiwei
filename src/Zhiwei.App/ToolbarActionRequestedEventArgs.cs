using Zhiwei.Core.Contracts;

namespace Zhiwei.App;

/// <summary>浮条 6 个固定动作位（docs/01 §8.1）。</summary>
public enum ToolbarAction
{
    /// <summary>看山：AI 动作占位。</summary>
    KanShan = 0,

    /// <summary>打开链接 / 路径（骨架阶段不区分 payload，后续按识别结果决定）。</summary>
    LinkOrPath = 1,

    /// <summary>搜索选中文字。</summary>
    Search = 2,

    /// <summary>词典 / 翻译。</summary>
    Translate = 3,

    /// <summary>问知乎。</summary>
    AskZhihu = 4,

    /// <summary>更多动作。</summary>
    More = 5,
}

/// <summary>浮条动作点击事件；App 只记录日志，动作执行留待后续版本。</summary>
public sealed class ToolbarActionRequestedEventArgs : EventArgs
{
    public ToolbarActionRequestedEventArgs(ToolbarAction action, string text)
    {
        Action = action;
        Text = text;
    }

    public ToolbarAction Action { get; }

    /// <summary>浮条显示时的取词文本（可能为空：手动测试或取词失败）。</summary>
    public string Text { get; }

    /// <summary>到 Core 领域动作的映射，便于后续接入动作管线。</summary>
    public ActionKind Kind => Action switch
    {
        ToolbarAction.LinkOrPath => ActionKind.OpenLink,
        ToolbarAction.Search => ActionKind.Search,
        ToolbarAction.Translate => ActionKind.Translate,
        ToolbarAction.AskZhihu => ActionKind.AskZhihu,
        _ => ActionKind.More,
    };
}
