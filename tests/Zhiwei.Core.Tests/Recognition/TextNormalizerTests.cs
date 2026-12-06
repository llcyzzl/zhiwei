using Zhiwei.Core.Recognition;

namespace Zhiwei.Core.Tests.Recognition;

public sealed class TextNormalizerTests
{
    [Fact]
    public void Normalize_TrimsOuterWhitespace()
    {
        var result = TextNormalizer.Normalize("  https://example.com  ");

        Assert.Equal("https://example.com", result.Text);
        Assert.Equal("  https://example.com  ", result.Original);
        Assert.False(result.IsEmpty);
        Assert.False(result.IsMultiLine);
    }

    [Fact]
    public void Normalize_TrimsZeroWidthAndBomChars()
    {
        var result = TextNormalizer.Normalize("\uFEFF\u200B\u200E  中文内容\u200B\uFEFF");

        Assert.Equal("中文内容", result.Text);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\r\n")]
    [InlineData("\u200B\uFEFF\u200E")]
    public void Normalize_NoVisibleContent_IsEmpty(string? text)
    {
        var result = TextNormalizer.Normalize(text);

        Assert.True(result.IsEmpty);
        Assert.Equal(string.Empty, result.Text);
        Assert.False(result.IsMultiLine);
    }

    [Fact]
    public void Normalize_TrimsOuterControlChars()
    {
        var result = TextNormalizer.Normalize("\u0000\u001Ftext\u007F");

        Assert.Equal("text", result.Text);
    }

    [Theory]
    [InlineData("a\nb")]
    [InlineData("a\r\nb")]
    [InlineData("a\u0085b")]
    [InlineData("a\u2028b")]
    [InlineData("https://example.com\n第二行")]
    public void Normalize_InternalLineBreak_IsMultiLine(string text)
    {
        Assert.True(TextNormalizer.Normalize(text).IsMultiLine);
    }

    [Theory]
    [InlineData("https://example.com")]
    [InlineData("https://example.com\n")]
    [InlineData("a b")]
    [InlineData("a\tb")]
    public void Normalize_NoInternalLineBreak_IsSingleLine(string text)
    {
        Assert.False(TextNormalizer.Normalize(text).IsMultiLine);
    }

    [Fact]
    public void Normalize_PreservesInternalWhitespace()
    {
        var result = TextNormalizer.Normalize("  a  b  ");

        Assert.Equal("a  b", result.Text);
    }

    [Fact]
    public void Normalize_LengthIsUtf16Length()
    {
        // Emoji 占两个 UTF-16 码元。
        var result = TextNormalizer.Normalize("😀a");

        Assert.Equal(3, result.Length);
        Assert.Equal(result.Text.Length, result.Length);
    }

    [Fact]
    public void Normalize_OriginalPreserved()
    {
        var result = TextNormalizer.Normalize("\t原始\n文本 ");

        Assert.Equal("\t原始\n文本 ", result.Original);
        Assert.Equal("原始\n文本", result.Text);
        Assert.True(result.IsMultiLine);
    }
}
