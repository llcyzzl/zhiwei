using System.Text.Json;
using Zhiwei.Core.Contracts;

namespace Zhiwei.Core.Zhihu;

/// <summary>
/// 一条直答流式 chunk 的解析结果：
/// <see cref="Delta"/> 非空表示有新增正文/思考内容；<see cref="FinishReason"/> 为 <c>stop</c> 表示完成；
/// <see cref="Error"/> 非空表示服务端在流中报告失败（调用方应终止枚举并抛出该异常）。
/// </summary>
/// <param name="Delta">正文/思考增量；无内容时为 <see langword="null"/>。</param>
/// <param name="FinishReason">结束原因（<c>stop</c>、<c>error</c> 等）；无则为 <see langword="null"/>。</param>
/// <param name="Error">流中错误；正常 chunk 为 <see langword="null"/>。</param>
public sealed record ChatChunk(AnswerDelta? Delta, string? FinishReason, ZhihuApiException? Error)
{
    /// <summary>空 chunk：坏 JSON、空 choices、纯结束标记等一律表示为空结果。</summary>
    public static ChatChunk Empty { get; } = new(null, null, null);

    /// <summary>是否有可展示的增量内容。</summary>
    public bool HasDelta => Delta is not null;

    /// <summary>是否为正常完成的结束 chunk。</summary>
    public bool IsStopped => string.Equals(FinishReason, "stop", StringComparison.Ordinal);
}

/// <summary>
/// 知乎直答（OpenAI 风格 chat.completion.chunk）流式 chunk 解析器。
/// 只解析单条 SSE data 载荷，不做 IO，便于单测；坏 JSON、未知字段、空 choices 一律容错为 <see cref="ChatChunk.Empty"/>。
/// </summary>
public static class ChatCompletionStreamParser
{
    /// <summary>SSE 流的结束标记载荷。</summary>
    public const string DonePayload = "[DONE]";

    private const string StopFinishReason = "stop";
    private const string ErrorFinishReason = "error";

    /// <summary>解析一个 data 载荷。</summary>
    /// <param name="data">SSE 事件中 <c>data:</c> 后面的字符串（多行已用 <c>\n</c> 拼接）。</param>
    /// <returns>解析结果；任何无法识别的输入都返回 <see cref="ChatChunk.Empty"/>。</returns>
    public static ChatChunk Parse(string? data)
    {
        if (string.IsNullOrWhiteSpace(data))
        {
            return ChatChunk.Empty;
        }

        var payload = data.Trim();
        if (string.Equals(payload, DonePayload, StringComparison.Ordinal))
        {
            return ChatChunk.Empty;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(payload);
        }
        catch (JsonException)
        {
            return ChatChunk.Empty;
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return ChatChunk.Empty;
            }

            var hasChoices = root.TryGetProperty("choices", out var choices)
                && choices.ValueKind == JsonValueKind.Array
                && choices.GetArrayLength() > 0;

            if (!hasChoices)
            {
                // 少数错误响应只有根级 error 而没有 choices，同样按流错误处理。
                return TryReadStreamError(root, out var rootError)
                    ? new ChatChunk(null, null, rootError)
                    : ChatChunk.Empty;
            }

            var choice = choices[0];
            if (choice.ValueKind != JsonValueKind.Object)
            {
                return ChatChunk.Empty;
            }

            var finishReason = ZhihuJson.ReadString(choice, "finish_reason");
            var delta = ParseDelta(choice);

            if (string.Equals(finishReason, ErrorFinishReason, StringComparison.Ordinal))
            {
                var error = TryReadStreamError(root, out var streamError)
                    ? streamError
                    : ZhihuApiException.StreamInterrupted("服务端返回 finish_reason=error。");
                return new ChatChunk(null, finishReason, error);
            }

            return new ChatChunk(delta, finishReason, null);
        }
    }

    /// <summary>解析 choices[0].delta；只保留非空的 reasoning_content / content。</summary>
    private static AnswerDelta? ParseDelta(JsonElement choice)
    {
        if (!choice.TryGetProperty("delta", out var deltaElement) || deltaElement.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var reasoning = ZhihuJson.ReadString(deltaElement, "reasoning_content");
        var content = ZhihuJson.ReadString(deltaElement, "content");
        if (string.IsNullOrEmpty(reasoning) && string.IsNullOrEmpty(content))
        {
            return null;
        }

        return new AnswerDelta(
            string.IsNullOrEmpty(reasoning) ? null : reasoning,
            string.IsNullOrEmpty(content) ? null : content);
    }

    /// <summary>读取根级 error 对象并映射为异常；type/code 表明服务端内部错误时映射为 ServerError。</summary>
    private static bool TryReadStreamError(JsonElement root, out ZhihuApiException error)
    {
        error = null!;
        if (!root.TryGetProperty("error", out var errorElement) || errorElement.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        var message = ZhihuJson.ReadString(errorElement, "message");
        var type = ZhihuJson.ReadString(errorElement, "type");
        var code = ZhihuJson.ReadString(errorElement, "code");
        var detail = FirstNonEmpty(message, code, type);
        error = IsServerSideError(type, code)
            ? ZhihuApiException.ServerError(detail)
            : ZhihuApiException.StreamInterrupted(detail);
        return true;
    }

    /// <summary>判断错误类型是否属于服务端内部错误（可映射为 SERVER_ERROR 以便 UI 提示稍后重试）。</summary>
    private static bool IsServerSideError(string? type, string? code)
    {
        return ContainsIgnoreCase(type, "server")
            || ContainsIgnoreCase(type, "internal")
            || ContainsIgnoreCase(code, "server")
            || ContainsIgnoreCase(code, "internal");
    }

    private static bool ContainsIgnoreCase(string? value, string token)
        => value?.Contains(token, StringComparison.OrdinalIgnoreCase) == true;

    private static string? FirstNonEmpty(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        return null;
    }
}
