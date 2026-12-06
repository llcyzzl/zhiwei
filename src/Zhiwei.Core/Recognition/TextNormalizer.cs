using System.Globalization;

namespace Zhiwei.Core.Recognition;

/// <summary>
/// 选区文本归一化：Trim、去掉首尾不可见字符（空白、控制符、零宽/格式字符），
/// 内部内容一字不改，只标注是否多行。长度策略（400 字符上限）由
/// <see cref="TextRecognizer"/> 统一决定，归一化本身不做截断。
/// </summary>
/// <remarks>
/// 纯函数：不抛异常。null、空串、空白串都返回空的 <see cref="NormalizedText"/>。
/// </remarks>
public static class TextNormalizer
{
    /// <summary>归一化文本。</summary>
    /// <param name="text">选区原始文本，可为 null。</param>
    /// <returns>首尾不可见字符已去除、并标注是否多行的结果。</returns>
    public static NormalizedText Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return new NormalizedText(text ?? string.Empty, string.Empty, IsMultiLine: false);
        }

        var start = 0;
        var end = text.Length;
        while (start < end && IsOuterInvisible(text[start]))
        {
            start++;
        }

        while (end > start && IsOuterInvisible(text[end - 1]))
        {
            end--;
        }

        var normalized = start == 0 && end == text.Length ? text : text[start..end];
        var isMultiLine = ContainsLineBreak(normalized.AsSpan());
        return new NormalizedText(text, normalized, isMultiLine);
    }

    /// <summary>
    /// 判断字符是否属于"首尾不可见"：空白（含全角空格）、控制符、
    /// 以及 Unicode Format 类（BOM、零宽空格 U+200B、方向控制符等）。
    /// </summary>
    private static bool IsOuterInvisible(char value)
        => char.IsWhiteSpace(value)
           || char.IsControl(value)
           || CharUnicodeInfo.GetUnicodeCategory(value) == UnicodeCategory.Format;

    private static bool ContainsLineBreak(ReadOnlySpan<char> text)
    {
        foreach (var value in text)
        {
            if (value is '\r' or '\n' or '\u0085' or '\u2028' or '\u2029')
            {
                return true;
            }
        }

        return false;
    }
}
