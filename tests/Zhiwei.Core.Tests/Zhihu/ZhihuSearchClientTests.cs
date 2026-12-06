using System.Globalization;
using System.Net;
using Zhiwei.Core.Contracts;
using Zhiwei.Core.Zhihu;

namespace Zhiwei.Core.Tests.Zhihu;

/// <summary>
/// <see cref="ZhihuSearchClient"/> 单测：请求方法/地址/鉴权头/时间戳、成功映射、空数据、
/// 信封错误码映射、HTTP 状态映射、网络错误、超时与参数校验。全程使用假 Handler，不触网。
/// </summary>
public sealed class ZhihuSearchClientTests
{
    private const string Secret = "test-secret-value";

    private const string SuccessEnvelope =
        """{"Code":0,"Message":"success","Data":{"HasMore":false,"SearchHashId":"hash-1","Items":[{"Title":"如何理解依赖注入？","Url":"https://www.zhihu.com/question/1","ContentText":"依赖注入是一种<em>设计模式</em>","AuthorName":"张三","CommentCount":3},{"Title":"","Url":"https://www.zhihu.com/question/2","ContentText":"空标题应被过滤"},{"Title":"空链接应被过滤","Url":""}]}}""";

    [Fact]
    public async Task SearchAsync_ZhihuScope_SendsExpectedRequestAndMapsItems()
    {
        var handler = FakeHttpMessageHandler.Json(HttpStatusCode.OK, SuccessEnvelope);
        using var http = new HttpClient(handler);
        var client = new ZhihuSearchClient(http, new StubSecretStore(Secret));

        var results = await client.SearchAsync("依赖 注入", SearchScope.Zhihu, CancellationToken.None);

        var item = Assert.Single(results);
        Assert.Equal("如何理解依赖注入？", item.Title);
        Assert.Equal("https://www.zhihu.com/question/1", item.Url);
        Assert.Equal("依赖注入是一种<em>设计模式</em>", item.Excerpt);
        Assert.Equal("张三", item.AuthorName);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("https://developer.zhihu.com/api/v1/content/zhihu_search", request.RequestUri!.AbsoluteUri.Split('?')[0]);
        Assert.Contains("Query=" + Uri.EscapeDataString("依赖 注入"), request.RequestUri.Query);
        Assert.Contains("Count=10", request.RequestUri.Query);
        Assert.Equal("Bearer " + Secret, request.Header("Authorization"));
        Assert.Contains("application/json", request.Header("Accept"));

        var timestamp = long.Parse(request.Header("X-Request-Timestamp")!, CultureInfo.InvariantCulture);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        Assert.InRange(timestamp, now - 60, now + 60);
    }

    [Fact]
    public async Task SearchAsync_GlobalScope_UsesGlobalSearchPath()
    {
        var handler = FakeHttpMessageHandler.Json(HttpStatusCode.OK, """{"Code":0,"Message":"success","Data":{"Items":[]}}""");
        using var http = new HttpClient(handler);
        var client = new ZhihuSearchClient(http, new StubSecretStore(Secret));

        var results = await client.SearchAsync("问题", SearchScope.Global, CancellationToken.None);

        Assert.Empty(results);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("/api/v1/content/global_search", request.RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task SearchAsync_NullData_ReturnsEmptyList()
    {
        var handler = FakeHttpMessageHandler.Json(
            HttpStatusCode.OK,
            """{"Code":0,"Message":"success","Data":null}""");
        using var http = new HttpClient(handler);
        var client = new ZhihuSearchClient(http, new StubSecretStore(Secret));

        var results = await client.SearchAsync("问题", SearchScope.Zhihu, CancellationToken.None);

        Assert.Empty(results);
    }

    [Fact]
    public async Task SearchAsync_ApiCode10001_ThrowsInvalidArgument()
    {
        var error = await CaptureErrorAsync(FakeHttpMessageHandler.Json(HttpStatusCode.OK, ErrorEnvelope(10001, "参数错误")));

        Assert.Equal(ErrorCodes.InvalidArgument, error.ErrorCode);
        Assert.False(error.IsRetryable);
    }

    [Fact]
    public async Task SearchAsync_ApiCode20001_ThrowsAuthInvalid()
    {
        var error = await CaptureErrorAsync(FakeHttpMessageHandler.Json(HttpStatusCode.OK, ErrorEnvelope(20001, "鉴权失败")));

        Assert.Equal(ErrorCodes.AuthInvalid, error.ErrorCode);
    }

    [Fact]
    public async Task SearchAsync_ApiCode30001_ThrowsRateLimitedAndRetryable()
    {
        var error = await CaptureErrorAsync(FakeHttpMessageHandler.Json(HttpStatusCode.OK, ErrorEnvelope(30001, "频率限制")));

        Assert.Equal(ErrorCodes.RateLimited, error.ErrorCode);
        Assert.True(error.IsRetryable);
    }

    [Fact]
    public async Task SearchAsync_ApiCode30002_ThrowsQuotaExceededNotRetryable()
    {
        var error = await CaptureErrorAsync(FakeHttpMessageHandler.Json(HttpStatusCode.OK, ErrorEnvelope(30002, "quota exceeded")));

        Assert.Equal(ErrorCodes.QuotaExceeded, error.ErrorCode);
        Assert.False(error.IsRetryable);
    }

    [Fact]
    public async Task SearchAsync_ApiCode90001_ThrowsServerError()
    {
        var error = await CaptureErrorAsync(FakeHttpMessageHandler.Json(HttpStatusCode.OK, ErrorEnvelope(90001, "内部错误")));

        Assert.Equal(ErrorCodes.ServerError, error.ErrorCode);
        Assert.True(error.IsRetryable);
    }

    [Fact]
    public async Task SearchAsync_UnknownApiCode_ThrowsServerError()
    {
        var error = await CaptureErrorAsync(FakeHttpMessageHandler.Json(HttpStatusCode.OK, ErrorEnvelope(12345, "未知错误")));

        Assert.Equal(ErrorCodes.ServerError, error.ErrorCode);
    }

    [Fact]
    public async Task SearchAsync_ApiCodeAsString_StillMapsRateLimited()
    {
        var error = await CaptureErrorAsync(FakeHttpMessageHandler.Json(
            HttpStatusCode.OK,
            """{"Code":"30001","Message":"频率限制","Data":null}"""));

        Assert.Equal(ErrorCodes.RateLimited, error.ErrorCode);
    }

    [Fact]
    public async Task SearchAsync_Http401_ThrowsAuthInvalid()
    {
        var error = await CaptureErrorAsync(FakeHttpMessageHandler.Json(
            HttpStatusCode.Unauthorized,
            """{"error":{"message":"invalid token","type":"auth","code":"invalid_api_key"}}"""));

        Assert.Equal(ErrorCodes.AuthInvalid, error.ErrorCode);
        Assert.Equal(401, error.HttpStatus);
        Assert.DoesNotContain(Secret, error.Message);
    }

    [Fact]
    public async Task SearchAsync_Http429_ThrowsRateLimited()
    {
        var error = await CaptureErrorAsync(FakeHttpMessageHandler.Json(HttpStatusCode.TooManyRequests, "{}"));

        Assert.Equal(ErrorCodes.RateLimited, error.ErrorCode);
        Assert.True(error.IsRetryable);
    }

    [Fact]
    public async Task SearchAsync_Http500_ThrowsServerError()
    {
        var error = await CaptureErrorAsync(FakeHttpMessageHandler.Json(HttpStatusCode.InternalServerError, "{}"));

        Assert.Equal(ErrorCodes.ServerError, error.ErrorCode);
        Assert.True(error.IsRetryable);
    }

    [Fact]
    public async Task SearchAsync_Http408_ThrowsTimeout()
    {
        var error = await CaptureErrorAsync(FakeHttpMessageHandler.Json(HttpStatusCode.RequestTimeout, "{}"));

        Assert.Equal(ErrorCodes.Timeout, error.ErrorCode);
    }

    [Fact]
    public async Task SearchAsync_MalformedJson_ThrowsServerError()
    {
        var error = await CaptureErrorAsync(FakeHttpMessageHandler.Json(HttpStatusCode.OK, "not-json"));

        Assert.Equal(ErrorCodes.ServerError, error.ErrorCode);
    }

    [Fact]
    public async Task SearchAsync_NetworkFailure_ThrowsNetworkError()
    {
        var handler = new FakeHttpMessageHandler((_, _) =>
            Task.FromException<HttpResponseMessage>(new HttpRequestException("连接被拒绝")));
        using var http = new HttpClient(handler);
        var client = new ZhihuSearchClient(http, new StubSecretStore(Secret));

        var error = await Assert.ThrowsAsync<ZhihuApiException>(
            () => client.SearchAsync("问题", SearchScope.Zhihu, CancellationToken.None));

        Assert.Equal(ErrorCodes.NetworkError, error.ErrorCode);
        Assert.True(error.IsRetryable);
    }

    [Fact]
    public async Task SearchAsync_Timeout_ThrowsTimeout()
    {
        var handler = new FakeHttpMessageHandler(async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var options = ZhihuApiOptions.Default with { TotalTimeout = TimeSpan.FromMilliseconds(50) };
        using var http = new HttpClient(handler);
        var client = new ZhihuSearchClient(http, new StubSecretStore(Secret), options);

        var error = await Assert.ThrowsAsync<ZhihuApiException>(
            () => client.SearchAsync("问题", SearchScope.Zhihu, CancellationToken.None));

        Assert.Equal(ErrorCodes.Timeout, error.ErrorCode);
        Assert.True(error.IsRetryable);
    }

    [Fact]
    public async Task SearchAsync_EmptyQuery_ThrowsInvalidArgumentWithoutRequest()
    {
        var handler = FakeHttpMessageHandler.Json(HttpStatusCode.OK, SuccessEnvelope);
        using var http = new HttpClient(handler);
        var client = new ZhihuSearchClient(http, new StubSecretStore(Secret));

        var error = await Assert.ThrowsAsync<ZhihuApiException>(
            () => client.SearchAsync("   ", SearchScope.Zhihu, CancellationToken.None));

        Assert.Equal(ErrorCodes.InvalidArgument, error.ErrorCode);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task SearchAsync_NoSecret_ThrowsAuthRequiredWithoutRequest()
    {
        var handler = FakeHttpMessageHandler.Json(HttpStatusCode.OK, SuccessEnvelope);
        var store = new StubSecretStore(null);
        using var http = new HttpClient(handler);
        var client = new ZhihuSearchClient(http, store);

        var error = await Assert.ThrowsAsync<ZhihuApiException>(
            () => client.SearchAsync("问题", SearchScope.Zhihu, CancellationToken.None));

        Assert.Equal(ErrorCodes.AuthRequired, error.ErrorCode);
        Assert.False(error.IsRetryable);
        Assert.Empty(handler.Requests);
        Assert.Equal(1, store.GetCalls);
        Assert.Equal(ZhihuApiOptions.SecretName, store.LastRequestedName);
    }

    private static async Task<ZhihuApiException> CaptureErrorAsync(FakeHttpMessageHandler handler)
    {
        using var http = new HttpClient(handler);
        var client = new ZhihuSearchClient(http, new StubSecretStore(Secret));
        return await Assert.ThrowsAsync<ZhihuApiException>(
            () => client.SearchAsync("问题", SearchScope.Zhihu, CancellationToken.None));
    }

    private static string ErrorEnvelope(int code, string message)
        => $"{{\"Code\":{code},\"Message\":\"{message}\",\"Data\":null}}";
}
