namespace Zhiwei.Core.Recognition;

/// <summary>
/// 识别前的边缘清理：先去掉包裹引号/括号（如 <c>"D:\a b\c.docx"</c>、
/// <c>（https://example.com）</c>），再反复去掉尾部标点。
/// 成对括号不截断：维基百科式的 <c>Foo_(bar)</c> 保持完整，只有"多出来的"
/// 右括号才当作句子标点剥掉，例如 <c>(https://example.com/foo)</c> 剥掉外层一对，
/// <c>https://example.com/foo)</c> 剥掉孤立的右括号。
/// </summary>
internal static class TextEdgeCleaner
{
    private const int MaxCleanIterations = 8;

    /// <summary>链接尾部标点（中英文句读号）。</summary>
    private static readonly char[] LinkTrailingPunctuation =
    [
        '。', '，', '、', '；', '：', '！', '？', '．', '…',
        ',', '.', ';', ':', '!', '?',
    ];

    /// <summary>路径尾部标点（中英文句读号；不含 '.'，因为点号是合法扩展名分隔符）。</summary>
    private static readonly char[] PathTrailingPunctuation =
    [
        '。', '，', '、', '；', '：', '！', '？', '．', '…',
        ',', ';', ':', '!', '?',
    ];

    /// <summary>可成对剥离的包裹符。</summary>
    private static readonly (char Opening, char Closing)[] WrapperPairs =
    [
        ('"', '"'),
        ('\'', '\''),
        ('“', '”'),
        ('‘', '’'),
        ('「', '」'),
        ('『', '』'),
        ('(', ')'),
        ('（', '）'),
        ('[', ']'),
        ('【', '】'),
        ('{', '}'),
        ('〈', '〉'),
        ('《', '》'),
        ('<', '>'),
    ];

    /// <summary>清理链接候选串（去包裹符号与尾部标点）。</summary>
    public static string CleanLinkCandidate(string text)
        => Clean(text, TrimTrailingLinkPunctuation, static _ => { });

    /// <summary>清理路径候选串（去包裹符号与尾部标点），并告知是否被引号包裹。</summary>
    public static string CleanPathCandidate(string text, out bool wasWrappedInQuotes)
    {
        var quoted = false;
        var cleaned = Clean(
            text,
            TrimTrailingPathPunctuation,
            opening =>
            {
                if (IsQuote(opening))
                {
                    quoted = true;
                }
            });

        wasWrappedInQuotes = quoted;
        return cleaned;
    }

    private static string Clean(string text, Func<string, string> trimTrailing, Action<char> onUnwrap)
    {
        var current = text;
        for (var i = 0; i < MaxCleanIterations; i++)
        {
            var unwrapped = TryUnwrap(current, out var opening);
            if (unwrapped is not null)
            {
                onUnwrap(opening);
                current = unwrapped;
                continue;
            }

            var trimmed = trimTrailing(current);
            if (trimmed == current)
            {
                break;
            }

            current = trimmed;
        }

        return current;
    }

    private static string? TryUnwrap(string text, out char opening)
    {
        opening = '\0';
        if (text.Length < 2)
        {
            return null;
        }

        var first = text[0];
        var last = text[^1];
        foreach (var (pairOpening, pairClosing) in WrapperPairs)
        {
            if (first == pairOpening && last == pairClosing)
            {
                opening = pairOpening;
                return text[1..^1];
            }
        }

        return null;
    }

    private static string TrimTrailingLinkPunctuation(string text)
    {
        while (text.Length > 0)
        {
            var last = text[^1];
            if (Array.IndexOf(LinkTrailingPunctuation, last) >= 0)
            {
                text = text[..^1];
                continue;
            }

            if (TryGetOpeningBracket(last, out var opening) && ShouldStripClosingBracket(text, last, opening))
            {
                text = text[..^1];
                continue;
            }

            break;
        }

        return text;
    }

    private static string TrimTrailingPathPunctuation(string text)
    {
        while (text.Length > 0)
        {
            var last = text[^1];
            if (Array.IndexOf(PathTrailingPunctuation, last) >= 0)
            {
                text = text[..^1];
                continue;
            }

            if (TryGetOpeningBracket(last, out var opening) && ShouldStripClosingBracket(text, last, opening))
            {
                text = text[..^1];
                continue;
            }

            break;
        }

        return text;
    }

    /// <summary>
    /// 判断尾部右括号是否应作为标点剥掉。非对称括号：右括号比左括号多时剥掉，
    /// 成对时保留（URL 自带括号不截断）。对称引号：成对且以引号开头时为包裹，
    /// 留给 <see cref="TryUnwrap"/> 处理；否则按尾部标点剥掉。
    /// </summary>
    private static bool ShouldStripClosingBracket(string text, char closing, char opening)
    {
        if (closing == opening)
        {
            var isWrapped = text.Length >= 2 && text[0] == opening && CountChar(text, closing) % 2 == 0;
            return !isWrapped;
        }

        return CountChar(text, closing) > CountChar(text, opening);
    }

    private static bool TryGetOpeningBracket(char closing, out char opening)
    {
        opening = closing switch
        {
            ')' => '(',
            ']' => '[',
            '}' => '{',
            '>' => '<',
            '）' => '（',
            '》' => '《',
            '】' => '【',
            '」' => '「',
            '』' => '『',
            '〉' => '〈',
            '”' => '“',
            '’' => '‘',
            '"' => '"',
            '\'' => '\'',
            _ => '\0',
        };

        return opening != '\0';
    }

    private static bool IsQuote(char opening)
        => opening is '"' or '\'' or '“' or '‘' or '「' or '『';

    private static int CountChar(string text, char value)
    {
        var count = 0;
        foreach (var current in text)
        {
            if (current == value)
            {
                count++;
            }
        }

        return count;
    }
}
