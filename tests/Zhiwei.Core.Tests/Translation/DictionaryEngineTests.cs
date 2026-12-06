using System.Text;
using Zhiwei.Core.Translation;

namespace Zhiwei.Core.Tests.Translation;

/// <summary>
/// <see cref="DictionaryEngine"/> 单元测试。全部使用临时 TSV 夹具（约 14 条中英词条），
/// 不依赖真实 ECDICT 数据，可在 CI 与无网络环境运行。
/// </summary>
public sealed class DictionaryEngineTests
{
    /// <summary>14 条词条（含中英文、大小写混排、0 词频、多标签），用于覆盖核心查询路径。</summary>
    private const string DefaultTsv =
        "word\tphonetic\tpos\ttranslation\tfrequency\ttags\n" +
        "serendipity\t/ˌserənˈdɪpəti/\tn.\t意外发现珍奇事物的本领；机缘巧合\t5000\tcet6\n" +
        "hello\t/həˈləʊ/\tint.\t你好；喂\t1200\tzk,gk\n" +
        "world\t/wɜːld/\tn.\t世界\t800\tgk,cet4\n" +
        "apple\t/ˈæpl/\tn.\t苹果\t2000\tcet4\n" +
        "application\t/ˌæplɪˈkeɪʃn/\tn.\t申请；应用程序\t1500\tcet4,cet6\n" +
        "appetite\t/ˈæpɪtaɪt/\tn.\t食欲；欲望\t6000\tcet6\n" +
        "知微\tzhī wēi\t专名\t知微（应用名）；见微知著\t0\t\n" +
        "词典\tcí diǎn\tn.\t词典；字典\t0\tcet4\n" +
        "中国\tzhōng guó\t专名\t中国\t0\t\n" +
        "你好\tnǐ hǎo\t短语\t你好；您好\t0\tgk\n" +
        "中文词条\tzhōng wén cí tiáo\tn.\t中文词条（测试用）\t0\t\n" +
        "zebra\t/ˈziːbrə/\tn.\t斑马\t9000\tielts\n" +
        "zeta\t/ˈziːtə/\tn.\t希腊字母 ζ\t0\ttoefl\n" +
        "Zero\t/ˈzɪərəʊ/\tnum.\t零\t3000\tzk\n";

    private const int DefaultEntryCount = 14;

    [Fact]
    public void Lookup_ExactEnglishWord_ReturnsEntry()
    {
        using var file = new TempDictionaryFile(DefaultTsv);
        var engine = new DictionaryEngine(file.FilePath);

        var entry = engine.Lookup("serendipity");

        Assert.NotNull(entry);
        Assert.Equal("serendipity", entry.Word);
        Assert.Equal("/ˌserənˈdɪpəti/", entry.Phonetic);
        Assert.Equal("n.", entry.PartOfSpeech);
        Assert.Contains("机缘巧合", entry.Translation);
        Assert.Equal(5000, entry.FrequencyRank);
        Assert.Contains("cet6", entry.Tags);
    }

    [Fact]
    public void Lookup_ChineseWord_ReturnsEntry()
    {
        using var file = new TempDictionaryFile(DefaultTsv);
        var engine = new DictionaryEngine(file.FilePath);

        var entry = engine.Lookup("词典");

        Assert.NotNull(entry);
        Assert.Equal("词典", entry.Word);
        Assert.Contains("字典", entry.Translation);
    }

    [Fact]
    public void Lookup_IsCaseInsensitive_AndPreservesEntryOriginalCase()
    {
        using var file = new TempDictionaryFile(DefaultTsv);
        var engine = new DictionaryEngine(file.FilePath);

        var upper = engine.Lookup("SERENDIPITY");
        var mixed = engine.Lookup("zErO");

        Assert.NotNull(upper);
        Assert.NotNull(mixed);
        Assert.Equal("serendipity", upper.Word);
        Assert.Equal("Zero", mixed.Word); // 返回词条原文，而不是查询串
        Assert.Equal("零", mixed.Translation);
    }

    [Fact]
    public void Lookup_TrimsSurroundingWhitespace()
    {
        using var file = new TempDictionaryFile(DefaultTsv);
        var engine = new DictionaryEngine(file.FilePath);

        var entry = engine.Lookup("  hello\t");

        Assert.NotNull(entry);
        Assert.Equal("hello", entry.Word);
    }

    [Fact]
    public void Lookup_UnknownWord_ReturnsNull()
    {
        using var file = new TempDictionaryFile(DefaultTsv);
        var engine = new DictionaryEngine(file.FilePath);

        Assert.Null(engine.Lookup("notaword"));
        Assert.Null(engine.Lookup("不存在的词"));
    }

    [Fact]
    public void Lookup_EmptyOrWhitespace_ReturnsNull()
    {
        using var file = new TempDictionaryFile(DefaultTsv);
        var engine = new DictionaryEngine(file.FilePath);

        Assert.Null(engine.Lookup(string.Empty));
        Assert.Null(engine.Lookup("   "));
    }

    [Fact]
    public void Load_IsLazy_AndTransitionsToLoaded()
    {
        using var file = new TempDictionaryFile(DefaultTsv);
        var engine = new DictionaryEngine(file.FilePath);

        Assert.Equal(DictionaryLoadState.NotLoaded, engine.State);
        Assert.Equal(0, engine.EntryCount);

        var entry = engine.Lookup("world");

        Assert.NotNull(entry);
        Assert.Equal(DictionaryLoadState.Loaded, engine.State);
        Assert.Equal(DefaultEntryCount, engine.EntryCount);
        Assert.Equal(0, engine.SkippedLineCount);
        Assert.Null(engine.LoadError);
    }

    [Fact]
    public async Task EnsureLoadedAsync_LoadsDictionaryWithoutLookup()
    {
        using var file = new TempDictionaryFile(DefaultTsv);
        var engine = new DictionaryEngine(file.FilePath);

        await engine.EnsureLoadedAsync();

        Assert.Equal(DictionaryLoadState.Loaded, engine.State);
        Assert.Equal(DefaultEntryCount, engine.EntryCount);
    }

    [Fact]
    public void LookupPrefix_ReturnsMatchesOrderedByFrequencyThenWord()
    {
        using var file = new TempDictionaryFile(DefaultTsv);
        var engine = new DictionaryEngine(file.FilePath);

        var results = engine.LookupPrefix("app", 10);

        Assert.Equal(
            new[] { "application", "apple", "appetite" },
            results.Select(entry => entry.Word).ToArray());
    }

    [Fact]
    public void LookupPrefix_IsCaseInsensitive()
    {
        using var file = new TempDictionaryFile(DefaultTsv);
        var engine = new DictionaryEngine(file.FilePath);

        var results = engine.LookupPrefix("APP", 10);

        Assert.Equal(3, results.Count);
    }

    [Fact]
    public void LookupPrefix_TruncatesAfterSortingByFrequency()
    {
        using var file = new TempDictionaryFile(DefaultTsv);
        var engine = new DictionaryEngine(file.FilePath);

        // 字典序首项是 apple，但词频最高的是 application：limit=1 必须返回 application。
        var results = engine.LookupPrefix("app", 1);

        var entry = Assert.Single(results);
        Assert.Equal("application", entry.Word);
    }

    [Fact]
    public void LookupPrefix_ChinesePrefix_ReturnsChineseEntries()
    {
        using var file = new TempDictionaryFile(DefaultTsv);
        var engine = new DictionaryEngine(file.FilePath);

        var results = engine.LookupPrefix("中", 10);

        Assert.Equal(
            new[] { "中国", "中文词条" },
            results.Select(entry => entry.Word).ToArray());
    }

    [Fact]
    public void LookupPrefix_MissingPrefix_ReturnsEmpty()
    {
        using var file = new TempDictionaryFile(DefaultTsv);
        var engine = new DictionaryEngine(file.FilePath);

        Assert.Empty(engine.LookupPrefix("xyz", 10));
    }

    [Fact]
    public void LookupPrefix_EmptyPrefixOrNonPositiveLimit_ReturnsEmpty()
    {
        using var file = new TempDictionaryFile(DefaultTsv);
        var engine = new DictionaryEngine(file.FilePath);

        Assert.Empty(engine.LookupPrefix(string.Empty, 10));
        Assert.Empty(engine.LookupPrefix("   ", 10));
        Assert.Empty(engine.LookupPrefix("app", 0));
        Assert.Empty(engine.LookupPrefix("app", -1));
    }

    [Fact]
    public void EmptyDictionary_LoadsWithZeroEntries()
    {
        using var file = new TempDictionaryFile(string.Empty);
        var engine = new DictionaryEngine(file.FilePath);

        Assert.Null(engine.Lookup("hello"));
        Assert.Empty(engine.LookupPrefix("a", 5));
        Assert.Equal(DictionaryLoadState.Loaded, engine.State);
        Assert.Equal(0, engine.EntryCount);
        Assert.Equal(0, engine.SkippedLineCount);
    }

    [Fact]
    public void HeaderRow_IsSkipped()
    {
        using var file = new TempDictionaryFile(DefaultTsv);
        var engine = new DictionaryEngine(file.FilePath);

        // 表头不应被当成 word 词条。
        Assert.Null(engine.Lookup("word"));
        Assert.NotNull(engine.Lookup("hello"));
        Assert.Equal(DefaultEntryCount, engine.EntryCount);
    }

    [Fact]
    public void InvalidLines_AreSkipped_AndCounted()
    {
        const string tsv =
            "word\tphonetic\tpos\ttranslation\tfrequency\ttags\n" +
            "broken\n" + // 列数不足
            "\t/empt/\tn.\t缺单词的词条\t\t\n" + // 单词为空
            "notrans\t/nəʊ/\tadj.\t\t\t\n" + // 释义为空
            "\n" + // 空行不计入非法行
            "goodword\t/ɡʊd/\tadj.\t好的\t100\tcet4\n";

        using var file = new TempDictionaryFile(tsv);
        var engine = new DictionaryEngine(file.FilePath);

        var entry = engine.Lookup("gooDWord");

        Assert.NotNull(entry);
        Assert.Equal("好的", entry.Translation);
        Assert.Equal(DictionaryLoadState.Loaded, engine.State);
        Assert.Equal(1, engine.EntryCount);
        Assert.Equal(3, engine.SkippedLineCount);
    }

    [Fact]
    public void Utf8Bom_IsTolerated()
    {
        using var file = new TempDictionaryFile(DefaultTsv, withBom: true);
        var engine = new DictionaryEngine(file.FilePath);

        var entry = engine.Lookup("hello");

        Assert.NotNull(entry);
        Assert.Null(engine.Lookup("word")); // BOM 不影响表头识别
        Assert.Equal(DefaultEntryCount, engine.EntryCount);
    }

    [Fact]
    public void TagsAndFrequency_AreParsed()
    {
        using var file = new TempDictionaryFile(DefaultTsv);
        var engine = new DictionaryEngine(file.FilePath);

        var hello = engine.Lookup("hello");
        var zebra = engine.Lookup("zebra");
        var zero = engine.Lookup("zero");
        var zhiwei = engine.Lookup("知微");

        Assert.NotNull(hello);
        Assert.NotNull(zebra);
        Assert.NotNull(zero);
        Assert.NotNull(zhiwei);
        Assert.Equal(new[] { "zk", "gk" }, hello.Tags.ToArray());
        Assert.Equal(9000, zebra.FrequencyRank);
        Assert.Equal(3000, zero.FrequencyRank);
        Assert.Equal(0, zhiwei.FrequencyRank); // 词频未知记为 0
    }

    [Fact]
    public void MissingFile_ReportsFailedState()
    {
        var missing = Path.Combine(
            Path.GetTempPath(),
            "zhiwei-dict-tests",
            Guid.NewGuid().ToString("N"),
            "missing.tsv");
        var engine = new DictionaryEngine(missing);

        Assert.Equal(DictionaryLoadState.NotLoaded, engine.State);
        Assert.Null(engine.Lookup("hello"));

        Assert.Equal(DictionaryLoadState.Failed, engine.State);
        Assert.NotNull(engine.LoadError);
        Assert.Contains("无法加载离线词典", engine.LoadError);
        Assert.Null(engine.Lookup("hello"));
    }

    [Fact]
    public void ConcurrentLookups_AreThreadSafe()
    {
        using var file = new TempDictionaryFile(DefaultTsv);
        var engine = new DictionaryEngine(file.FilePath);
        var failures = 0;

        Parallel.For(0, 400, _ =>
        {
            if (engine.Lookup("serendipity") is null
                || engine.Lookup("词典") is null
                || engine.LookupPrefix("app", 3).Count != 3)
            {
                Interlocked.Increment(ref failures);
            }
        });

        Assert.Equal(0, failures);
        Assert.Equal(DictionaryLoadState.Loaded, engine.State);
        Assert.Equal(DefaultEntryCount, engine.EntryCount);
    }

    /// <summary>临时 UTF-8 TSV 文件；测试结束时删除所在临时目录。</summary>
    private sealed class TempDictionaryFile : IDisposable
    {
        private readonly string _directory;

        internal TempDictionaryFile(string content, bool withBom = false)
        {
            _directory = Path.Combine(
                Path.GetTempPath(),
                "zhiwei-dict-tests",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            FilePath = Path.Combine(_directory, "dict.tsv");
            File.WriteAllText(FilePath, content, new UTF8Encoding(withBom));
        }

        internal string FilePath { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(_directory, recursive: true);
            }
            catch (IOException)
            {
                // 清理失败不影响测试结论。
            }
            catch (UnauthorizedAccessException)
            {
                // 同上。
            }
        }
    }
}
