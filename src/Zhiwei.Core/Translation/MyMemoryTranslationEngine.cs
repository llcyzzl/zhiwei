using System.Globalization;
using System.Net;
using System.Text.Json;
using Zhiwei.Core.Contracts;

namespace Zhiwei.Core.Translation;

/// <summary>翻译失败（携带稳定错误码，UI 按错误码给文案）。</summary>
public sealed class TranslationException : Exception
{
    public TranslationException(string errorCode, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        ErrorCode = errorCode;
    }

    /// <summary>稳定错误码，见 <see cref="ErrorCodes"/>。</summary>
    public string ErrorCode { get; }
}

/// <summary>
/// L1 在线短句翻译：MyMemory 官方 API（免 key）。
/// 端点 <c>https://api.mymemory.translated.net/get?q=...&amp;langpair=源|目标</c>；
/// 匿名额度约 5000 字符/日、单请求 ≤500 字节（docs/01 §6，D-027）。
/// 不支持自动检测源语言（实测 <c>langpair=auto|xx</c> 返回错误），因此由本地脚本检测：
/// 中文/日文/韩文/西里尔字母按字符占比判断，其余默认英文；当检测到的源语言与目标相同
/// 时自动反向翻译（中→英 / 英→中），保证「中英互译同一入口」。
/// </summary>
public sealed class MyMemoryTranslationEngine : ITranslationEngine
{
    /// <summary>UI 上展示的引擎名（必须标注是否在线，docs/01 §8.4）。</summary>
    public const string EngineName = "MyMemory（在线）";

    /// <summary>MyMemory 单请求上限（字节，UTF-8）。</summary>
    public const int MaxRequestBytes = 500;

    /// <summary>单次在线翻译超时（docs/02 §4：8s 超时回落）。</summary>
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(8);

    private const string Endpoint = "https://api.mymemory.translated.net/get";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;

    /// <summary>创建引擎。</summary>
    /// <param name="httpClient">由组合根统一创建（超时、User-Agent、代理统一管理）。</param>
    public MyMemoryTranslationEngine(HttpClient httpClient)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        _http = httpClient;
    }

    /// <inheritdoc />
    public async Task<TranslationResult> TranslateAsync(
        string text,
        string targetLanguage,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new TranslationException(ErrorCodes.SelectionEmpty, "没有可翻译的文本。");
        }

        var source = NormalizeLanguage(DetectLanguage(text));
        var target = NormalizeLanguage(targetLanguage);
        if (source == target)
        {
            // 已经同语言（例如中文输入 + 目标中文）→ 反向翻译，默认中英互译。
            target = source.StartsWith("zh", StringComparison.Ordinal) ? "en" : "zh-CN";
        }

        var byteCount = System.Text.Encoding.UTF8.GetByteCount(text);
        if (byteCount > MaxRequestBytes)
        {
            throw new TranslationException(
                ErrorCodes.InvalidArgument,
                $"在线翻译单次最多 {MaxRequestBytes} 字节（当前 {byteCount} 字节），请缩短文本或改用离线词典。");
        }

        var url = $"{Endpoint}?q={Uri.EscapeDataString(text)}&langpair={Uri.EscapeDataString(source + "|" + target)}";

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(RequestTimeout);

        HttpResponseMessage response;
        try
        {
            response = await _http.GetAsync(url, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TranslationException(ErrorCodes.Timeout, "在线翻译超时，请重试。");
        }
        catch (HttpRequestException ex)
        {
            throw new TranslationException(ErrorCodes.NetworkError, "在线翻译网络不可用，请检查网络。", ex);
        }

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw MapHttpError((int)response.StatusCode, body);
            }

            return ParseResponse(body);
        }
    }

    // ===================== 响应解析 =====================

    private static TranslationResult ParseResponse(string body)
    {
        MyMemoryResponse? payload;
        try
        {
            payload = JsonSerializer.Deserialize<MyMemoryResponse>(body, JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new TranslationException(ErrorCodes.ServerError, "在线翻译返回内容无法解析。", ex);
        }

        if (payload?.ResponseStatus is { } status && status != 200)
        {
            throw status switch
            {
                401 or 403 => new TranslationException(ErrorCodes.QuotaExceeded, "MyMemory 今日免费额度可能已用完。"),
                429 => new TranslationException(ErrorCodes.RateLimited, "在线翻译请求过于频繁，请稍后再试。"),
                _ => new TranslationException(ErrorCodes.ServerError, "在线翻译服务暂时不可用。"),
            };
        }

        var translated = WebUtility.HtmlDecode(payload?.ResponseData?.TranslatedText ?? string.Empty).Trim();
        if (translated.Length == 0)
        {
            throw new TranslationException(ErrorCodes.ServerError, "在线翻译没有返回译文。");
        }

        if (LooksLikeQuotaWarning(translated))
        {
            throw new TranslationException(ErrorCodes.QuotaExceeded, "MyMemory 今日免费额度已用完，明天再试。");
        }

        return new TranslationResult(translated, EngineName, IsOffline: false);
    }

    private static TranslationException MapHttpError(int statusCode, string body) => statusCode switch
    {
        401 or 403 => new TranslationException(ErrorCodes.QuotaExceeded, "MyMemory 拒绝访问，免费额度可能已用完。"),
        429 => new TranslationException(ErrorCodes.RateLimited, "在线翻译请求过于频繁，请稍后再试。"),
        >= 500 => new TranslationException(ErrorCodes.ServerError, "在线翻译服务暂时不可用。"),
        _ => new TranslationException(ErrorCodes.NetworkError, $"在线翻译请求失败（HTTP {statusCode}）。"),
    };

    /// <summary>MyMemory 超额时把警告文本放在 translatedText 里（实测行为）。</summary>
    private static bool LooksLikeQuotaWarning(string translatedText) =>
        translatedText.Contains("MYMEMORY WARNING", StringComparison.OrdinalIgnoreCase) ||
        translatedText.Contains("USED ALL AVAILABLE FREE TRANSLATIONS", StringComparison.OrdinalIgnoreCase) ||
        translatedText.Contains("QUERY LENGTH LIMIT", StringComparison.OrdinalIgnoreCase);

    // ===================== 语言判断 =====================

    /// <summary>把目标语言统一成 MyMemory 可接受的码（zh-Hans/zh → zh-CN）。</summary>
    internal static string NormalizeLanguage(string? language)
    {
        if (string.IsNullOrWhiteSpace(language))
        {
            return "zh-CN";
        }

        var normalized = language.Replace('_', '-').Trim();
        if (normalized.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
        {
            return "zh-CN";
        }

        if (normalized.StartsWith("en", StringComparison.OrdinalIgnoreCase))
        {
            return "en";
        }

        return normalized;
    }

    /// <summary>
    /// 轻量源语言检测：中日韩字符按占比判断，西里尔字母判俄语，其余一律英文。
    /// 不做复杂 NLP（docs/02 §6：词典/翻译只做轻量脚本判断）。
    /// </summary>
    internal static string DetectLanguage(string text)
    {
        int cjk = 0, kana = 0, hangul = 0, cyrillic = 0, latin = 0;
        foreach (var ch in text)
        {
            if (ch is >= '\u3040' and <= '\u30FF')
            {
                kana++;
            }
            else if (ch is >= '\uAC00' and <= '\uD7AF')
            {
                hangul++;
            }
            else if (ch is >= '\u4E00' and <= '\u9FFF' or >= '\u3400' and <= '\u4DBF')
            {
                cjk++;
            }
            else if (ch is >= '\u0400' and <= '\u04FF')
            {
                cyrillic++;
            }
            else if (char.IsLetter(ch))
            {
                latin++;
            }
        }

        var letters = cjk + kana + hangul + cyrillic + latin;
        if (letters == 0)
        {
            return "en";
        }

        if (hangul > 0 && hangul * 4 >= letters)
        {
            return "ko";
        }

        if (kana > 0 && kana * 4 >= letters)
        {
            return "ja";
        }

        if (cjk > 0 && cjk * 4 >= letters)
        {
            return "zh-CN";
        }

        if (cyrillic > 0 && cyrillic * 4 >= letters)
        {
            return "ru";
        }

        return "en";
    }

    // ===================== DTO =====================

    private sealed class MyMemoryResponse
    {
        public MyMemoryData? ResponseData { get; set; }

        public int? ResponseStatus { get; set; }

        public string? ResponseDetails { get; set; }
    }

    private sealed class MyMemoryData
    {
        public string? TranslatedText { get; set; }
    }
}
