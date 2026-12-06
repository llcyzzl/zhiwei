using Zhiwei.Core.Actions;

namespace Zhiwei.Core.Tests.Actions;

public sealed class LinkTargetNormalizerTests
{
    [Theory]
    [InlineData("https://example.com", "https://example.com/")]
    [InlineData("http://example.com/path?a=1", "http://example.com/path?a=1")]
    [InlineData("example.com", "https://example.com/")]
    [InlineData("www.example.com/a/b", "https://www.example.com/a/b")]
    [InlineData("example.com:8080/x", "https://example.com:8080/x")]
    [InlineData("HTTPS://EXAMPLE.COM/Path", "https://example.com/Path")]
    [InlineData("  https://example.com  ", "https://example.com/")]
    [InlineData("<https://example.com>", "https://example.com/")]
    [InlineData("\"https://example.com\"", "https://example.com/")]
    [InlineData("https://example.com/search?q=dotnet&type=content", "https://example.com/search?q=dotnet&type=content")]
    public void TryNormalize_ValidHttpLinks(string payload, string expectedAbsoluteUri)
    {
        Assert.True(LinkTargetNormalizer.TryNormalize(payload, out var uri));

        Assert.NotNull(uri);
        Assert.Equal(expectedAbsoluteUri, uri.AbsoluteUri);
        Assert.True(uri.Scheme is "http" or "https");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("javascript:alert(1)")]
    [InlineData("javascript:void(0)")]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("file://server/share/a.txt")]
    [InlineData("mailto:someone@example.com")]
    [InlineData("ftp://example.com/file")]
    [InlineData("data:text/html,<b>x</b>")]
    [InlineData("C:\\Windows\\System32\\calc.exe")]
    [InlineData("C:/Windows")]
    [InlineData("\\\\server\\share\\a.txt")]
    [InlineData("https://user:pass@example.com/")]
    [InlineData("https://")]
    [InlineData("http://")]
    [InlineData("http:///path")]
    [InlineData("java\nscript:alert(1)")]
    [InlineData("%USERPROFILE%\\Desktop")]
    [InlineData("https://exa mple.com/")]
    public void TryNormalize_InvalidOrUnsafeTargets_AreRejected(string? payload)
    {
        Assert.False(LinkTargetNormalizer.TryNormalize(payload, out var uri));
        Assert.Null(uri);
    }
}
