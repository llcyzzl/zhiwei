namespace Zhiwei.Core.Contracts;

/// <summary>知乎搜索结果条目（只保留 UI 需要的字段）。</summary>
public sealed record ZhihuSearchItem(
    string Title,
    string Url,
    string? Excerpt,
    string? AuthorName);

/// <summary>知乎搜索（知乎内/全网）。</summary>
public interface IZhihuSearchClient
{
    /// <param name="query">搜索词。</param>
    /// <param name="scope">Zhihu=知乎内容，Global=全网。</param>
    Task<IReadOnlyList<ZhihuSearchItem>> SearchAsync(
        string query,
        SearchScope scope,
        CancellationToken cancellationToken);
}

public enum SearchScope
{
    Zhihu = 1,
    Global = 2,
}

/// <summary>直答流式增量。Reasoning 为思考过程（可能为空），Content 为答案正文。</summary>
public sealed record AnswerDelta(string? Reasoning, string? Content);

/// <summary>直答来源引用（回答/文章/答主）。</summary>
public sealed record AnswerSource(
    string Title,
    string Url,
    string? AuthorName,
    string? AnswerExcerpt);

/// <summary>知乎直答：流式正文 + 结束时的来源列表。</summary>
public interface IZhihuAnswerClient
{
    /// <param name="question">用户划词原文。</param>
    /// <param name="model">fast（默认）/ thinking。</param>
    /// <param name="history">追问上下文，按时间正序。</param>
    IAsyncEnumerable<AnswerDelta> StreamAnswerAsync(
        string question,
        AnswerModel model,
        IReadOnlyList<AnswerTurn> history,
        CancellationToken cancellationToken);

    /// <summary>本次直答引用的来源（直答结束后可取）。</summary>
    IReadOnlyList<AnswerSource> LastSources { get; }
}

public enum AnswerModel
{
    Fast = 1,
    Thinking = 2,
}

public sealed record AnswerTurn(bool IsUser, string Text);

/// <summary>翻译结果：标注引擎与是否离线，UI 必须展示。</summary>
public sealed record TranslationResult(
    string Text,
    string Engine,
    bool IsOffline,
    string? Phonetic = null,
    IReadOnlyList<string>? Definitions = null);

public interface ITranslationEngine
{
    /// <param name="text">原文。</param>
    /// <param name="targetLanguage">目标语言，"zh-Hans" / "en"。</param>
    Task<TranslationResult> TranslateAsync(
        string text,
        string targetLanguage,
        CancellationToken cancellationToken);
}

/// <summary>密钥存储：优先 Windows 凭据管理器，绝不写入仓库或日志。</summary>
public interface ISecretStore
{
    Task<string?> GetAsync(string name, CancellationToken cancellationToken);
    Task SetAsync(string name, string value, CancellationToken cancellationToken);
    Task DeleteAsync(string name, CancellationToken cancellationToken);
}
