using Zhiwei.Core.Recognition;

namespace Zhiwei.Core.Tests.Recognition;

public sealed class LinkRecognizerTests
{
    private static LinkMatch Recognize(string text)
    {
        Assert.True(LinkRecognizer.TryRecognize(text, out var match));
        return Assert.IsType<LinkMatch>(match);
    }

    [Theory]
    [InlineData("https://zhuanlan.zhihu.com/p/123456", "https://zhuanlan.zhihu.com/p/123456", "zhuanlan.zhihu.com")]
    [InlineData("http://example.com", "http://example.com/", "example.com")]
    [InlineData("HTTPS://EXAMPLE.COM/Path", "https://example.com/Path", "example.com")]
    [InlineData("https://example.com:8443/a", "https://example.com:8443/a", "example.com")]
    [InlineData(
        "https://en.wikipedia.org/wiki/Serendipity_(disambiguation)",
        "https://en.wikipedia.org/wiki/Serendipity_(disambiguation)",
        "en.wikipedia.org")]
    [InlineData(
        "https://www.zhihu.com/search?q=dotnet&type=content",
        "https://www.zhihu.com/search?q=dotnet&type=content",
        "www.zhihu.com")]
    public void TryRecognize_AbsoluteHttpLinks(string text, string expectedUri, string expectedDomain)
    {
        var match = Recognize(text);

        Assert.Equal(text, match.OriginalText);
        Assert.Equal(text, match.Payload);
        Assert.Equal(expectedUri, match.Uri.AbsoluteUri);
        Assert.Equal(expectedDomain, match.DisplayDomain);
        Assert.Equal(LinkForm.Absolute, match.Form);
        Assert.True(match.HasExplicitScheme);
        Assert.False(match.IsBareDomain);
    }

    [Fact]
    public void TryRecognize_ChineseUrl_IsAcceptedAndPercentEncoded()
    {
        var match = Recognize("https://zh.wikipedia.org/wiki/中文");

        Assert.Equal("https://zh.wikipedia.org/wiki/中文", match.OriginalText);
        Assert.Equal("zh.wikipedia.org", match.DisplayDomain);
        Assert.Equal("https://zh.wikipedia.org/wiki/%E4%B8%AD%E6%96%87", match.Uri.AbsoluteUri);
        Assert.Equal(LinkForm.Absolute, match.Form);
    }

    [Fact]
    public void TryRecognize_UnicodeHost_KeepsHostForDisplay()
    {
        var match = Recognize("https://例子.测试/路径");

        Assert.Equal("例子.测试", match.DisplayDomain);
        Assert.Equal("https", match.Uri.Scheme);
        Assert.Equal("/%E8%B7%AF%E5%BE%84", match.Uri.AbsolutePath);
    }

    [Theory]
    [InlineData("www.zhihu.com/question/1", "https://www.zhihu.com/question/1", "www.zhihu.com")]
    [InlineData("WWW.ZHIHU.COM", "https://www.zhihu.com/", "www.zhihu.com")]
    public void TryRecognize_WwwLinks_GetHttpsPrefix(string text, string expectedUri, string expectedDomain)
    {
        var match = Recognize(text);

        Assert.Equal(LinkForm.Www, match.Form);
        Assert.False(match.HasExplicitScheme);
        Assert.Equal(text, match.OriginalText);
        Assert.Equal(expectedUri, match.Uri.AbsoluteUri);
        Assert.Equal(expectedDomain, match.DisplayDomain);
    }

    [Theory]
    [InlineData("example.com", "example.com", "https://example.com/")]
    [InlineData("example.com/path", "example.com", "https://example.com/path")]
    [InlineData("sub.example.co.uk/x", "sub.example.co.uk", "https://sub.example.co.uk/x")]
    [InlineData("my-site.io/a-b", "my-site.io", "https://my-site.io/a-b")]
    [InlineData("example.com:8080/x", "example.com", "https://example.com:8080/x")]
    public void TryRecognize_BareDomains_GetHttpsPrefix(string text, string expectedDomain, string expectedUri)
    {
        var match = Recognize(text);

        Assert.Equal(LinkForm.BareDomain, match.Form);
        Assert.True(match.IsBareDomain);
        Assert.Equal(text, match.OriginalText);
        Assert.Equal(expectedDomain, match.DisplayDomain);
        Assert.Equal(expectedUri, match.Uri.AbsoluteUri);
    }

    [Fact]
    public void TryRecognize_ChineseBareDomain_IsAccepted()
    {
        var match = Recognize("例子.中国");

        Assert.Equal(LinkForm.BareDomain, match.Form);
        Assert.Equal("例子.中国", match.Uri.Host);
        Assert.Equal("https", match.Uri.Scheme);
    }

    [Theory]
    [InlineData("https://example.com。", "https://example.com")]
    [InlineData("https://example.com，", "https://example.com")]
    [InlineData("https://example.com、", "https://example.com")]
    [InlineData("https://example.com；", "https://example.com")]
    [InlineData("https://example.com：", "https://example.com")]
    [InlineData("https://example.com！", "https://example.com")]
    [InlineData("https://example.com？", "https://example.com")]
    [InlineData("https://example.com/path。", "https://example.com/path")]
    [InlineData("https://example.com/path！", "https://example.com/path")]
    [InlineData("https://example.com)", "https://example.com")]
    [InlineData("https://example.com]", "https://example.com")]
    [InlineData("https://example.com}", "https://example.com")]
    [InlineData("https://example.com》", "https://example.com")]
    [InlineData("https://example.com\"", "https://example.com")]
    [InlineData("https://example.com'", "https://example.com")]
    [InlineData("https://example.com.", "https://example.com")]
    [InlineData("https://example.com,", "https://example.com")]
    [InlineData("https://example.com;", "https://example.com")]
    [InlineData("https://example.com:", "https://example.com")]
    [InlineData("https://example.com!", "https://example.com")]
    [InlineData("https://example.com?", "https://example.com")]
    [InlineData("https://example.com/。", "https://example.com/")]
    [InlineData("（https://example.com）", "https://example.com")]
    [InlineData("“https://example.com”。", "https://example.com")]
    [InlineData("「https://example.com」", "https://example.com")]
    [InlineData("\"https://example.com\"", "https://example.com")]
    [InlineData("'https://example.com'", "https://example.com")]
    [InlineData("<https://example.com>", "https://example.com")]
    public void TryRecognize_StripsWrappingAndTrailingPunctuation(string text, string expectedOriginal)
    {
        var match = Recognize(text);

        Assert.Equal(expectedOriginal, match.OriginalText);
        Assert.Equal("example.com", match.DisplayDomain);
    }

    [Theory]
    [InlineData("www.zhihu.com。", "www.zhihu.com")]
    [InlineData("example.com/path。", "example.com/path")]
    [InlineData("example.com，", "example.com")]
    public void TryRecognize_PrefixedAndBareLinks_StripTrailingPunctuation(string text, string expectedOriginal)
    {
        Assert.Equal(expectedOriginal, Recognize(text).OriginalText);
    }

    [Theory]
    [InlineData("https://en.wikipedia.org/wiki/Foo_(bar)", "https://en.wikipedia.org/wiki/Foo_(bar)")]
    [InlineData("(https://en.wikipedia.org/wiki/Foo_(bar))", "https://en.wikipedia.org/wiki/Foo_(bar)")]
    [InlineData("https://example.com/a(b)c", "https://example.com/a(b)c")]
    [InlineData("https://en.wikipedia.org/wiki/Foo_(bar).", "https://en.wikipedia.org/wiki/Foo_(bar)")]
    public void TryRecognize_KeepsBalancedParentheses(string text, string expectedOriginal)
    {
        var match = Recognize(text);

        Assert.Equal(expectedOriginal, match.OriginalText);
        Assert.Equal(expectedOriginal, match.Uri.AbsoluteUri);
    }

    [Theory]
    [InlineData("hello world")]
    [InlineData("这是一句普通的中文。")]
    [InlineData("12345")]
    [InlineData("123.456")]
    [InlineData("readme.md")]
    [InlineData("logo.ai")]
    [InlineData("script.py")]
    [InlineData("file.local")]
    [InlineData("internal.corp")]
    [InlineData("git checkout main")]
    [InlineData("www")]
    [InlineData("www.")]
    [InlineData("http://")]
    [InlineData("https://")]
    [InlineData("ftp://example.com")]
    [InlineData("example")]
    [InlineData("example.com extra")]
    [InlineData("exam ple.com")]
    [InlineData("D:\\Windows\\notepad.exe")]
    [InlineData("user@example.com")]
    [InlineData("https://exa mple.com")]
    [InlineData("https://example.com\nhttps://example.org")]
    [InlineData("example.123")]
    [InlineData("-example.com")]
    [InlineData("example..com")]
    [InlineData("//example.com")]
    [InlineData("https://exa\u200Bmple.com")]
    public void TryRecognize_NonLinks_ReturnFalse(string text)
    {
        Assert.False(LinkRecognizer.TryRecognize(text, out var match));
        Assert.Null(match);
    }

    [Theory]
    [InlineData("com", true)]
    [InlineData(".COM", true)]
    [InlineData("cn", true)]
    [InlineData("中国", true)]
    [InlineData("local", false)]
    [InlineData("md", false)]
    [InlineData("ai", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void InternetTlds_WhitelistWorks(string? tld, bool expected)
    {
        Assert.Equal(expected, InternetTlds.IsStandard(tld));
    }

    [Fact]
    public void InternetTlds_IsConservativeButNonTrivial()
    {
        Assert.True(InternetTlds.Count > 100);
        Assert.Contains("com", InternetTlds.Standard);
        Assert.DoesNotContain("md", InternetTlds.Standard);
    }
}
