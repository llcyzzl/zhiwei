using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace Zhiwei.App.Panel;

/// <summary>
/// 极简 Markdown 渲染器：把流式累积的 Markdown 渲染进 RichTextBox 的 FlowDocument。
/// 支持子集：# / ## / ### 标题、无序 / 有序列表、**粗体**、*斜体* / _斜体_、&gt; 引用、
/// ``` 代码块、行内 `code`、[文字](url) 链接、段落与换行、分隔线。
/// 不支持嵌套列表、表格、图片、HTML——这些内容按普通文本显示。
/// 流式更新时整体重渲染（由调用方节流），超过 <see cref="MaxLength"/> 字符截断并提示。
/// </summary>
internal static class MarkdownRenderer
{
    /// <summary>单次渲染的最大字符数；超出部分截断并追加提示。</summary>
    public const int MaxLength = 20000;

    private const string TruncatedNotice = "内容过长，已截断";

    private static readonly FontFamily MonoFontFamily = new("Cascadia Mono, Consolas, Microsoft YaHei UI");
    private static readonly Brush AccentBrush = CreateFrozenBrush(0x00, 0x84, 0xFF);
    private static readonly Brush PrimaryTextBrush = CreateFrozenBrush(0x1F, 0x23, 0x28);
    private static readonly Brush SecondaryTextBrush = CreateFrozenBrush(0x6E, 0x77, 0x81);
    private static readonly Brush DividerBrush = CreateFrozenBrush(0xD8, 0xDE, 0xE4);
    private static readonly Brush CodeBackgroundBrush = CreateFrozenBrush(0xF4, 0xF6, 0xF8);

    /// <summary>
    /// 把 Markdown 渲染到目标 RichTextBox（只读、允许选择）。
    /// </summary>
    /// <param name="target">目标 RichTextBox。</param>
    /// <param name="markdown">累积的 Markdown 文本。</param>
    /// <param name="openUrl">链接点击回调；null 时链接不可点。</param>
    public static void SetMarkdown(RichTextBox target, string? markdown, Action<string>? openUrl)
    {
        ArgumentNullException.ThrowIfNull(target);

        var document = target.Document;
        document.Blocks.Clear();
        document.PagePadding = new Thickness(0);
        document.FontFamily = target.FontFamily;
        document.FontSize = target.FontSize;
        document.Foreground = PrimaryTextBrush;

        var text = (markdown ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var truncated = text.Length > MaxLength;
        if (truncated)
        {
            text = text[..MaxLength];
        }

        var lines = text.Split('\n');
        RenderBlocks(document, lines, openUrl);

        if (truncated)
        {
            var notice = new Paragraph(new Run(TruncatedNotice))
            {
                Foreground = SecondaryTextBrush,
                FontSize = 12,
                Margin = new Thickness(0, 8, 0, 0),
            };
            document.Blocks.Add(notice);
        }
    }

    /// <summary>清空文档（切换问题 / 重新生成时调用）。</summary>
    public static void Clear(RichTextBox target)
    {
        ArgumentNullException.ThrowIfNull(target);
        target.Document.Blocks.Clear();
    }

    private static void RenderBlocks(FlowDocument document, string[] lines, Action<string>? openUrl)
    {
        var index = 0;
        while (index < lines.Length)
        {
            var rawLine = lines[index];
            var line = rawLine.TrimEnd();

            if (line.Length == 0)
            {
                index++;
                continue;
            }

            if (IsFence(line))
            {
                index = AddCodeBlock(document, lines, index);
                continue;
            }

            if (TryGetHeading(line, out var headingLevel, out var headingText))
            {
                document.Blocks.Add(CreateHeading(headingLevel, headingText, openUrl));
                index++;
                continue;
            }

            if (IsHorizontalRule(line))
            {
                document.Blocks.Add(new Paragraph
                {
                    Margin = new Thickness(0, 6, 0, 10),
                    BorderBrush = DividerBrush,
                    BorderThickness = new Thickness(0, 0, 0, 1),
                });
                index++;
                continue;
            }

            if (IsQuote(line))
            {
                index = AddQuote(document, lines, index, openUrl);
                continue;
            }

            if (TryGetUnorderedListItem(line, out var unorderedText))
            {
                index = AddList(document, lines, index, ordered: false, unorderedText, openUrl);
                continue;
            }

            if (TryGetOrderedListItem(line, out var orderedNumber, out var orderedText))
            {
                index = AddList(document, lines, index, ordered: true, orderedText, openUrl, orderedNumber);
                continue;
            }

            index = AddParagraph(document, lines, index, openUrl);
        }
    }

    private static Paragraph CreateHeading(int level, string text, Action<string>? openUrl)
    {
        var paragraph = new Paragraph
        {
            FontSize = level switch
            {
                1 => 17,
                2 => 15,
                _ => 14,
            },
            FontWeight = FontWeights.SemiBold,
            Foreground = PrimaryTextBrush,
            Margin = new Thickness(0, level == 1 ? 8 : 6, 0, 4),
        };
        AddInlines(paragraph.Inlines, text, openUrl);
        return paragraph;
    }

    private static int AddCodeBlock(FlowDocument document, string[] lines, int startIndex)
    {
        var index = startIndex + 1;
        var code = new StringBuilder();
        while (index < lines.Length && !IsFence(lines[index].TrimEnd()))
        {
            if (code.Length > 0)
            {
                code.Append('\n');
            }

            code.Append(lines[index]);
            index++;
        }

        if (index < lines.Length)
        {
            index++; // 跳过结束围栏
        }

        var paragraph = new Paragraph
        {
            FontFamily = MonoFontFamily,
            FontSize = 12,
            Background = CodeBackgroundBrush,
            Padding = new Thickness(8, 6, 8, 6),
            Margin = new Thickness(0, 4, 0, 8),
        };
        var codeLines = code.ToString().Split('\n');
        for (var lineIndex = 0; lineIndex < codeLines.Length; lineIndex++)
        {
            if (lineIndex > 0)
            {
                paragraph.Inlines.Add(new LineBreak());
            }

            paragraph.Inlines.Add(new Run(codeLines[lineIndex]));
        }

        document.Blocks.Add(paragraph);
        return index;
    }

    private static int AddQuote(FlowDocument document, string[] lines, int startIndex, Action<string>? openUrl)
    {
        var paragraph = new Paragraph
        {
            Foreground = SecondaryTextBrush,
            BorderBrush = DividerBrush,
            BorderThickness = new Thickness(3, 0, 0, 0),
            Padding = new Thickness(8, 2, 0, 2),
            Margin = new Thickness(0, 2, 0, 6),
        };

        var index = startIndex;
        var first = true;
        while (index < lines.Length)
        {
            var line = lines[index].TrimEnd();
            if (!IsQuote(line))
            {
                break;
            }

            if (!first)
            {
                paragraph.Inlines.Add(new LineBreak());
            }

            first = false;
            var content = line.Length > 1 ? line[1..].TrimStart() : string.Empty;
            AddInlines(paragraph.Inlines, content, openUrl);
            index++;
        }

        document.Blocks.Add(paragraph);
        return index;
    }

    private static int AddList(
        FlowDocument document,
        string[] lines,
        int startIndex,
        bool ordered,
        string firstItemText,
        Action<string>? openUrl,
        int startNumber = 1)
    {
        var list = new List
        {
            MarkerStyle = ordered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
            Margin = new Thickness(18, 0, 0, 6),
            Padding = new Thickness(0),
        };

        if (ordered)
        {
            list.StartIndex = startNumber;
        }

        var itemText = firstItemText;
        var index = startIndex;
        while (true)
        {
            var itemParagraph = new Paragraph
            {
                Margin = new Thickness(0, 0, 0, 2),
            };
            AddInlines(itemParagraph.Inlines, itemText, openUrl);
            list.ListItems.Add(new ListItem(itemParagraph));

            index++;
            if (index >= lines.Length)
            {
                break;
            }

            var nextLine = lines[index].TrimEnd();
            string? nextText = null;
            if (!ordered && TryGetUnorderedListItem(nextLine, out var unorderedText))
            {
                nextText = unorderedText;
            }
            else if (ordered && TryGetOrderedListItem(nextLine, out _, out var orderedText))
            {
                nextText = orderedText;
            }

            if (nextText is null)
            {
                break;
            }

            itemText = nextText;
        }

        document.Blocks.Add(list);
        return index;
    }

    private static int AddParagraph(FlowDocument document, string[] lines, int startIndex, Action<string>? openUrl)
    {
        var paragraph = new Paragraph
        {
            Margin = new Thickness(0, 0, 0, 6),
        };

        var index = startIndex;
        var first = true;
        while (index < lines.Length)
        {
            var line = lines[index].TrimEnd();
            if (line.Length == 0 || IsBlockStart(line))
            {
                break;
            }

            if (!first)
            {
                paragraph.Inlines.Add(new LineBreak());
            }

            first = false;
            AddInlines(paragraph.Inlines, line, openUrl);
            index++;
        }

        document.Blocks.Add(paragraph);
        return index;
    }

    private static bool IsBlockStart(string line) =>
        IsFence(line) || TryGetHeading(line, out _, out _) || IsQuote(line) ||
        IsHorizontalRule(line) || IsUnorderedListItem(line) || IsOrderedListItem(line);

    private static bool IsFence(string line) => line.StartsWith("```", StringComparison.Ordinal);

    private static bool IsHorizontalRule(string line)
    {
        var trimmed = line.Trim();
        if (trimmed.Length < 3)
        {
            return false;
        }

        var marker = trimmed[0];
        if (marker is not ('-' or '*' or '_'))
        {
            return false;
        }

        foreach (var ch in trimmed)
        {
            if (ch != marker)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsQuote(string line)
    {
        var trimmed = line.TrimStart();
        return trimmed.StartsWith('>');
    }

    private static bool TryGetHeading(string line, out int level, out string text)
    {
        level = 0;
        text = string.Empty;
        var trimmed = line.TrimStart();
        while (level < trimmed.Length && trimmed[level] == '#' && level < 4)
        {
            level++;
        }

        if (level is 0 or > 3 || level >= trimmed.Length || trimmed[level] != ' ')
        {
            level = 0;
            return false;
        }

        text = trimmed[(level + 1)..].Trim();
        return text.Length > 0;
    }

    private static bool IsUnorderedListItem(string line) => TryGetUnorderedListItem(line, out _);

    private static bool TryGetUnorderedListItem(string line, out string text)
    {
        text = string.Empty;
        var trimmed = line.TrimStart();
        if (trimmed.Length < 2 || (trimmed[0] != '-' && trimmed[0] != '*' && trimmed[0] != '+'))
        {
            return false;
        }

        if (trimmed[1] != ' ')
        {
            return false;
        }

        text = trimmed[2..].Trim();
        return true;
    }

    private static bool IsOrderedListItem(string line) => TryGetOrderedListItem(line, out _, out _);

    private static bool TryGetOrderedListItem(string line, out int number, out string text)
    {
        number = 1;
        text = string.Empty;
        var trimmed = line.TrimStart();
        var digitCount = 0;
        while (digitCount < trimmed.Length && char.IsAsciiDigit(trimmed[digitCount]))
        {
            digitCount++;
        }

        if (digitCount == 0 || digitCount > 4 || digitCount >= trimmed.Length)
        {
            return false;
        }

        var marker = trimmed[digitCount];
        if (marker is not ('.' or ')'))
        {
            return false;
        }

        if (digitCount + 1 >= trimmed.Length || trimmed[digitCount + 1] != ' ')
        {
            return false;
        }

        number = int.Parse(trimmed[..digitCount], System.Globalization.CultureInfo.InvariantCulture);
        text = trimmed[(digitCount + 2)..].Trim();
        return true;
    }

    /// <summary>行内解析：粗体、斜体、行内代码、链接（不嵌套）。</summary>
    private static void AddInlines(InlineCollection inlines, string text, Action<string>? openUrl)
    {
        if (text.Length == 0)
        {
            return;
        }

        var buffer = new StringBuilder();
        var index = 0;

        void FlushBuffer()
        {
            if (buffer.Length == 0)
            {
                return;
            }

            inlines.Add(new Run(buffer.ToString()));
            buffer.Clear();
        }

        while (index < text.Length)
        {
            var ch = text[index];

            if (ch == '\\' && index + 1 < text.Length && IsEscapable(text[index + 1]))
            {
                buffer.Append(text[index + 1]);
                index += 2;
                continue;
            }

            if (ch == '`')
            {
                var end = text.IndexOf('`', index + 1);
                if (end > index)
                {
                    FlushBuffer();
                    inlines.Add(new Run(text[(index + 1)..end])
                    {
                        FontFamily = MonoFontFamily,
                        Background = CodeBackgroundBrush,
                    });
                    index = end + 1;
                    continue;
                }
            }

            if (ch == '[' && TryParseLink(text, index, out var label, out var url, out var nextIndex))
            {
                FlushBuffer();
                var hyperlink = new Hyperlink(new Run(label))
                {
                    Foreground = AccentBrush,
                    TextDecorations = TextDecorations.Underline,
                    Cursor = Cursors.Hand,
                };
                if (openUrl is not null && PanelText.IsSafeWebUrl(url))
                {
                    var target = url;
                    hyperlink.Click += (_, _) => PanelText.TryOpenUrl(openUrl, target);
                }
                else
                {
                    hyperlink.Foreground = PrimaryTextBrush;
                    hyperlink.TextDecorations = null;
                }

                inlines.Add(hyperlink);
                index = nextIndex;
                continue;
            }

            if (ch == '*' && index + 1 < text.Length && text[index + 1] == '*')
            {
                var end = text.IndexOf("**", index + 2, StringComparison.Ordinal);
                if (end > index + 2)
                {
                    FlushBuffer();
                    inlines.Add(new Bold(new Run(text[(index + 2)..end])));
                    index = end + 2;
                    continue;
                }
            }

            if (ch is '*' or '_')
            {
                var end = text.IndexOf(ch, index + 1);
                if (end > index + 1 && (end + 1 >= text.Length || text[end + 1] != ch))
                {
                    FlushBuffer();
                    inlines.Add(new Italic(new Run(text[(index + 1)..end])));
                    index = end + 1;
                    continue;
                }
            }

            buffer.Append(ch);
            index++;
        }

        FlushBuffer();
    }

    private static bool TryParseLink(string text, int startIndex, out string label, out string url, out int nextIndex)
    {
        label = string.Empty;
        url = string.Empty;
        nextIndex = startIndex;

        var labelEnd = text.IndexOf(']', startIndex + 1);
        if (labelEnd <= startIndex + 1 || labelEnd + 1 >= text.Length || text[labelEnd + 1] != '(')
        {
            return false;
        }

        var urlEnd = text.IndexOf(')', labelEnd + 2);
        if (urlEnd <= labelEnd + 2)
        {
            return false;
        }

        label = text[(startIndex + 1)..labelEnd].Trim();
        url = text[(labelEnd + 2)..urlEnd].Trim();
        if (label.Length == 0 || url.Length == 0)
        {
            return false;
        }

        nextIndex = urlEnd + 1;
        return true;
    }

    private static bool IsEscapable(char ch) => ch is '*' or '_' or '`' or '[' or ']' or '(' or ')' or '\\' or '#' or '>';

    private static Brush CreateFrozenBrush(byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }
}
