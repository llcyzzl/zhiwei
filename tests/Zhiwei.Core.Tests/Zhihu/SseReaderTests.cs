using System.Text;
using Zhiwei.Core.Zhihu;

namespace Zhiwei.Core.Tests.Zhihu;

/// <summary>
/// <see cref="SseReader"/> 纯增量解析单测：全部在内存中按任意字节切片喂入，覆盖 LF / CRLF / 裸 CR、
/// keep-alive 注释、多行 data、UTF-8 多字节字符跨 chunk、[DONE] 标记与单事件大小上限。
/// 不触网、不读写文件。
/// </summary>
public sealed class SseReaderTests
{
    [Fact]
    public void Append_MultipleEventsInOneChunk_ReturnsPayloadsInOrder()
    {
        var results = FeedAll(new SseReader(), "data: 第一\n\ndata: 第二\n\n");

        Assert.Equal(["第一", "第二"], results);
    }

    [Fact]
    public void Append_CrLfLineEndings_DispatchEvent()
    {
        var results = FeedAll(new SseReader(), "data: hello\r\n\r\n");

        Assert.Equal(["hello"], results);
    }

    [Fact]
    public void Append_CrLfSplitAcrossChunks_StillDispatch()
    {
        var reader = new SseReader();

        Assert.Empty(Feed(reader, "data: hello\r"));
        Assert.Equal(["hello"], Feed(reader, "\n\r"));
        Assert.Empty(Feed(reader, "\n"));
    }

    [Fact]
    public void Append_BareCrLineEndings_DispatchEvents()
    {
        var results = FeedAll(new SseReader(), "data: one\r\rdata: two\r\r");

        Assert.Equal(["one", "two"], results);
    }

    [Fact]
    public void Append_DataWithoutSpaceAfterColon_PreservesPayload()
    {
        var results = FeedAll(new SseReader(), "data:{\"ok\":true}\n\n");

        Assert.Equal(["{\"ok\":true}"], results);
    }

    [Fact]
    public void Append_OnlyOneSpaceAfterColon_IsStripped()
    {
        var results = FeedAll(new SseReader(), "data:  x\n\n");

        Assert.Equal([" x"], results);
    }

    [Fact]
    public void Append_MultipleDataLines_JoinsWithNewline()
    {
        var results = FeedAll(new SseReader(), "data: line1\ndata: line2\n\n");

        Assert.Equal(["line1\nline2"], results);
    }

    [Fact]
    public void Append_CommentLines_AreIgnored()
    {
        var results = FeedAll(new SseReader(), ": keep-alive\n\n: ping\ndata: ok\n\n");

        Assert.Equal(["ok"], results);
    }

    [Fact]
    public void Append_Utf8MultiByteSplitAcrossChunks_DecodesCorrectly()
    {
        var reader = new SseReader();
        var bytes = Encoding.UTF8.GetBytes("data: 知乎\n\n");
        var split = Encoding.UTF8.GetBytes("data: ").Length + 2; // 切在「知」的 3 个字节中间

        Assert.Equal(6, Encoding.UTF8.GetByteCount("知乎"));
        Assert.Empty(reader.Append(bytes.AsSpan(0, split)));
        Assert.Equal(["知乎"], reader.Append(bytes.AsSpan(split)));
    }

    [Fact]
    public void Append_BomPrefix_IsSkipped()
    {
        var reader = new SseReader();
        var bytes = new List<byte> { 0xEF, 0xBB, 0xBF };
        bytes.AddRange(Encoding.UTF8.GetBytes("data: hi\n\n"));

        Assert.Equal(["hi"], reader.Append(bytes.ToArray()));
    }

    [Fact]
    public void Append_DonePayload_IsReturnedAndMarksDone()
    {
        var reader = new SseReader();

        var results = Feed(reader, "data: [DONE]\n\n");

        Assert.Equal(["[DONE]"], results);
        Assert.True(reader.IsDone);
        Assert.False(new SseReader().IsDone);
    }

    [Fact]
    public void Complete_WithoutTrailingBlankLine_DispatchesLastEvent()
    {
        var reader = new SseReader();

        Assert.Empty(Feed(reader, "data: tail"));
        Assert.False(reader.IsDone);
        Assert.Equal(["tail"], reader.Complete());
    }

    [Fact]
    public void Append_EventExceedingLimit_ThrowsStreamInterrupted()
    {
        var reader = new SseReader(maxEventBytes: 32);

        var exception = Assert.Throws<ZhihuApiException>(() => FeedTooLarge(reader));

        Assert.Equal(ErrorCodes.StreamInterrupted, exception.ErrorCode);
    }

    [Fact]
    public void Append_EmptyChunk_ReturnsEmptyList()
    {
        var reader = new SseReader();

        Assert.Empty(reader.Append(ReadOnlySpan<byte>.Empty));
    }

    [Fact]
    public void Clear_DropsPendingEventAndQueuedPayloads()
    {
        var reader = new SseReader();
        Assert.Equal(["one"], Feed(reader, "data: one\n\n"));
        Assert.Empty(Feed(reader, "data: partial"));

        reader.Clear();

        Assert.False(reader.IsDone);
        Assert.Equal(["two"], Feed(reader, "data: two\n\n"));
    }

    private static IReadOnlyList<string> Feed(SseReader reader, string chunk)
        => reader.Append(Encoding.UTF8.GetBytes(chunk));

    private static List<string> FeedAll(SseReader reader, params string[] chunks)
    {
        var results = new List<string>();
        foreach (var chunk in chunks)
        {
            results.AddRange(reader.Append(Encoding.UTF8.GetBytes(chunk)));
        }

        return results;
    }

    private static void FeedTooLarge(SseReader reader)
        => reader.Append(Encoding.UTF8.GetBytes("data: " + new string('a', 64)));
}
