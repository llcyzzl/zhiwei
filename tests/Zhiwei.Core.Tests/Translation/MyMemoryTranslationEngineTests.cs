using System.Net;
using System.Text;
using Zhiwei.Core;
using Zhiwei.Core.Translation;

namespace Zhiwei.Core.Tests.Translation;

/// <summary>
/// MyMemory 在线翻译引擎的离线单测：全部经 HttpMessageHandler 注入，不触网、不耗额度。
/// </summary>
public sealed class MyMemoryTranslationEngineTests
{
    private const string SuccessBody =
        """{"responseData":{"translatedText":"你好世界","match":1},"quotaFinished":false,"responseDetails":"","responseStatus":200}""";

    [Fact]
    public async Task TranslateAsync_EnglishToChinese_MapsResultAndMarksOnline()
    {
        var handler = new RecordingHandler(_ => Json(SuccessBody));
        var engine = new MyMemoryTranslationEngine(new HttpClient(handler));

        var result = await engine.TranslateAsync("Hello world", "zh-Hans", CancellationToken.None);

        Assert.Equal("你好世界", result.Text);
        Assert.Equal(MyMemoryTranslationEngine.EngineName, result.Engine);
        Assert.False(result.IsOffline);
        var requestUri = Assert.Single(handler.Requests).RequestUri!;
        Assert.Equal("api.mymemory.translated.net", requestUri.Host);
        Assert.Contains("q=Hello%20world", requestUri.Query, StringComparison.Ordinal);
        Assert.Contains("en%7Czh-CN", requestUri.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TranslateAsync_ChineseInputTargetChinese_FlipsToEnglish()
    {
        var handler = new RecordingHandler(_ => Json("""{"responseData":{"translatedText":"Hello"},"responseStatus":200}"""));
        var engine = new MyMemoryTranslationEngine(new HttpClient(handler));

        await engine.TranslateAsync("你好", "zh-Hans", CancellationToken.None);

        Assert.Contains("langpair=zh-CN%7Cen", Assert.Single(handler.Requests).RequestUri!.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TranslateAsync_HtmlEntities_AreDecoded()
    {
        var body = """{"responseData":{"translatedText":"a &amp; b &quot;quoted&quot;"},"responseStatus":200}""";
        var engine = new MyMemoryTranslationEngine(new HttpClient(new RecordingHandler(_ => Json(body))));

        var result = await engine.TranslateAsync("a & b \"quoted\"", "zh-Hans", CancellationToken.None);

        Assert.Equal("a & b \"quoted\"", result.Text);
    }

    [Fact]
    public async Task TranslateAsync_TooLong_ThrowsInvalidArgument()
    {
        var engine = new MyMemoryTranslationEngine(new HttpClient(new RecordingHandler(_ => Json(SuccessBody))));
        var text = new string('a', MyMemoryTranslationEngine.MaxRequestBytes + 1);

        var ex = await Assert.ThrowsAsync<TranslationException>(
            () => engine.TranslateAsync(text, "zh-Hans", CancellationToken.None));

        Assert.Equal(ErrorCodes.InvalidArgument, ex.ErrorCode);
    }

    [Fact]
    public async Task TranslateAsync_EmptyText_ThrowsSelectionEmpty()
    {
        var engine = new MyMemoryTranslationEngine(new HttpClient(new RecordingHandler(_ => Json(SuccessBody))));

        var ex = await Assert.ThrowsAsync<TranslationException>(
            () => engine.TranslateAsync("   ", "zh-Hans", CancellationToken.None));

        Assert.Equal(ErrorCodes.SelectionEmpty, ex.ErrorCode);
    }

    [Fact]
    public async Task TranslateAsync_QuotaWarningInsideText_ThrowsQuotaExceeded()
    {
        var body = """{"responseData":{"translatedText":"MYMEMORY WARNING: YOU USED ALL AVAILABLE FREE TRANSLATIONS FOR TODAY."},"responseStatus":200}""";
        var engine = new MyMemoryTranslationEngine(new HttpClient(new RecordingHandler(_ => Json(body))));

        var ex = await Assert.ThrowsAsync<TranslationException>(
            () => engine.TranslateAsync("Hello", "zh-Hans", CancellationToken.None));

        Assert.Equal(ErrorCodes.QuotaExceeded, ex.ErrorCode);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, ErrorCodes.RateLimited)]
    [InlineData(HttpStatusCode.Forbidden, ErrorCodes.QuotaExceeded)]
    [InlineData(HttpStatusCode.InternalServerError, ErrorCodes.ServerError)]
    public async Task TranslateAsync_HttpFailure_MapsErrorCode(HttpStatusCode status, string expectedCode)
    {
        var engine = new MyMemoryTranslationEngine(
            new HttpClient(new RecordingHandler(_ => new HttpResponseMessage(status))));

        var ex = await Assert.ThrowsAsync<TranslationException>(
            () => engine.TranslateAsync("Hello", "zh-Hans", CancellationToken.None));

        Assert.Equal(expectedCode, ex.ErrorCode);
    }

    [Fact]
    public async Task TranslateAsync_Non200ResponseStatus_MapsQuota()
    {
        var body = """{"responseData":{"translatedText":"'AUTO' IS INVALID"},"responseStatus":403,"responseDetails":"quota"}""";
        var engine = new MyMemoryTranslationEngine(new HttpClient(new RecordingHandler(_ => Json(body))));

        var ex = await Assert.ThrowsAsync<TranslationException>(
            () => engine.TranslateAsync("Hello", "zh-Hans", CancellationToken.None));

        Assert.Equal(ErrorCodes.QuotaExceeded, ex.ErrorCode);
    }

    [Fact]
    public async Task TranslateAsync_NetworkFailure_MapsNetworkError()
    {
        var engine = new MyMemoryTranslationEngine(
            new HttpClient(new RecordingHandler(_ => throw new HttpRequestException("boom"))));

        var ex = await Assert.ThrowsAsync<TranslationException>(
            () => engine.TranslateAsync("Hello", "zh-Hans", CancellationToken.None));

        Assert.Equal(ErrorCodes.NetworkError, ex.ErrorCode);
    }

    [Fact]
    public async Task TranslateAsync_ExternalCancellation_Propagates()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        var engine = new MyMemoryTranslationEngine(new HttpClient(new SlowHandler()));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => engine.TranslateAsync("Hello", "zh-Hans", cts.Token));
    }

    [Theory]
    [InlineData("hello", "en")]
    [InlineData("固态电池", "zh-CN")]
    [InlineData("こんにちは", "ja")]
    [InlineData("안녕하세요", "ko")]
    [InlineData("привет", "ru")]
    [InlineData("123 !!!", "en")]
    public void DetectLanguage_ReturnsExpected(string text, string expected)
    {
        Assert.Equal(expected, MyMemoryTranslationEngine.DetectLanguage(text));
    }

    [Theory]
    [InlineData("zh-Hans", "zh-CN")]
    [InlineData("zh_CN", "zh-CN")]
    [InlineData("zh", "zh-CN")]
    [InlineData("en-US", "en")]
    [InlineData("ja", "ja")]
    public void NormalizeLanguage_ReturnsMyMemoryCode(string input, string expected)
    {
        Assert.Equal(expected, MyMemoryTranslationEngine.NormalizeLanguage(input));
    }

    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json"),
    };

    private sealed class SlowHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(responder(request));
        }
    }
}
