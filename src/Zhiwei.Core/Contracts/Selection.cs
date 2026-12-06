namespace Zhiwei.Core.Contracts;

/// <summary>一次划词得到的选区快照（归一化之后，UTF-16 文本）。</summary>
/// <param name="Text">选中文本，已 trim、已去掉不可见控制字符。</param>
/// <param name="Source">取词来源，用于诊断与降级统计。</param>
/// <param name="CapturedAt">取词完成的本地时间。</param>
public sealed record SelectionSnapshot(
    string Text,
    SelectionSource Source,
    DateTimeOffset CapturedAt)
{
    public bool IsEmpty => string.IsNullOrWhiteSpace(Text);

    public int Length => Text.Length;
}

/// <summary>取词来源，按可靠性排序（UIA 最准，剪贴板兼容性最好）。</summary>
public enum SelectionSource
{
    Unknown = 0,
    UiaTextPattern = 1,
    MsaaAccessible = 2,
    ClipboardSimulation = 3,
}

/// <summary>浮条上可出现的动作类型。</summary>
public enum ActionKind
{
    /// <summary>选中链接 → 在默认浏览器打开（必须用户点击）。</summary>
    OpenLink = 1,

    /// <summary>选中本地路径 → 打开或定位（exe/脚本类只定位，不运行）。</summary>
    OpenPath = 2,

    /// <summary>在知乎内搜索（默认）或全网搜索。</summary>
    Search = 3,

    /// <summary>词典/翻译。</summary>
    Translate = 4,

    /// <summary>对当前选区问知乎（直答 + 来源）。</summary>
    AskZhihu = 5,

    /// <summary>设置/历史等二级入口。</summary>
    More = 6,
}

/// <summary>识别结果：某个动作是否可用、携带什么载荷。</summary>
/// <param name="Kind">动作类型。</param>
/// <param name="Payload">链接原串、规范化路径、或搜索词。</param>
public sealed record RecognizedAction(ActionKind Kind, string Payload);

/// <summary>识别器：输入选区快照，输出可用动作（按固定排序由上层决定）。</summary>
public interface IRecognizer
{
    IReadOnlyList<RecognizedAction> Recognize(SelectionSnapshot selection);
}
