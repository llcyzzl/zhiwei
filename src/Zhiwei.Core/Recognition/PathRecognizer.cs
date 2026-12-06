using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace Zhiwei.Core.Recognition;

/// <summary>
/// Windows 路径识别器：把整段选区识别为一个本地路径。
/// <para>支持：</para>
/// <list type="number">
/// <item>盘符绝对路径，正反斜杠均可（<c>D:\a\b</c>、<c>C:/Users/x</c>），不要求路径存在；</item>
/// <item>UNC 路径 <c>\\server\share\...</c>；</item>
/// <item>带空格路径（可不加引号，也可用引号包裹）；</item>
/// <item><c>%USERPROFILE%</c> 等环境变量前缀：识别并标注变量名，不展开。</item>
/// </list>
/// 扩展名 .exe/.bat/.cmd/.ps1/.msi 标记 <see cref="PathMatch.IsExecutable"/>，
/// 表示动作层只定位、不运行。长度上限由 <see cref="TextRecognizer"/> 统一控制。
/// 纯函数，不抛异常；null/空白/多行文本返回 false。
/// </summary>
public static class PathRecognizer
{
    /// <summary>Windows 路径各段中不允许出现的字符（分隔符与盘符冒号单独处理）。</summary>
    private static readonly char[] InvalidPathChars = ['<', '>', ':', '"', '|', '?', '*'];

    /// <summary>可执行/脚本扩展名：只定位不运行。</summary>
    private static readonly FrozenSet<string> ExecutableExtensions =
        new[] { ".exe", ".bat", ".cmd", ".ps1", ".msi" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>尝试把 <paramref name="text"/> 识别为 Windows 本地路径。</summary>
    /// <param name="text">归一化前或后的选区文本，可为 null。</param>
    /// <param name="match">识别成功时为路径匹配，否则为 null。</param>
    /// <returns>是否识别为路径。</returns>
    public static bool TryRecognize(string? text, [NotNullWhen(true)] out PathMatch? match)
    {
        match = null;
        var normalized = TextNormalizer.Normalize(text);
        if (normalized.IsEmpty || normalized.IsMultiLine)
        {
            return false;
        }

        var candidate = TextEdgeCleaner.CleanPathCandidate(normalized.Text, out var wasQuoted);
        if (candidate.Length == 0)
        {
            return false;
        }

        var isUnc = false;
        string? environmentVariable = null;
        string payload;
        if (TryParseDriveAbsolutePath(candidate, out payload))
        {
            // 盘符绝对路径。
        }
        else if (TryParseUncPath(candidate, out payload))
        {
            isUnc = true;
        }
        else if (TryParseEnvironmentVariablePath(candidate, out payload, out environmentVariable))
        {
            // 环境变量前缀路径。
        }
        else
        {
            return false;
        }

        var displayName = GetDisplayName(payload, environmentVariable);
        var isExecutable = HasExecutableExtension(payload);
        match = new PathMatch(
            candidate,
            payload,
            displayName,
            isUnc,
            wasQuoted,
            environmentVariable,
            isExecutable);
        return true;
    }

    private static bool TryParseDriveAbsolutePath(string candidate, out string payload)
    {
        payload = string.Empty;
        if (candidate.Length < 3
            || !char.IsAsciiLetter(candidate[0])
            || candidate[1] != ':'
            || candidate[2] is not ('\\' or '/'))
        {
            return false;
        }

        if (!TryNormalizePathBody(candidate[3..], out var body))
        {
            return false;
        }

        // 盘符后的多余分隔符（如 D:\\a）由正文规范化开头产生，这里去掉，避免出现双反斜杠。
        body = body.TrimStart('\\');
        payload = char.ToUpperInvariant(candidate[0]) + ":\\" + body;
        return true;
    }

    private static bool TryParseUncPath(string candidate, out string payload)
    {
        payload = string.Empty;
        if (candidate.Length < 3 || candidate[0] != '\\' || candidate[1] != '\\')
        {
            return false;
        }

        if (!TryNormalizePathBody(candidate[2..], out var body))
        {
            return false;
        }

        body = body.TrimStart('\\');
        var parts = body.Split('\\');
        if (parts.Length < 2 || parts[0].Length == 0 || parts[1].Length == 0)
        {
            return false;
        }

        payload = "\\\\" + body;
        return true;
    }

    private static bool TryParseEnvironmentVariablePath(
        string candidate,
        out string payload,
        out string? environmentVariable)
    {
        payload = string.Empty;
        environmentVariable = null;
        if (candidate.Length < 3 || candidate[0] != '%')
        {
            return false;
        }

        var closing = candidate.IndexOf('%', 1);
        if (closing <= 1)
        {
            return false;
        }

        var name = candidate[1..closing];
        if (!IsValidEnvironmentVariableName(name))
        {
            return false;
        }

        var rest = candidate[(closing + 1)..];
        if (rest.Length == 0)
        {
            // 仅环境变量本身（如 %APPDATA%）。
            payload = candidate;
            environmentVariable = name;
            return true;
        }

        if (rest[0] is not ('\\' or '/'))
        {
            return false;
        }

        if (!TryNormalizePathBody(rest[1..], out var tail))
        {
            return false;
        }

        tail = tail.TrimStart('\\');
        payload = candidate[..(closing + 1)] + "\\" + tail;
        environmentVariable = name;
        return true;
    }

    /// <summary>
    /// 规范化路径正文：统一反斜杠、折叠重复分隔符、校验非法字符。
    /// 结果可能以分隔符开头（调用方负责去除多余的前导分隔符）。
    /// </summary>
    private static bool TryNormalizePathBody(string body, out string normalized)
    {
        normalized = string.Empty;
        var builder = new StringBuilder(body.Length);
        var previousWasSeparator = false;
        foreach (var value in body)
        {
            if (value is '\\' or '/')
            {
                if (!previousWasSeparator)
                {
                    builder.Append('\\');
                }

                previousWasSeparator = true;
                continue;
            }

            if (!IsValidPathChar(value))
            {
                return false;
            }

            builder.Append(value);
            previousWasSeparator = false;
        }

        normalized = builder.ToString();
        return true;
    }

    private static bool IsValidPathChar(char value)
        => !char.IsControl(value)
           && CharUnicodeInfo.GetUnicodeCategory(value) != UnicodeCategory.Format
           && Array.IndexOf(InvalidPathChars, value) < 0;

    private static bool IsValidEnvironmentVariableName(string name)
    {
        if (name.Length == 0 || char.IsAsciiDigit(name[0]))
        {
            return false;
        }

        foreach (var value in name)
        {
            if (!char.IsAsciiLetterOrDigit(value) && value != '_')
            {
                return false;
            }
        }

        return true;
    }

    private static bool HasExecutableExtension(string payload)
    {
        var trimmed = payload.TrimEnd('\\', '/');
        if (trimmed.Length == 0)
        {
            return false;
        }

        var lastDot = trimmed.LastIndexOf('.');
        return lastDot >= 0
               && lastDot < trimmed.Length - 1
               && ExecutableExtensions.Contains(trimmed[lastDot..]);
    }

    private static string GetDisplayName(string payload, string? environmentVariable)
    {
        var trimmed = payload.TrimEnd('\\');
        if (trimmed.Length == 0)
        {
            return payload;
        }

        if (trimmed.EndsWith(':'))
        {
            return trimmed + "\\";
        }

        var lastSeparator = trimmed.LastIndexOf('\\');
        if (lastSeparator < 0)
        {
            // 只有环境变量本身，例如 %APPDATA%。
            return environmentVariable is not null ? trimmed : payload;
        }

        var name = trimmed[(lastSeparator + 1)..];
        return name.Length > 0 ? name : trimmed;
    }
}
