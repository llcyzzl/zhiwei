namespace Zhiwei.App.Panel;

/// <summary>
/// 结果面板的展示模式，与浮条动作一一对应（docs/01 §8.4）。
/// </summary>
public enum PanelMode
{
    /// <summary>词典 / 在线翻译。</summary>
    Translate = 0,

    /// <summary>知乎搜索。</summary>
    Search = 1,

    /// <summary>问知乎直答（流式）。</summary>
    AskZhihu = 2,
}
