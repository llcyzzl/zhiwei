namespace Zhiwei.Core.Translation;

/// <summary>词典加载状态。词典采用懒加载：首次查询时才读入 TSV 并建索引。</summary>
public enum DictionaryLoadState
{
    /// <summary>尚未触发加载。</summary>
    NotLoaded = 0,

    /// <summary>正在加载（同一时刻只会有一个线程执行加载）。</summary>
    Loading = 1,

    /// <summary>加载完成。空文件也会进入该状态，此时 <see cref="IDictionaryEngine.EntryCount"/> 为 0。</summary>
    Loaded = 2,

    /// <summary>加载失败（文件不存在、无权限、编码错误等），原因见 <see cref="IDictionaryEngine.LoadError"/>。</summary>
    Failed = 3,
}

/// <summary>
/// 词典词条（精简数据，不随仓库分发；由 tools/EcdictImport 从 ECDICT 生成）。
/// 除 <see cref="Word"/>、<see cref="Translation"/> 外，字段缺失时分别为 null / 0 / 空集合。
/// </summary>
/// <param name="Word">词条原文（保留 TSV 中的大小写与写法）。</param>
/// <param name="Phonetic">音标，可为 null。</param>
/// <param name="PartOfSpeech">词性/词性串，可为 null。</param>
/// <param name="Translation">释义（中英混合，多个义项以 "; " 分隔），必填。</param>
/// <param name="FrequencyRank">词频排名，越小越常用；0 表示未知（前缀推荐排序时排最后）。</param>
/// <param name="Tags">标签（如 cet4、cet6、ielts），来自 ECDICT 的 tag 列。</param>
public sealed record DictionaryEntry(
    string Word,
    string? Phonetic,
    string? PartOfSpeech,
    string Translation,
    int FrequencyRank,
    IReadOnlyList<string> Tags);

/// <summary>
/// 离线词典引擎：从 UTF-8 TSV 懒加载并建立内存索引，提供单词精确查询与前缀推荐。
/// 特征：无第三方依赖、线程安全、单词归一化（去首尾空格 + 小写 + 忽略大小写匹配）。
/// </summary>
public interface IDictionaryEngine
{
    /// <summary>TSV 数据文件的绝对路径。</summary>
    string SourcePath { get; }

    /// <summary>当前加载状态。</summary>
    DictionaryLoadState State { get; }

    /// <summary>已加载的有效词条数；未加载完成时为 0。</summary>
    int EntryCount { get; }

    /// <summary>加载时跳过的非法行数（空行不计入；列数不足、单词/释义为空的坏行计入）。</summary>
    int SkippedLineCount { get; }

    /// <summary>加载失败原因；未失败时为 null。</summary>
    string? LoadError { get; }

    /// <summary>
    /// 确保词典已加载（幂等；失败后不会自动重试）。UI 可在后台线程提前调用以隐藏首次查询延迟。
    /// </summary>
    /// <param name="cancellationToken">取消令牌；取消不会改变已完成的加载状态。</param>
    Task EnsureLoadedAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 精确查词（忽略大小写、忽略首尾空格）。空输入返回 null；词条不存在返回 null。
    /// 首次调用会触发懒加载。
    /// </summary>
    /// <param name="word">待查单词或短语。</param>
    DictionaryEntry? Lookup(string word);

    /// <summary>
    /// 前缀推荐：返回以 <paramref name="prefix"/> 开头的词条，按词频排名升序（未知排最后）、再按字母序。
    /// 前缀为空、limit 小于等于 0 时返回空列表；首次调用会触发懒加载。
    /// </summary>
    /// <param name="prefix">前缀（忽略大小写、忽略首尾空格）。</param>
    /// <param name="limit">最多返回条数。</param>
    IReadOnlyList<DictionaryEntry> LookupPrefix(string prefix, int limit);
}
