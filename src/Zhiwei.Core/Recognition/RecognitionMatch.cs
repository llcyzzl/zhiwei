namespace Zhiwei.Core.Recognition;

/// <summary>识别到的结构化内容类型。</summary>
public enum RecognitionMatchKind
{
    /// <summary>链接：http(s)、www. 前缀或保守识别的裸域名。</summary>
    Link = 1,

    /// <summary>Windows 本地路径：盘符、UNC 或环境变量前缀。</summary>
    Path = 2,
}

/// <summary>
/// 识别到的结构化内容（链接或路径）的公共基类。UI 展示用
/// <see cref="DisplayText"/>，动作执行层使用 <see cref="Payload"/>。
/// </summary>
public abstract record RecognitionMatch
{
    private protected RecognitionMatch(RecognitionMatchKind kind, string originalText, string payload)
    {
        Kind = kind;
        OriginalText = originalText;
        Payload = payload;
    }

    /// <summary>匹配类型，用于选择图标与执行分支。</summary>
    public RecognitionMatchKind Kind { get; }

    /// <summary>
    /// 选区中参与识别的原始片段：已去掉包裹引号与尾部标点；链接不会补全协议，
    /// 路径保留用户书写的分隔符形式（规范化结果见 <see cref="Payload"/>）。
    /// </summary>
    public string OriginalText { get; }

    /// <summary>
    /// 动作载荷：链接为原始串（www./裸域名可能省略协议，由执行层补全），
    /// 路径为规范化后的 Windows 路径（统一反斜杠、盘符大写）。
    /// </summary>
    public string Payload { get; }

    /// <summary>UI 展示文本：链接为展示域名，路径为文件名。</summary>
    public abstract string DisplayText { get; }
}
