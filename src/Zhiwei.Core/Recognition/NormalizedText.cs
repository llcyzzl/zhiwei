namespace Zhiwei.Core.Recognition;

/// <summary>选区文本的归一化结果。</summary>
/// <param name="Original">调用方传入的原始文本；调用方传 null 时为空串。</param>
/// <param name="Text">去掉首尾空白、控制符与零宽/格式字符后的文本；内部内容保持原样。</param>
/// <param name="IsMultiLine">归一化后的文本是否包含换行（多行文本不做链接/路径识别）。</param>
public sealed record NormalizedText(string Original, string Text, bool IsMultiLine)
{
    /// <summary>归一化后为空：原始文本为 null/空，或全部由不可见字符组成。</summary>
    public bool IsEmpty => Text.Length == 0;

    /// <summary>归一化后文本的 UTF-16 长度（即 <see cref="Text"/> 的 Length）。</summary>
    public int Length => Text.Length;
}
