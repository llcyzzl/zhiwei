using System.Globalization;
using System.Text;

namespace Zhiwei.Core.Translation;

/// <summary>
/// <see cref="IDictionaryEngine"/> 的 TSV 实现。文件格式（UTF-8，制表符分隔，可选表头）：
/// <code>
/// word	phonetic	pos	translation	frequency	tags
/// </code>
/// 说明：
/// <list type="bullet">
/// <item>word / translation 必填；phonetic、pos 可为空；frequency 为词频排名（整数，0=未知，越小越常用）；tags 以逗号分隔（也兼容分号/空格）。</item>
/// <item>加载时整文件读入内存并建立字典索引 + 排序键数组；精确查询 O(1)，前缀查询 O(log n + k)。</item>
/// <item>首次查询触发懒加载；加载失败会记录到 <see cref="LoadError"/> 并保持 Failed 状态，不自动重试。</item>
/// <item>词典数据不随源码仓库分发，体积约 3MB；生成方式见 tools/EcdictImport。</item>
/// </list>
/// </summary>
public sealed class DictionaryEngine : IDictionaryEngine
{
    /// <summary>标签分隔符：逗号为主，兼容分号与空白。</summary>
    private static readonly char[] TagSeparators = [' ', '\t', ',', ';', '|'];

    private readonly object _loadGate = new();
    private readonly Dictionary<string, DictionaryEntry> _byWord = new(StringComparer.OrdinalIgnoreCase);

    private volatile DictionaryLoadState _state = DictionaryLoadState.NotLoaded;
    private volatile string? _loadError;
    private string[] _sortedWords = [];
    private int _entryCount;
    private int _skippedLineCount;

    /// <summary>创建词典引擎（不会立即读文件，首次查询时懒加载）。</summary>
    /// <param name="tsvPath">TSV 数据文件路径。</param>
    /// <exception cref="ArgumentException">路径为空或只含空白。</exception>
    public DictionaryEngine(string tsvPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tsvPath);
        SourcePath = Path.GetFullPath(tsvPath);
    }

    /// <inheritdoc />
    public string SourcePath { get; }

    /// <inheritdoc />
    public DictionaryLoadState State => _state;

    /// <inheritdoc />
    public int EntryCount => _entryCount;

    /// <inheritdoc />
    public int SkippedLineCount => _skippedLineCount;

    /// <inheritdoc />
    public string? LoadError => _loadError;

    /// <inheritdoc />
    public Task EnsureLoadedAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_state is DictionaryLoadState.Loaded or DictionaryLoadState.Failed)
        {
            return Task.CompletedTask;
        }

        return Task.Run(
            () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                EnsureLoaded();
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public DictionaryEntry? Lookup(string word)
    {
        EnsureLoaded();

        if (string.IsNullOrWhiteSpace(word))
        {
            return null;
        }

        return _byWord.TryGetValue(Normalize(word), out var entry) ? entry : null;
    }

    /// <inheritdoc />
    public IReadOnlyList<DictionaryEntry> LookupPrefix(string prefix, int limit)
    {
        EnsureLoaded();

        if (limit <= 0 || _sortedWords.Length == 0 || string.IsNullOrWhiteSpace(prefix))
        {
            return Array.Empty<DictionaryEntry>();
        }

        var normalizedPrefix = Normalize(prefix);
        if (normalizedPrefix.Length == 0)
        {
            return Array.Empty<DictionaryEntry>();
        }

        var matches = new List<DictionaryEntry>();
        for (var i = FindFirstPrefixIndex(normalizedPrefix); i < _sortedWords.Length; i++)
        {
            var candidate = _sortedWords[i];
            if (!candidate.StartsWith(normalizedPrefix, StringComparison.Ordinal))
            {
                break;
            }

            matches.Add(_byWord[candidate]);
        }

        if (matches.Count == 0)
        {
            return Array.Empty<DictionaryEntry>();
        }

        // 全量排序后再截断，保证 limit 返回的是「最常见的 N 个」而不是「字典序前 N 个」。
        matches.Sort(CompareByFrequencyThenWord);
        return matches.Count <= limit ? matches : matches.GetRange(0, limit).ToArray();
    }

    /// <summary>单词归一化：去首尾空格 + 小写（中文不受影响）。</summary>
    internal static string Normalize(string word) => word.Trim().ToLowerInvariant();

    /// <summary>幂等加载。并发调用时只有一个线程真正读文件，其余线程等待后复用结果。</summary>
    private void EnsureLoaded()
    {
        if (_state is DictionaryLoadState.Loaded or DictionaryLoadState.Failed)
        {
            return;
        }

        lock (_loadGate)
        {
            if (_state is DictionaryLoadState.Loaded or DictionaryLoadState.Failed)
            {
                return;
            }

            _state = DictionaryLoadState.Loading;
            try
            {
                LoadCore();
                _state = DictionaryLoadState.Loaded;
            }
            catch (Exception ex) when (ex is IOException
                                           or UnauthorizedAccessException
                                           or System.Security.SecurityException
                                           or ArgumentException
                                           or NotSupportedException
                                           or DecoderFallbackException)
            {
                _loadError = $"无法加载离线词典 {SourcePath}：{ex.Message}";
                _state = DictionaryLoadState.Failed;
            }
        }
    }

    /// <summary>读取整个 TSV，建立内存索引。调用方需持有 <see cref="_loadGate"/>。</summary>
    private void LoadCore()
    {
        using var reader = new StreamReader(
            SourcePath,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            detectEncodingFromByteOrderMarks: true);

        var lineNumber = 0;
        var skipped = 0;
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            lineNumber++;
            if (line.Length == 0 || string.IsNullOrWhiteSpace(line))
            {
                continue; // 空行直接忽略，不计入非法行。
            }

            if (lineNumber == 1 && IsHeaderRow(line))
            {
                continue;
            }

            var fields = line.Split('\t');
            if (fields.Length < 4)
            {
                skipped++;
                continue;
            }

            var word = fields[0].Trim();
            var translation = fields[3].Trim();
            if (word.Length == 0 || translation.Length == 0)
            {
                skipped++;
                continue;
            }

            var phonetic = NullIfWhiteSpace(fields[1]);
            var partOfSpeech = NullIfWhiteSpace(fields[2]);
            var frequencyRank = fields.Length > 4 ? ParseFrequencyRank(fields[4]) : 0;
            IReadOnlyList<string> tags = fields.Length > 5 ? ParseTags(fields[5]) : Array.Empty<string>();

            var entry = new DictionaryEntry(word, phonetic, partOfSpeech, translation, frequencyRank, tags);
            // 同名（忽略大小写）词条保留文件中的第一条；输出工具已做去重。
            _byWord.TryAdd(Normalize(word), entry);
        }

        _sortedWords = new string[_byWord.Count];
        _byWord.Keys.CopyTo(_sortedWords, 0);
        Array.Sort(_sortedWords, StringComparer.Ordinal);

        _entryCount = _byWord.Count;
        _skippedLineCount = skipped;
    }

    /// <summary>判断首行是否为工具输出的表头（兼容常见表头写法）。</summary>
    private static bool IsHeaderRow(string line)
    {
        var fields = line.Split('\t');
        return fields.Length >= 2
               && fields[0].Trim().Equals("word", StringComparison.OrdinalIgnoreCase)
               && fields[1].Trim().Equals("phonetic", StringComparison.OrdinalIgnoreCase);
    }

    private static int ParseFrequencyRank(string field)
    {
        return int.TryParse(field.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var rank) && rank > 0
            ? rank
            : 0;
    }

    private static IReadOnlyList<string> ParseTags(string field)
    {
        if (string.IsNullOrWhiteSpace(field))
        {
            return Array.Empty<string>();
        }

        var parts = field.Split(TagSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return Array.Empty<string>();
        }

        var tags = new List<string>(parts.Length);
        foreach (var part in parts)
        {
            if (!tags.Contains(part, StringComparer.OrdinalIgnoreCase))
            {
                tags.Add(part);
            }
        }

        return tags;
    }

    private static string? NullIfWhiteSpace(string field) => string.IsNullOrWhiteSpace(field) ? null : field.Trim();

    /// <summary>在已排序的归一化词键中找第一个前缀匹配位置（lower bound）。</summary>
    private int FindFirstPrefixIndex(string normalizedPrefix)
    {
        var low = 0;
        var high = _sortedWords.Length;
        while (low < high)
        {
            var mid = low + ((high - low) / 2);
            // 词键均已归一化为小写，用序数比较即可让所有前缀匹配连续分布。
            if (string.CompareOrdinal(_sortedWords[mid], normalizedPrefix) < 0)
            {
                low = mid + 1;
            }
            else
            {
                high = mid;
            }
        }

        return low;
    }

    /// <summary>前缀推荐排序：词频排名升序（未知排最后），同频按字母序（忽略大小写后序数兜底）。</summary>
    private static int CompareByFrequencyThenWord(DictionaryEntry left, DictionaryEntry right)
    {
        var leftRank = left.FrequencyRank > 0 ? left.FrequencyRank : int.MaxValue;
        var rightRank = right.FrequencyRank > 0 ? right.FrequencyRank : int.MaxValue;
        var byRank = leftRank.CompareTo(rightRank);
        if (byRank != 0)
        {
            return byRank;
        }

        var byWord = string.Compare(left.Word, right.Word, StringComparison.OrdinalIgnoreCase);
        return byWord != 0 ? byWord : string.CompareOrdinal(left.Word, right.Word);
    }
}
