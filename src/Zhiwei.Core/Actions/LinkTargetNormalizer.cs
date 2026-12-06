using System.Diagnostics.CodeAnalysis;

namespace Zhiwei.Core.Actions;

/// <summary>
/// 把选中的链接文本规范化为可交给默认浏览器打开的绝对 URI（docs/01 §8.4）：
/// 1) 只允许 http/https；file://、javascript:、mailto: 等一律拒绝；
/// 2) 裸域名补全为 https://（含 host:port 形式）；
/// 3) 本地路径（C:\...、\\server\share）不会被误当成链接；
/// 4) 拒绝带用户信息的 URL（防钓鱼/凭据泄露）与空白/控制字符。
/// 执行层（App）会再次调用本方法做二次校验，绝不把原始文本直接交给 ShellExecute。
/// </summary>
public static class LinkTargetNormalizer
{
    private const string HttpsPrefix = "https://";

    /// <summary>
    /// 尝试把链接文本规范化为绝对 http(s) URI。
    /// </summary>
    /// <param name="payload">识别器给出的原始链接文本。</param>
    /// <param name="uri">成功时为绝对 http(s) URI，失败为 null。</param>
    /// <returns>可以安全交给默认浏览器时返回 true。</returns>
    public static bool TryNormalize(string? payload, [NotNullWhen(true)] out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(payload))
        {
            return false;
        }

        var text = TrimDecorations(payload);
        if (text.Length == 0
            || ContainsUnsafeCharacter(text)
            || LooksLikeLocalPath(text))
        {
            return false;
        }

        if (!TryBuildAbsolute(text, out var candidate))
        {
            return false;
        }

        if (!string.Equals(candidate.Scheme, Uri.UriSchemeHttp, StringComparison.Ordinal)
            && !string.Equals(candidate.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal))
        {
            return false;
        }

        if (!candidate.IsAbsoluteUri
            || string.IsNullOrEmpty(candidate.Host)
            || candidate.HostNameType == UriHostNameType.Unknown)
        {
            return false;
        }

        // 不把带用户名/密码的 URL 交给浏览器（可能泄露凭据或用于欺骗）。
        if (!string.IsNullOrEmpty(candidate.UserInfo))
        {
            return false;
        }

        uri = candidate;
        return true;
    }

    private static string TrimDecorations(string payload)
    {
        var text = payload.Trim();

        // 识别器一般不会带成对引号/尖括号，这里做防御性剥离。
        while (text.Length >= 2)
        {
            var first = text[0];
            var last = text[^1];
            var paired = (first == '"' && last == '"')
                || (first == '\'' && last == '\'')
                || (first == '<' && last == '>');
            if (!paired)
            {
                break;
            }

            text = text[1..^1].Trim();
        }

        return text;
    }

    private static bool ContainsUnsafeCharacter(string text)
    {
        foreach (var character in text)
        {
            if (character < ' ' || character == '\u007f')
            {
                return true;
            }
        }

        return false;
    }

    private static bool LooksLikeLocalPath(string text)
    {
        // 盘符路径 "C:\..." / "C:/..." 或 UNC 路径 "\\server\share"。
        return (text.Length >= 3
                && char.IsAsciiLetter(text[0])
                && text[1] == ':'
                && (text[2] == '\\' || text[2] == '/'))
            || text.StartsWith("\\\\", StringComparison.Ordinal);
    }

    private static bool TryBuildAbsolute(string text, [NotNullWhen(true)] out Uri? uri)
    {
        uri = null;
        var candidateText = TryGetScheme(text, out _) ? text : HttpsPrefix + text;

        if (!Uri.TryCreate(candidateText, UriKind.Absolute, out var candidate))
        {
            return false;
        }

        uri = candidate;
        return true;
    }

    /// <summary>
    /// 判断文本是否以显式协议头开头。用于区分「javascript:」这类非法协议与「example.com:8080」这类 host:port，
    /// 同时排除 Windows 盘符路径（"C:\..."）。
    /// </summary>
    private static bool TryGetScheme(string text, out string scheme)
    {
        scheme = string.Empty;
        var colon = text.IndexOf(':');
        if (colon <= 0 || colon == text.Length - 1)
        {
            return false;
        }

        // 盘符路径 "C:\..." 不算协议（以防调用方绕过 LooksLikeLocalPath）。
        if (colon == 1
            && char.IsAsciiLetter(text[0])
            && (text[2] == '\\' || text[2] == '/'))
        {
            return false;
        }

        if (!char.IsAsciiLetter(text[0]))
        {
            return false;
        }

        for (var index = 0; index < colon; index++)
        {
            var character = text[index];
            if (!char.IsAsciiLetterOrDigit(character) && character != '+' && character != '.' && character != '-')
            {
                return false;
            }
        }

        // host:port（如 example.com:8080 或 localhost:3000）冒号后是纯数字路径段，不当作协议。
        var afterColon = text[(colon + 1)..];
        var nextSlash = afterColon.IndexOf('/');
        var portPart = nextSlash >= 0 ? afterColon[..nextSlash] : afterColon;
        if (portPart.Length > 0 && IsAllDigits(portPart))
        {
            return false;
        }

        scheme = text[..colon];
        return true;
    }

    private static bool IsAllDigits(string text)
    {
        foreach (var character in text)
        {
            if (!char.IsAsciiDigit(character))
            {
                return false;
            }
        }

        return true;
    }
}
