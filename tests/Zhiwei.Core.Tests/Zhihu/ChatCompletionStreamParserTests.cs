using Zhiwei.Core.Contracts;
using Zhiwei.Core.Zhihu;

namespace Zhiwei.Core.Tests.Zhihu;

/// <summary>
/// <see cref="ChatCompletionStreamParser"/> 单测：覆盖 reasoning/content 增量、finish_reason=stop、
/// 流中 error、坏 JSON 容错、空 choices、未知字段与 [DONE]。
/// </summary>
public sealed class ChatCompletionStreamParserTests
{
    [Fact]
    public void Parse_ReasoningContent_ReturnsReasoningDelta()
    {
        var chunk = ChatCompletionStreamParser.Parse(
            """{"id":"chatcmpl-1","object":"chat.completion.chunk","created":1740470400,"model":"zhida-thinking-1p5","choices":[{"index":0,"delta":{"role":"assistant","reasoning_content":"先分析背景"},"finish_reason":null}]}""");

        Assert.NotNull(chunk.Delta);
        Assert.Equal("先分析背景", chunk.Delta.Reasoning);
        Assert.Null(chunk.Delta.Content);
        Assert.Null(chunk.FinishReason);
        Assert.Null(chunk.Error);
        Assert.False(chunk.IsStopped);
    }

    [Fact]
    public void Parse_Content_ReturnsContentDelta()
    {
        var chunk = ChatCompletionStreamParser.Parse(
            """{"choices":[{"index":0,"delta":{"content":"这是答案"},"finish_reason":null}]}""");

        Assert.NotNull(chunk.Delta);
        Assert.Equal("这是答案", chunk.Delta.Content);
        Assert.Null(chunk.Delta.Reasoning);
        Assert.True(chunk.HasDelta);
    }

    [Fact]
    public void Parse_ReasoningAndContentTogether_ReturnsBoth()
    {
        var chunk = ChatCompletionStreamParser.Parse(
            """{"choices":[{"index":0,"delta":{"reasoning_content":"思考","content":"正文"},"finish_reason":null}]}""");

        Assert.NotNull(chunk.Delta);
        Assert.Equal("思考", chunk.Delta.Reasoning);
        Assert.Equal("正文", chunk.Delta.Content);
    }

    [Fact]
    public void Parse_FinishReasonStop_MarksStoppedWithoutDelta()
    {
        var chunk = ChatCompletionStreamParser.Parse(
            """{"choices":[{"index":0,"delta":{},"finish_reason":"stop"}]}""");

        Assert.Null(chunk.Delta);
        Assert.Equal("stop", chunk.FinishReason);
        Assert.True(chunk.IsStopped);
        Assert.Null(chunk.Error);
    }

    [Fact]
    public void Parse_FinishReasonLength_DoesNotMarkStopped()
    {
        var chunk = ChatCompletionStreamParser.Parse(
            """{"choices":[{"index":0,"delta":{},"finish_reason":"length"}]}""");

        Assert.Equal("length", chunk.FinishReason);
        Assert.False(chunk.IsStopped);
        Assert.Null(chunk.Error);
    }

    [Fact]
    public void Parse_FinishReasonErrorWithServerType_ReturnsServerError()
    {
        var chunk = ChatCompletionStreamParser.Parse(
            """{"choices":[{"index":0,"delta":{},"finish_reason":"error"}],"error":{"message":"Internal server error","type":"server_error","code":"internal_error"}}""");

        Assert.NotNull(chunk.Error);
        Assert.Equal(ErrorCodes.ServerError, chunk.Error.ErrorCode);
        Assert.True(chunk.Error.IsRetryable);
    }

    [Fact]
    public void Parse_FinishReasonErrorWithoutErrorObject_ReturnsStreamInterrupted()
    {
        var chunk = ChatCompletionStreamParser.Parse(
            """{"choices":[{"index":0,"delta":{},"finish_reason":"error"}]}""");

        Assert.NotNull(chunk.Error);
        Assert.Equal(ErrorCodes.StreamInterrupted, chunk.Error.ErrorCode);
        Assert.True(chunk.Error.IsRetryable);
    }

    [Fact]
    public void Parse_FinishReasonErrorWithNonServerType_ReturnsStreamInterrupted()
    {
        var chunk = ChatCompletionStreamParser.Parse(
            """{"choices":[{"index":0,"delta":{},"finish_reason":"error"}],"error":{"message":"模型繁忙","type":"overloaded","code":"busy"}}""");

        Assert.NotNull(chunk.Error);
        Assert.Equal(ErrorCodes.StreamInterrupted, chunk.Error.ErrorCode);
        Assert.Contains("模型繁忙", chunk.Error.Message);
    }

    [Fact]
    public void Parse_RootLevelErrorWithoutChoices_ReturnsError()
    {
        var chunk = ChatCompletionStreamParser.Parse(
            """{"error":{"message":"服务端暂时不可用","type":"server_error","code":"internal_error"}}""");

        Assert.NotNull(chunk.Error);
        Assert.Equal(ErrorCodes.ServerError, chunk.Error.ErrorCode);
    }

    [Fact]
    public void Parse_MalformedJson_ReturnsEmptyChunk()
    {
        Assert.Same(ChatChunk.Empty, ChatCompletionStreamParser.Parse("{这不是合法 JSON"));
        Assert.Same(ChatChunk.Empty, ChatCompletionStreamParser.Parse("data: ???"));
    }

    [Fact]
    public void Parse_NonObjectJson_ReturnsEmptyChunk()
    {
        Assert.Same(ChatChunk.Empty, ChatCompletionStreamParser.Parse("[]"));
        Assert.Same(ChatChunk.Empty, ChatCompletionStreamParser.Parse("123"));
    }

    [Fact]
    public void Parse_UnknownFields_AreIgnored()
    {
        var chunk = ChatCompletionStreamParser.Parse(
            """{"id":"x","extra":{"nested":true},"choices":[{"index":0,"logprobs":null,"delta":{"content":"ok","extra_delta":"ignored"},"finish_reason":null,"unknown":1}]}""");

        Assert.NotNull(chunk.Delta);
        Assert.Equal("ok", chunk.Delta.Content);
    }

    [Fact]
    public void Parse_ContentNull_ReturnsEmptyChunk()
    {
        var chunk = ChatCompletionStreamParser.Parse(
            """{"choices":[{"index":0,"delta":{"content":null,"reasoning_content":null},"finish_reason":null}]}""");

        Assert.Null(chunk.Delta);
        Assert.False(chunk.HasDelta);
        Assert.Null(chunk.Error);
    }

    [Fact]
    public void Parse_EmptyChoices_ReturnsEmptyChunk()
    {
        Assert.Same(ChatChunk.Empty, ChatCompletionStreamParser.Parse("""{"choices":[]}"""));
        Assert.Same(ChatChunk.Empty, ChatCompletionStreamParser.Parse("""{"id":"x"}"""));
    }

    [Fact]
    public void Parse_DonePayload_ReturnsEmptyChunk()
    {
        Assert.Same(ChatChunk.Empty, ChatCompletionStreamParser.Parse("[DONE]"));
        Assert.Same(ChatChunk.Empty, ChatCompletionStreamParser.Parse(" [DONE] "));
    }

    [Fact]
    public void Parse_NullOrWhitespace_ReturnsEmptyChunk()
    {
        Assert.Same(ChatChunk.Empty, ChatCompletionStreamParser.Parse(null));
        Assert.Same(ChatChunk.Empty, ChatCompletionStreamParser.Parse(""));
        Assert.Same(ChatChunk.Empty, ChatCompletionStreamParser.Parse("   "));
    }
}
