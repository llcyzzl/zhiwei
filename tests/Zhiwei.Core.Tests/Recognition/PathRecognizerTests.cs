using Zhiwei.Core.Recognition;

namespace Zhiwei.Core.Tests.Recognition;

public sealed class PathRecognizerTests
{
    private static PathMatch Recognize(string text)
    {
        Assert.True(PathRecognizer.TryRecognize(text, out var match));
        return Assert.IsType<PathMatch>(match);
    }

    [Theory]
    [InlineData(@"D:\文档\实验报告.docx", @"D:\文档\实验报告.docx", "实验报告.docx")]
    [InlineData(@"C:/Users/Me/file.txt", @"C:\Users\Me\file.txt", "file.txt")]
    [InlineData(@"c:/temp/a.log", @"C:\temp\a.log", "a.log")]
    [InlineData(@"D:\a\b", @"D:\a\b", "b")]
    [InlineData(@"D:\\a\\b.txt", @"D:\a\b.txt", "b.txt")]
    [InlineData(@"D:\a b\c d.docx", @"D:\a b\c d.docx", "c d.docx")]
    public void TryRecognize_DriveAbsolutePaths(string text, string expectedPayload, string expectedDisplayName)
    {
        var match = Recognize(text);

        Assert.Equal(RecognitionMatchKind.Path, match.Kind);
        Assert.Equal(text, match.OriginalText);
        Assert.Equal(expectedPayload, match.Payload);
        Assert.Equal(expectedDisplayName, match.DisplayName);
        Assert.False(match.IsUnc);
        Assert.False(match.IsQuoted);
        Assert.False(match.HasEnvironmentVariable);
        Assert.False(match.IsExecutable);
    }

    [Fact]
    public void TryRecognize_DriveRoot_IsAccepted()
    {
        var match = Recognize(@"D:\");

        Assert.Equal(@"D:\", match.Payload);
        Assert.Equal(@"D:\", match.DisplayName);
    }

    [Theory]
    [InlineData(@"\\server\share\folder\a.pdf", @"\\server\share\folder\a.pdf", "a.pdf")]
    [InlineData(@"\\nas\share", @"\\nas\share", "share")]
    [InlineData(@"\\server\share/sub", @"\\server\share\sub", "sub")]
    [InlineData(@"\\server\share\", @"\\server\share\", "share")]
    public void TryRecognize_UncPaths(string text, string expectedPayload, string expectedDisplayName)
    {
        var match = Recognize(text);

        Assert.True(match.IsUnc);
        Assert.Equal(expectedPayload, match.Payload);
        Assert.Equal(expectedDisplayName, match.DisplayName);
        Assert.Equal(text, match.OriginalText);
    }

    [Fact]
    public void TryRecognize_QuotedPathWithSpaces_IsAccepted()
    {
        var match = Recognize("\"D:\\My Documents\\annual report.docx\"");

        Assert.Equal(@"D:\My Documents\annual report.docx", match.Payload);
        Assert.Equal("annual report.docx", match.DisplayName);
        Assert.True(match.IsQuoted);
        Assert.False(match.IsExecutable);
    }

    [Fact]
    public void TryRecognize_ChineseQuotedPath_IsAccepted()
    {
        var match = Recognize("“D:\\我的 文档\\报告.docx”");

        Assert.Equal(@"D:\我的 文档\报告.docx", match.Payload);
        Assert.True(match.IsQuoted);
    }

    [Fact]
    public void TryRecognize_UnquotedPathWithSpaces_IsAccepted()
    {
        var match = Recognize(@"D:\My Documents\a.docx");

        Assert.Equal(@"D:\My Documents\a.docx", match.Payload);
        Assert.False(match.IsQuoted);
    }

    [Theory]
    [InlineData("%USERPROFILE%\\Documents\\file.txt", @"%USERPROFILE%\Documents\file.txt", "USERPROFILE", "file.txt")]
    [InlineData("%TEMP%/logs/out.log", @"%TEMP%\logs\out.log", "TEMP", "out.log")]
    [InlineData("%APPDATA%", "%APPDATA%", "APPDATA", "%APPDATA%")]
    public void TryRecognize_EnvironmentVariablePaths(
        string text,
        string expectedPayload,
        string expectedVariable,
        string expectedDisplayName)
    {
        var match = Recognize(text);

        Assert.Equal(expectedPayload, match.Payload);
        Assert.Equal(expectedVariable, match.EnvironmentVariable);
        Assert.True(match.HasEnvironmentVariable);
        Assert.Equal(expectedDisplayName, match.DisplayName);
        Assert.False(match.IsUnc);
    }

    [Fact]
    public void TryRecognize_QuotedEnvironmentPath_IsQuoted()
    {
        var match = Recognize("\"%USERPROFILE%\\My Docs\\a.txt\"");

        Assert.Equal(@"%USERPROFILE%\My Docs\a.txt", match.Payload);
        Assert.True(match.IsQuoted);
        Assert.Equal("USERPROFILE", match.EnvironmentVariable);
    }

    [Theory]
    [InlineData(@"C:\Tools\setup.exe")]
    [InlineData(@"D:\ai\run.BAT")]
    [InlineData(@"C:\a\x.CmD")]
    [InlineData(@"D:\ps\deploy.ps1")]
    [InlineData(@"C:\pkg\setup.msi")]
    public void TryRecognize_ExecutableExtensions_MarkedExecutable(string text)
    {
        var match = Recognize(text);

        Assert.True(match.IsExecutable);
        Assert.Equal(RecognitionMatchKind.Path, match.Kind);
    }

    [Theory]
    [InlineData(@"C:\a\setup.exe.txt")]
    [InlineData(@"C:\a\readme.txt")]
    [InlineData(@"C:\a\archive.tar.gz")]
    [InlineData(@"%TEMP%\a.log")]
    [InlineData(@"D:\a\b")]
    public void TryRecognize_NonExecutableExtensions_NotExecutable(string text)
    {
        Assert.False(Recognize(text).IsExecutable);
    }

    [Theory]
    [InlineData(@"D:\a\b.txt。", @"D:\a\b.txt")]
    [InlineData(@"D:\a\b.txt，", @"D:\a\b.txt")]
    [InlineData(@"D:\a\b.txt；", @"D:\a\b.txt")]
    [InlineData(@"D:\a\b.txt）", @"D:\a\b.txt")]
    [InlineData(@"（D:\a\b.txt）", @"D:\a\b.txt")]
    [InlineData(@"“D:\a\b.txt”", @"D:\a\b.txt")]
    public void TryRecognize_StripsWrappingAndTrailingPunctuation(string text, string expectedPayload)
    {
        Assert.Equal(expectedPayload, Recognize(text).Payload);
    }

    [Fact]
    public void TryRecognize_TrailingNewline_IsTrimmedAndAccepted()
    {
        var match = Recognize(@"D:\a\b.txt" + "\n");

        Assert.Equal(@"D:\a\b.txt", match.Payload);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("今天的天气很好，我们出去走走吧。")]
    [InlineData("hello world")]
    [InlineData("1234567890")]
    [InlineData("a.txt")]
    [InlineData("folder/dir/file.txt")]
    [InlineData(@".\a\b.txt")]
    [InlineData(@"D:a\b.txt")]
    [InlineData("D:")]
    [InlineData(@"\\server")]
    [InlineData(@"\\")]
    [InlineData(@"\\server\sha:re")]
    [InlineData(@"D:\a?b")]
    [InlineData(@"D:\a*b.txt")]
    [InlineData(@"D:\a|b")]
    [InlineData(@"D:\a<b")]
    [InlineData("%FOO")]
    [InlineData("%1BAD%\\x")]
    [InlineData("%FOO%bar")]
    [InlineData("https://example.com")]
    [InlineData("D:\\a\nD:\\b")]
    [InlineData("/etc/passwd")]
    public void TryRecognize_NonPaths_ReturnFalse(string text)
    {
        Assert.False(PathRecognizer.TryRecognize(text, out var match));
        Assert.Null(match);
    }
}
