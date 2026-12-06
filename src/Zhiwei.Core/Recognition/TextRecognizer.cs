using Zhiwei.Core.Contracts;

namespace Zhiwei.Core.Recognition;

/// <summary>
/// 默认动作规划器：纯逻辑、可单测，不依赖 WPF/剪贴板。
/// <para>规划规则：</para>
/// <list type="number">
/// <item>先归一化（Trim、去首尾不可见字符）；空文本不产生任何动作。</item>
/// <item>归一化文本超过 400 字符时不做链接/路径识别；多行文本同样不做
/// （参见 <see cref="RecognitionOptions.MaxStructuredTextLength"/>）。</item>
/// <item>链接优先于路径，一个选区最多产生一个结构化匹配；存在匹配时它同时是
/// <see cref="RecognitionResult.PrimaryAction"/>（<c>OpenLink</c> 或 <c>OpenPath</c>）。</item>
/// <item>非空文本始终有 Search / Translate / AskZhihu 三个通用动作，顺序固定。</item>
/// </list>
/// </summary>
public sealed class TextRecognizer : IRecognitionEngine, IRecognizer
{
    private readonly int _maxStructuredTextLength;

    /// <summary>用默认配置创建识别器（400 字符上限）。</summary>
    public TextRecognizer()
        : this(null)
    {
    }

    /// <summary>用自定义配置创建识别器。</summary>
    /// <param name="options">识别配置；null 时使用 <see cref="RecognitionOptions.Default"/>。</param>
    public TextRecognizer(RecognitionOptions? options)
    {
        var configured = options?.MaxStructuredTextLength
                         ?? RecognitionOptions.Default.MaxStructuredTextLength;
        _maxStructuredTextLength = configured > 0
            ? configured
            : RecognitionOptions.Default.MaxStructuredTextLength;
    }

    /// <summary>默认实例（400 字符上限）。</summary>
    public static TextRecognizer Default { get; } = new();

    /// <inheritdoc/>
    public RecognitionResult Recognize(string? text)
    {
        var normalized = TextNormalizer.Normalize(text);
        if (normalized.IsEmpty)
        {
            return RecognitionResult.Empty with { ErrorCode = ErrorCodes.SelectionEmpty };
        }

        var matches = new List<RecognitionMatch>(capacity: 1);
        var actions = new List<RecognizedAction>(capacity: 4);
        string? errorCode = null;

        if (normalized.Length > _maxStructuredTextLength)
        {
            errorCode = ErrorCodes.SelectionTooLong;
        }
        else if (!normalized.IsMultiLine)
        {
            if (LinkRecognizer.TryRecognize(normalized.Text, out var link))
            {
                matches.Add(link);
                actions.Add(new RecognizedAction(ActionKind.OpenLink, link.Payload));
            }
            else if (PathRecognizer.TryRecognize(normalized.Text, out var path))
            {
                matches.Add(path);
                actions.Add(new RecognizedAction(ActionKind.OpenPath, path.Payload));
            }
        }

        actions.Add(new RecognizedAction(ActionKind.Search, normalized.Text));
        actions.Add(new RecognizedAction(ActionKind.Translate, normalized.Text));
        actions.Add(new RecognizedAction(ActionKind.AskZhihu, normalized.Text));

        var primaryAction = matches.Count > 0 ? actions[0] : null;
        return new RecognitionResult(normalized.Text, primaryAction, actions, matches)
        {
            ErrorCode = errorCode,
        };
    }

    /// <summary>
    /// Contracts 适配：返回动作列表（供 App/浮条直接消费）。
    /// 入参为 null 或空白时返回空列表，不抛异常。
    /// </summary>
    /// <param name="selection">选区快照。</param>
    /// <returns>可用动作；空文本为空列表。</returns>
    public IReadOnlyList<RecognizedAction> Recognize(SelectionSnapshot selection)
    {
        if (selection is null)
        {
            return Array.Empty<RecognizedAction>();
        }

        return Recognize(selection.Text).AvailableActions;
    }
}
