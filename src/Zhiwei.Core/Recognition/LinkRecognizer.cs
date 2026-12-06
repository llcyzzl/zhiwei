using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Zhiwei.Core.Recognition;

/// <summary>
/// 链接识别器：把整段选区识别为一个链接。
/// <para>规则：</para>
/// <list type="number">
/// <item>支持 http://、https://、www. 开头；裸域名（example.com/path）保守识别：
/// 整段无空白字符，且顶级域名必须在 <see cref="InternetTlds"/> 白名单内。</item>
/// <item>先去掉包裹引号/括号，再反复去掉尾部中英文标点；URL 自带的成对括号不截断
/// （如 <c>.../Serendipity_(disambiguation)</c>）。</item>
/// <item>用 <see cref="Uri.TryCreate(string?, UriKind, out Uri?)"/> 校验；www./裸域名补 https://。
/// 中文等 Unicode 域名与路径受支持。</item>
/// <item>结果包含原始片段、<see cref="LinkMatch.Uri"/> 与展示域名（<see cref="Uri.Host"/>）。</item>
/// </list>
/// 长度上限（400 字符）属于编排策略，由 <see cref="TextRecognizer"/> 统一控制。
/// 纯函数，不抛异常；null/空白/多行文本返回 false。
/// </summary>
public static class LinkRecognizer
{
    /// <summary>尝试把 <paramref name="text"/> 识别为链接。</summary>
    /// <param name="text">归一化前或后的选区文本，可为 null。</param>
    /// <param name="match">识别成功时为链接匹配，否则为 null。</param>
    /// <returns>是否识别为链接。</returns>
    public static bool TryRecognize(string? text, [NotNullWhen(true)] out LinkMatch? match)
    {
        match = null;
        var normalized = TextNormalizer.Normalize(text);
        if (normalized.IsEmpty || normalized.IsMultiLine)
        {
            return false;
        }

        var candidate = TextEdgeCleaner.CleanLinkCandidate(normalized.Text);
        if (candidate.Length == 0 || ContainsForbiddenLinkChar(candidate))
        {
            return false;
        }

        LinkForm form;
        string uriText;
        if (HasScheme(candidate, Uri.UriSchemeHttp) || HasScheme(candidate, Uri.UriSchemeHttps))
        {
            form = LinkForm.Absolute;
            uriText = candidate;
        }
        else if (candidate.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
        {
            if (candidate.Length == 4)
            {
                return false;
            }

            form = LinkForm.Www;
            uriText = "https://" + candidate;
        }
        else
        {
            if (!IsConservativelyBareDomain(candidate))
            {
                return false;
            }

            form = LinkForm.BareDomain;
            uriText = "https://" + candidate;
        }

        if (!Uri.TryCreate(uriText, UriKind.Absolute, out var uri) || uri is null)
        {
            return false;
        }

        if (!IsHttpOrHttps(uri.Scheme) || string.IsNullOrEmpty(uri.Host))
        {
            return false;
        }

        match = new LinkMatch(candidate, candidate, uri, uri.Host, form);
        return true;
    }

    private static bool HasScheme(string text, string scheme)
        => text.StartsWith(scheme + "://", StringComparison.OrdinalIgnoreCase);

    private static bool IsHttpOrHttps(string scheme)
        => string.Equals(scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
           || string.Equals(scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 链接候选内不允许空白/控制/零宽字符：避免把一句话、或首尾被空格断开的文本
    /// 当成 URL（Uri 本身会接受并编码空格，这里保守拒绝）。
    /// </summary>
    private static bool ContainsForbiddenLinkChar(string candidate)
    {
        foreach (var value in candidate)
        {
            if (char.IsWhiteSpace(value) || char.IsControl(value) || IsFormatChar(value))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 保守裸域名校验：无 userinfo/反斜杠，至少两段标签，标签合法，
    /// 端口为 1–65535 的数字，且顶级域名在白名单内。
    /// </summary>
    private static bool IsConservativelyBareDomain(string candidate)
    {
        if (candidate.Contains('@') || candidate.Contains('\\') || candidate.Contains('"'))
        {
            return false;
        }

        var authorityEnd = candidate.IndexOfAny(['/', '?', '#']);
        var authority = authorityEnd < 0 ? candidate : candidate[..authorityEnd];
        if (authority.Length == 0)
        {
            return false;
        }

        var host = authority;
        var colon = authority.LastIndexOf(':');
        if (colon >= 0)
        {
            host = authority[..colon];
            var portText = authority[(colon + 1)..];
            if (portText.Length == 0 || !portText.All(char.IsAsciiDigit))
            {
                return false;
            }

            if (!int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out var port)
                || port is < 1 or > 65535)
            {
                return false;
            }
        }

        return IsValidHost(host) && IsStandardTopLevelDomain(host);
    }

    private static bool IsValidHost(string host)
    {
        var labels = host.Split('.');
        if (labels.Length < 2)
        {
            return false;
        }

        foreach (var label in labels)
        {
            if (!IsValidDnsLabel(label))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsValidDnsLabel(string label)
    {
        if (label.Length is 0 or > 63 || label[0] == '-' || label[^1] == '-')
        {
            return false;
        }

        foreach (var value in label)
        {
            if (!char.IsLetterOrDigit(value) && value != '-')
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsStandardTopLevelDomain(string host)
    {
        var lastDot = host.LastIndexOf('.');
        return lastDot >= 0
               && lastDot < host.Length - 1
               && InternetTlds.IsStandard(host[(lastDot + 1)..]);
    }

    private static bool IsFormatChar(char value)
        => CharUnicodeInfo.GetUnicodeCategory(value) == UnicodeCategory.Format;
}
