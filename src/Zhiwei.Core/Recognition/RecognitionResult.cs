using Zhiwei.Core.Contracts;

namespace Zhiwei.Core.Recognition;

/// <summary>
/// 一次识别的完整结果：归一化文本、主动作、可用动作与结构化匹配。
/// 识别器不抛异常；空文本、超长等诊断信息通过 <see cref="ErrorCode"/> 暴露，
/// 诊断码不影响可用动作本身。
/// </summary>
/// <param name="Text">归一化后的选区文本（供动作载荷与后续展示使用）。</param>
/// <param name="PrimaryAction">主动作：存在链接/路径匹配时为其对应动作，否则为 null。</param>
/// <param name="AvailableActions">可用动作，顺序固定：结构化动作（若有）在前，随后 Search、Translate、AskZhihu。</param>
/// <param name="Matches">结构化匹配（链接或路径）；无匹配时为空。</param>
public sealed record RecognitionResult(
    string Text,
    RecognizedAction? PrimaryAction,
    IReadOnlyList<RecognizedAction> AvailableActions,
    IReadOnlyList<RecognitionMatch> Matches)
{
    /// <summary>空结果：无文本、无动作、无匹配。</summary>
    public static RecognitionResult Empty { get; } = new(
        string.Empty,
        null,
        Array.Empty<RecognizedAction>(),
        Array.Empty<RecognitionMatch>());

    /// <summary>
    /// 诊断错误码（<see cref="Zhiwei.Core.ErrorCodes"/>）：空文本为 <c>SELECTION_EMPTY</c>，
    /// 超过长度上限为 <c>SELECTION_TOO_LONG</c>；正常识别为 null。
    /// </summary>
    public string? ErrorCode { get; init; }

    /// <summary>是否存在链接/路径匹配。</summary>
    public bool HasMatches => Matches.Count > 0;

    /// <summary>归一化后的文本是否为空。</summary>
    public bool IsEmpty => Text.Length == 0;
}
