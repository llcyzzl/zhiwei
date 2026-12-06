namespace Zhiwei.Core.Recognition;

/// <summary>
/// 识别规则的可调参数。默认值与产品规范一致：选区超过 400 个 UTF-16 字符时，
/// 不再做链接/路径这类结构化识别（仍可搜索、翻译、问知乎），避免长文本被误识别。
/// </summary>
public sealed class RecognitionOptions
{
    /// <summary>默认配置（400 字符上限、启用链接与路径识别）。</summary>
    public static RecognitionOptions Default { get; } = new();

    /// <summary>
    /// 链接/路径识别的最大文本长度（UTF-16 码元）。超过该长度的文本只保留
    /// 搜索/翻译/问知乎等通用动作，并在结果中标记 <c>ErrorCodes.SelectionTooLong</c>。
    /// </summary>
    public int MaxStructuredTextLength { get; init; } = 400;
}
