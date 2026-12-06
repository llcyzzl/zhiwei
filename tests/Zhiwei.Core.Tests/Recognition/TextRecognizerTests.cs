using Zhiwei.Core.Contracts;
using Zhiwei.Core.Recognition;

namespace Zhiwei.Core.Tests.Recognition;

public sealed class TextRecognizerTests
{
    private static readonly TextRecognizer Recognizer = new();

    private static ActionKind[] KindsOf(RecognitionResult result)
        => result.AvailableActions.Select(action => action.Kind).ToArray();

    [Fact]
    public void Recognize_Link_PrimaryIsOpenLink()
    {
        var result = Recognizer.Recognize("https://zhuanlan.zhihu.com/p/1");

        Assert.Equal("https://zhuanlan.zhihu.com/p/1", result.Text);
        Assert.Null(result.ErrorCode);
        Assert.True(result.HasMatches);
        var link = Assert.IsType<LinkMatch>(Assert.Single(result.Matches));
        Assert.Equal("https://zhuanlan.zhihu.com/p/1", link.Payload);
        Assert.Equal(
            new[] { ActionKind.OpenLink, ActionKind.Search, ActionKind.Translate, ActionKind.AskZhihu },
            KindsOf(result));
        Assert.NotNull(result.PrimaryAction);
        Assert.Equal(ActionKind.OpenLink, result.PrimaryAction.Kind);
        Assert.Equal(link.OriginalText, result.PrimaryAction.Payload);
        Assert.Equal(result.PrimaryAction, result.AvailableActions[0]);
    }

    [Fact]
    public void Recognize_Path_PrimaryIsOpenPathWithNormalizedPayload()
    {
        var result = Recognizer.Recognize("c:/Temp/setup.exe");

        Assert.Null(result.ErrorCode);
        var path = Assert.IsType<PathMatch>(Assert.Single(result.Matches));
        Assert.True(path.IsExecutable);
        Assert.Equal(
            new[] { ActionKind.OpenPath, ActionKind.Search, ActionKind.Translate, ActionKind.AskZhihu },
            KindsOf(result));
        Assert.NotNull(result.PrimaryAction);
        Assert.Equal(ActionKind.OpenPath, result.PrimaryAction.Kind);
        Assert.Equal(@"C:\Temp\setup.exe", result.PrimaryAction.Payload);
        Assert.Equal(path.Payload, result.PrimaryAction.Payload);
    }

    [Fact]
    public void Recognize_PlainText_NoPrimaryAndGenericActionsOnly()
    {
        var result = Recognizer.Recognize("  serendipity  ");

        Assert.Equal("serendipity", result.Text);
        Assert.Null(result.PrimaryAction);
        Assert.Null(result.ErrorCode);
        Assert.Empty(result.Matches);
        Assert.False(result.HasMatches);
        Assert.Equal(
            new[] { ActionKind.Search, ActionKind.Translate, ActionKind.AskZhihu },
            KindsOf(result));
        Assert.All(result.AvailableActions, action => Assert.Equal("serendipity", action.Payload));
    }

    [Fact]
    public void Recognize_UnicodePlainText_GenericActionsPreserveText()
    {
        var result = Recognizer.Recognize("固态电池的界面工程");

        Assert.Equal("固态电池的界面工程", result.Text);
        Assert.Null(result.PrimaryAction);
        Assert.Equal(3, result.AvailableActions.Count);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\u200B\uFEFF")]
    public void Recognize_EmptySelection_EmptyResultWithErrorCode(string? text)
    {
        var result = Recognizer.Recognize(text);

        Assert.True(result.IsEmpty);
        Assert.Equal(string.Empty, result.Text);
        Assert.Null(result.PrimaryAction);
        Assert.Empty(result.AvailableActions);
        Assert.Empty(result.Matches);
        Assert.Equal(ErrorCodes.SelectionEmpty, result.ErrorCode);
    }

    [Fact]
    public void Recognize_TooLongText_OnlyGenericActions()
    {
        var text = new string('a', 401);

        var result = Recognizer.Recognize(text);

        Assert.Equal(401, result.Text.Length);
        Assert.Empty(result.Matches);
        Assert.Null(result.PrimaryAction);
        Assert.Equal(
            new[] { ActionKind.Search, ActionKind.Translate, ActionKind.AskZhihu },
            KindsOf(result));
        Assert.Equal(ErrorCodes.SelectionTooLong, result.ErrorCode);
    }

    [Fact]
    public void Recognize_TooLongUrl_IsNotRecognizedAsLink()
    {
        var url = "https://example.com/" + new string('a', 401 - "https://example.com/".Length);
        Assert.Equal(401, url.Length);

        var result = Recognizer.Recognize(url);

        Assert.Empty(result.Matches);
        Assert.Null(result.PrimaryAction);
        Assert.Equal(ErrorCodes.SelectionTooLong, result.ErrorCode);
    }

    [Fact]
    public void Recognize_ExactlyMaxLengthUrl_IsRecognized()
    {
        var url = "https://example.com/" + new string('a', 400 - "https://example.com/".Length);
        Assert.Equal(400, url.Length);

        var result = Recognizer.Recognize(url);

        Assert.Single(result.Matches);
        Assert.Null(result.ErrorCode);
        Assert.Equal(ActionKind.OpenLink, result.PrimaryAction?.Kind);
    }

    [Theory]
    [InlineData("https://example.com\n第二行")]
    [InlineData("D:\\a\\b.txt\n第二行")]
    [InlineData("第一行\n第二行")]
    public void Recognize_MultiLine_NoStructuredMatch(string text)
    {
        var result = Recognizer.Recognize(text);

        Assert.Empty(result.Matches);
        Assert.Null(result.PrimaryAction);
        Assert.Null(result.ErrorCode);
        Assert.Equal(
            new[] { ActionKind.Search, ActionKind.Translate, ActionKind.AskZhihu },
            KindsOf(result));
    }

    [Fact]
    public void Recognize_TrailingNewline_TrimmedBeforeRecognition()
    {
        var result = Recognizer.Recognize("https://example.com\n");

        Assert.Equal("https://example.com", result.Text);
        Assert.Single(result.Matches);
        Assert.Equal(ActionKind.OpenLink, result.PrimaryAction?.Kind);
    }

    [Fact]
    public void Recognize_SurroundingPunctuation_KeepsTextButCleansPayload()
    {
        var result = Recognizer.Recognize("  https://example.com。 ");

        Assert.Equal("https://example.com。", result.Text);
        var link = Assert.IsType<LinkMatch>(Assert.Single(result.Matches));
        Assert.Equal("https://example.com", link.OriginalText);
        Assert.Equal("https://example.com", result.PrimaryAction?.Payload);
        Assert.All(
            result.AvailableActions.Skip(1),
            action => Assert.Equal("https://example.com。", action.Payload));
    }

    [Fact]
    public void Recognize_PathWithPunctuationAndWrapper_PayloadIsClean()
    {
        var result = Recognizer.Recognize("（D:\\Program Files\\app\\setup.exe），");

        var path = Assert.IsType<PathMatch>(Assert.Single(result.Matches));
        Assert.Equal(@"D:\Program Files\app\setup.exe", path.Payload);
        Assert.True(path.IsExecutable);
        Assert.Equal(ActionKind.OpenPath, result.PrimaryAction?.Kind);
    }

    [Fact]
    public void Recognize_SelectionSnapshot_ReturnsSameActions()
    {
        var snapshot = new SelectionSnapshot("www.zhihu.com", SelectionSource.UiaTextPattern, DateTimeOffset.UtcNow);

        var actions = Recognizer.Recognize(snapshot);

        Assert.Equal(
            new[] { ActionKind.OpenLink, ActionKind.Search, ActionKind.Translate, ActionKind.AskZhihu },
            actions.Select(action => action.Kind).ToArray());
        Assert.Equal("www.zhihu.com", actions[0].Payload);
    }

    [Fact]
    public void Recognize_EmptySelectionSnapshot_ReturnsNoActions()
    {
        var snapshot = new SelectionSnapshot("   ", SelectionSource.MsaaAccessible, DateTimeOffset.UtcNow);

        Assert.Empty(Recognizer.Recognize(snapshot));
    }

    [Fact]
    public void Recognize_NullSelectionSnapshot_ReturnsNoActions()
    {
        Assert.Empty(Recognizer.Recognize((SelectionSnapshot)null!));
    }

    [Fact]
    public void Recognize_CustomMaxLength_DisablesStructuredRecognition()
    {
        var recognizer = new TextRecognizer(new RecognitionOptions { MaxStructuredTextLength = 10 });

        var result = recognizer.Recognize("https://example.com");

        Assert.Empty(result.Matches);
        Assert.Null(result.PrimaryAction);
        Assert.Equal(ErrorCodes.SelectionTooLong, result.ErrorCode);
        Assert.Equal(3, result.AvailableActions.Count);
    }

    [Theory]
    [InlineData("https://example.com")]
    [InlineData(@"C:\Windows\notepad.exe")]
    public void Recognize_PrimaryAction_IsFirstAvailableAction(string text)
    {
        var result = Recognizer.Recognize(text);

        Assert.NotNull(result.PrimaryAction);
        Assert.Equal(result.PrimaryAction, result.AvailableActions[0]);
    }

    [Fact]
    public void Recognize_ActionsNeverIncludeMore()
    {
        var result = Recognizer.Recognize("https://example.com");

        Assert.DoesNotContain(result.AvailableActions, action => action.Kind == ActionKind.More);
    }
}
