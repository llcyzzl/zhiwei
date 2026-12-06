using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Controls;

namespace Zhiwei.App.Panel;

/// <summary>
/// 面板内共用的小工具：词典候选判定、语言方向、文本截断、耗时格式化、复制反馈。
/// 纯展示层逻辑，不触碰网络 / 剪贴板 / 文件。
/// </summary>
internal static class PanelText
{
    /// <summary>词典候选：无空白的 1–40 位字母串（允许连字符与撇号）。</summary>
    private static readonly Regex WordPattern = new(
        @"^[A-Za-z][A-Za-z'’\-]*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>中文（CJK 统一表意文字）判定用字符范围。</summary>
    private static readonly (char Start, char End)[] CjkRanges =
    [
        ('\u3400', '\u4DBF'),
        ('\u4E00', '\u9FFF'),
        ('\uF900', '\uFAFF'),
    ];

    /// <summary>是否为可查词典的单词（不含空白、长度 1–40、字母/连字符/撇号）。</summary>
    public static bool IsDictionaryCandidate(string text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > 40)
        {
            return false;
        }

        foreach (var ch in text)
        {
            if (char.IsWhiteSpace(ch))
            {
                return false;
            }
        }

        return WordPattern.IsMatch(text);
    }

    /// <summary>判断翻译目标语言：含中文则译为英文，否则译为简体中文（契约值见 Services.cs）。</summary>
    public static string DetectTargetLanguage(string text)
    {
        foreach (var ch in text)
        {
            foreach (var (start, end) in CjkRanges)
            {
                if (ch >= start && ch <= end)
                {
                    return "en";
                }
            }
        }

        return "zh-Hans";
    }

    /// <summary>截断到指定长度并加省略号（null / 空串返回空串）。</summary>
    public static string Truncate(string? text, int maxLength)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var trimmed = text.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength] + "…";
    }

    /// <summary>毫秒格式化为 <c>8ms</c> / <c>1.1s</c>。</summary>
    public static string FormatElapsed(long milliseconds) =>
        milliseconds < 1000
            ? string.Create(CultureInfo.InvariantCulture, $"{milliseconds}ms")
            : string.Create(CultureInfo.InvariantCulture, $"{milliseconds / 1000.0:0.0}s");

    /// <summary>把 ECDICT 的释义串拆成多行义项（兼容中英文分号与竖线）。</summary>
    public static IReadOnlyList<string> SplitDefinitions(string? translation)
    {
        if (string.IsNullOrWhiteSpace(translation))
        {
            return [];
        }

        var parts = translation.Split([';', '；', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length == 0 ? [translation.Trim()] : parts;
    }

    /// <summary>把词性串拆成彩色小标签（"n. vt." / "n./v." 等写法）。</summary>
    public static IReadOnlyList<string> SplitPartOfSpeech(string? partOfSpeech)
    {
        if (string.IsNullOrWhiteSpace(partOfSpeech))
        {
            return [];
        }

        var parts = partOfSpeech.Split([' ', '/', ',', ';', '，', '；', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var tags = new List<string>(parts.Length);
        foreach (var part in parts)
        {
            if (part.Length <= 12)
            {
                tags.Add(part);
            }
        }

        return tags;
    }

    /// <summary>只允许 http/https 链接交给 App 打开，避免模型输出诱导打开本地协议。</summary>
    public static bool IsSafeWebUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    /// <summary>打开链接：校验协议并吞掉委托异常（打开失败不应该让面板崩溃）。</summary>
    public static void TryOpenUrl(Action<string>? openUrl, string? url)
    {
        if (openUrl is null || !IsSafeWebUrl(url))
        {
            return;
        }

        try
        {
            openUrl(url!);
        }
        catch (Exception exception)
        {
            Trace.TraceError($"[panel] 打开链接失败: {exception.Message}");
        }
    }

    /// <summary>复制文本并在按钮上给出「已复制 / 复制失败」反馈（1.2s 后恢复）。</summary>
    public static async Task CopyWithFeedbackAsync(Button? button, Func<string, Task>? copy, string? text, string normalLabel = "复制")
    {
        if (button is null || copy is null || string.IsNullOrEmpty(text))
        {
            return;
        }

        var original = button.Content;
        try
        {
            await copy(text);
            button.Content = "已复制";
        }
        catch (Exception exception)
        {
            Trace.TraceError($"[panel] 复制失败: {exception.Message}");
            button.Content = "复制失败";
        }

        await Task.Delay(TimeSpan.FromMilliseconds(1200));
        button.Content = original;
    }

    /// <summary>复制正文（无按钮反馈版本，供右键菜单 / 快捷键使用）。</summary>
    public static async Task CopySilentlyAsync(Func<string, Task>? copy, string? text)
    {
        if (copy is null || string.IsNullOrEmpty(text))
        {
            return;
        }

        try
        {
            await copy(text);
        }
        catch (Exception exception)
        {
            Trace.TraceError($"[panel] 复制失败: {exception.Message}");
        }
    }
}
