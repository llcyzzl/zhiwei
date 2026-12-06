using System.Globalization;
using System.Text;

namespace Zhiwei.Tools.EcdictImport;

/// <summary>ECDICT 表头到列下标的映射（按列名取，兼容列顺序变化与缺列）。</summary>
internal sealed class CsvColumns
{
    private readonly Dictionary<string, int> _indexes;

    private CsvColumns(Dictionary<string, int> indexes)
    {
        _indexes = indexes;
    }

    /// <summary>根据表头建立映射。缺少 word（或 translation/definition 都没有）时抛异常。</summary>
    internal static CsvColumns Create(IReadOnlyList<string> header)
    {
        var indexes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < header.Count; i++)
        {
            var name = header[i].Trim().TrimStart('\uFEFF');
            if (name.Length > 0)
            {
                indexes.TryAdd(name, i);
            }
        }

        if (!indexes.ContainsKey("word"))
        {
            throw new InvalidDataException("输入 CSV 表头缺少 word 列，无法解析 ECDICT。");
        }

        if (!indexes.ContainsKey("translation") && !indexes.ContainsKey("definition"))
        {
            throw new InvalidDataException("输入 CSV 表头缺少 translation/definition 列，无法生成词典。");
        }

        return new CsvColumns(indexes);
    }

    /// <summary>取某列的值；缺列或行尾缺字段时返回空串。</summary>
    internal string Get(IReadOnlyList<string> record, string column)
    {
        return _indexes.TryGetValue(column, out var index) && index < record.Count
            ? record[index]
            : string.Empty;
    }
}

/// <summary>待写入 TSV 的精简词条。</summary>
internal sealed record DictionaryEntryDraft(
    string Word,
    string Phonetic,
    string PartOfSpeech,
    string Translation,
    int FrequencyRank,
    string Tags,
    int Score);

/// <summary>
/// ECDICT 行 → 精简词条：筛选、清洗与相关度打分。纯静态、无外部依赖，便于直接读代码核规则。
/// </summary>
internal static class EcdictFilter
{
    /// <summary>默认输出上限（目标约 2.7 万条，参考 docs/01 §6 的 3MB 词表）。</summary>
    internal const int DefaultLimit = 27_000;

    /// <summary>BNC/COCA 词频排名阈值：排名 ≤ 该值视为「靠前」的常用词。</summary>
    internal const int CommonRankThreshold = 10_000;

    /// <summary>筛选用标签（ECDICT tag 列，小写）。</summary>
    private static readonly string[] TargetTags = ["zk", "gk", "cet4", "cet6", "ky", "toefl", "ielts"];

    /// <summary>标签相关度权重：越基础的考试词优先级越高。</summary>
    private static readonly Dictionary<string, int> TagScores = new(StringComparer.OrdinalIgnoreCase)
    {
        ["zk"] = 60,
        ["gk"] = 50,
        ["cet4"] = 40,
        ["cet6"] = 35,
        ["ky"] = 35,
        ["toefl"] = 25,
        ["ielts"] = 25,
    };

    private static readonly char[] TagSeparators = [' ', '\t', ',', ';', '|'];

    /// <summary>
    /// 把一条 ECDICT CSV 记录转为精简词条；不满足筛选规则或数据无效时返回 null。
    /// 规则：collins&gt;0 或 oxford&gt;0，或 tag 命中目标标签，或 bnc/frq 排名 ≤ <see cref="CommonRankThreshold"/>。
    /// </summary>
    internal static DictionaryEntryDraft? TryCreate(IReadOnlyList<string> record, CsvColumns columns)
    {
        var word = Sanitize(columns.Get(record, "word"));
        if (word.Length == 0)
        {
            return null;
        }

        var translation = CleanMultiline(columns.Get(record, "translation"));
        if (translation.Length == 0)
        {
            translation = CleanMultiline(columns.Get(record, "definition"));
        }

        if (translation.Length == 0)
        {
            return null;
        }

        var collins = ParseInt(columns.Get(record, "collins"));
        var oxford = ParseInt(columns.Get(record, "oxford"));
        var bnc = ParseInt(columns.Get(record, "bnc"));
        var frq = ParseInt(columns.Get(record, "frq"));
        var tags = NormalizeTags(columns.Get(record, "tag"));

        var bestRank = BestRank(bnc, frq);
        var qualified = collins > 0
                        || oxford > 0
                        || HasTargetTag(tags)
                        || (bnc > 0 && bnc <= CommonRankThreshold)
                        || (frq > 0 && frq <= CommonRankThreshold);
        if (!qualified)
        {
            return null;
        }

        return new DictionaryEntryDraft(
            Word: word,
            Phonetic: Sanitize(columns.Get(record, "phonetic")),
            PartOfSpeech: Sanitize(columns.Get(record, "pos")),
            Translation: translation,
            FrequencyRank: bestRank,
            Tags: tags,
            Score: ComputeScore(collins, oxford, tags, bestRank));
    }

    /// <summary>相关度 = 柯林斯星级 + 牛津核心 + 考试标签权重 + 词频排名加分，用于 --limit 截断时保留更常用的词。</summary>
    private static int ComputeScore(int collins, int oxford, string tags, int bestRank)
    {
        var score = collins * 100 + oxford * 50;
        foreach (var tag in tags.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            score += TagScores.GetValueOrDefault(tag, 0);
        }

        if (bestRank > 0 && bestRank <= CommonRankThreshold)
        {
            score += (CommonRankThreshold - bestRank) / 1000;
        }

        return score;
    }

    private static bool HasTargetTag(string normalizedTags)
    {
        if (normalizedTags.Length == 0)
        {
            return false;
        }

        foreach (var tag in normalizedTags.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            if (Array.Exists(TargetTags, target => string.Equals(target, tag, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    private static int BestRank(int bnc, int frq)
    {
        if (bnc > 0 && frq > 0)
        {
            return Math.Min(bnc, frq);
        }

        return bnc > 0 ? bnc : frq;
    }

    /// <summary>tag 列（"zk gk cet4"）规范化为逗号分隔并去重，保持原顺序。</summary>
    private static string NormalizeTags(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var parts = raw.Split(TagSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var tags = new List<string>(parts.Length);
        foreach (var part in parts)
        {
            var normalized = part.ToLowerInvariant();
            if (!tags.Contains(normalized, StringComparer.Ordinal))
            {
                tags.Add(normalized);
            }
        }

        return string.Join(',', tags);
    }

    private static int ParseInt(string raw)
    {
        return int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : 0;
    }

    /// <summary>单行字段清洗：去制表符/换行、压缩连续空白、去首尾空格，保证不破坏 TSV 结构。</summary>
    private static string Sanitize(string raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(raw.Length);
        var lastWasSpace = false;
        foreach (var ch in raw)
        {
            if (ch is '\t' or '\r' or '\n')
            {
                if (!lastWasSpace)
                {
                    builder.Append(' ');
                    lastWasSpace = true;
                }
            }
            else
            {
                builder.Append(ch);
                lastWasSpace = ch == ' ';
            }
        }

        return builder.ToString().Trim();
    }

    /// <summary>多义项释义清洗：换行（含字面量 \n）转 "; "，再压缩空白。</summary>
    private static string CleanMultiline(string raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return string.Empty;
        }

        var replaced = raw
            .Replace("\\r", " ", StringComparison.Ordinal)
            .Replace("\\n", "; ", StringComparison.Ordinal)
            .Replace("\r\n", "; ", StringComparison.Ordinal)
            .Replace('\r', ' ')
            .Replace('\n', ';');
        return Sanitize(replaced);
    }
}
