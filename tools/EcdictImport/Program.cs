using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Zhiwei.Tools.EcdictImport;

/// <summary>
/// ECDICT 完整 CSV → 知微离线词典精简 TSV。
///
/// 重要：ECDICT 原始数据与生成的 TSV 词典都不随源码仓库分发（体积大、且属外部数据）。
/// 用户自行从 https://github.com/skywind3000/ECDICT 下载 stardict.csv（MIT 许可，约 770k 词条），
/// 运行本工具生成约 2.7 万条精简词表；分发成品时需保留 ECDICT 的 MIT 许可与署名（见 THIRD-PARTY-NOTICES）。
///
/// 输出格式（UTF-8，制表符分隔，首行为表头）：
/// <code>
/// word	phonetic	pos	translation	frequency	tags
/// </code>
/// frequency 为词频排名（BNC/COCA 取较小值，0=未知，越小越常用）；tags 为逗号分隔的考试标签。
/// </summary>
internal static class Program
{
    private const string TsvHeader = "word\tphonetic\tpos\ttranslation\tfrequency\ttags";

    private static int Main(string[] args)
    {
        if (!TryParseArguments(args, out var options, out var error))
        {
            Console.Error.WriteLine($"参数错误：{error}");
            Console.Error.WriteLine();
            PrintUsage();
            return 2;
        }

        if (options.ShowHelp)
        {
            PrintUsage();
            return 0;
        }

        try
        {
            return Run(options);
        }
        catch (Exception ex) when (ex is IOException
                                       or InvalidDataException
                                       or UnauthorizedAccessException
                                       or System.Security.SecurityException)
        {
            Console.Error.WriteLine($"错误：{ex.Message}");
            return 1;
        }
    }

    private static int Run(ImportOptions options)
    {
        var inputPath = Path.GetFullPath(options.InputPath);
        if (!File.Exists(inputPath))
        {
            Console.Error.WriteLine($"错误：找不到输入 CSV：{inputPath}");
            return 1;
        }

        var outputPath = Path.GetFullPath(options.OutputPath);
        var outputDirectory = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(outputDirectory))
        {
            Directory.CreateDirectory(outputDirectory);
        }

        var stopwatch = Stopwatch.StartNew();
        long totalRecords = 0;
        long invalidRecords = 0;
        long duplicates = 0;
        var candidates = new Dictionary<string, DictionaryEntryDraft>(StringComparer.OrdinalIgnoreCase);

        using (var stream = new FileStream(
                   inputPath,
                   FileMode.Open,
                   FileAccess.Read,
                   FileShare.Read,
                   bufferSize: 1 << 16,
                   FileOptions.SequentialScan))
        using (var textReader = new StreamReader(
                   stream,
                   new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                   detectEncodingFromByteOrderMarks: true))
        {
            var csv = new CsvRecordReader(textReader);
            var header = csv.ReadRecord() ?? throw new InvalidDataException($"输入 CSV 为空：{inputPath}");
            var columns = CsvColumns.Create(header);

            IReadOnlyList<string>? record;
            while ((record = csv.ReadRecord()) is not null)
            {
                if (record.Count == 0 || (record.Count == 1 && record[0].Trim().Length == 0))
                {
                    continue; // 空行
                }

                totalRecords++;
                var draft = EcdictFilter.TryCreate(record, columns);
                if (draft is null)
                {
                    invalidRecords++;
                    continue;
                }

                var key = draft.Word.ToLowerInvariant();
                if (candidates.TryGetValue(key, out var existing))
                {
                    duplicates++;
                    if (draft.Score > existing.Score)
                    {
                        candidates[key] = draft;
                    }
                }
                else
                {
                    candidates[key] = draft;
                }
            }
        }

        // 先按相关度取前 limit 条（保证截断时留下更常用的词），再按字母序输出，便于人工核对。
        var selected = candidates.Values
            .OrderByDescending(draft => draft.Score)
            .ThenBy(draft => draft.Word, StringComparer.OrdinalIgnoreCase)
            .ThenBy(draft => draft.Word, StringComparer.Ordinal)
            .Take(options.Limit)
            .OrderBy(draft => draft.Word, StringComparer.OrdinalIgnoreCase)
            .ThenBy(draft => draft.Word, StringComparer.Ordinal)
            .ToList();

        using (var output = new StreamWriter(
                   new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None),
                   new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
        {
            output.NewLine = "\n";
            output.WriteLine(TsvHeader);
            foreach (var entry in selected)
            {
                output.Write(entry.Word);
                output.Write('\t');
                output.Write(entry.Phonetic);
                output.Write('\t');
                output.Write(entry.PartOfSpeech);
                output.Write('\t');
                output.Write(entry.Translation);
                output.Write('\t');
                output.Write(entry.FrequencyRank.ToString(CultureInfo.InvariantCulture));
                output.Write('\t');
                output.WriteLine(entry.Tags);
            }
        }

        stopwatch.Stop();
        var qualified = candidates.Count + duplicates;
        Console.WriteLine($"输入：{inputPath}");
        Console.WriteLine($"输出：{outputPath}（{new FileInfo(outputPath).Length / 1024.0:F1} KB）");
        Console.WriteLine($"读取记录：{totalRecords:N0}");
        Console.WriteLine($"符合筛选规则：{qualified:N0}（重复 {duplicates:N0}，去重后 {candidates.Count:N0}）");
        Console.WriteLine($"写出词条：{selected.Count:N0} / 上限 {options.Limit:N0}");
        Console.WriteLine($"跳过无效行：{invalidRecords:N0}");
        Console.WriteLine($"耗时：{stopwatch.Elapsed.TotalSeconds:F1}s");
        return 0;
    }

    private static bool TryParseArguments(string[] args, out ImportOptions options, out string error)
    {
        options = new ImportOptions(string.Empty, string.Empty, EcdictFilter.DefaultLimit, ShowHelp: false);
        error = string.Empty;

        string? input = null;
        string? output = null;
        var limit = EcdictFilter.DefaultLimit;
        var showHelp = false;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--help" or "-h" or "/?":
                    showHelp = true;
                    break;

                case "--input" or "-i":
                    if (!TryTakeValue(args, ref i, out input))
                    {
                        error = "缺少 --input 的参数值。";
                        return false;
                    }

                    break;

                case "--output" or "-o":
                    if (!TryTakeValue(args, ref i, out output))
                    {
                        error = "缺少 --output 的参数值。";
                        return false;
                    }

                    break;

                case "--limit" or "-l":
                    if (!TryTakeValue(args, ref i, out var limitText)
                        || !int.TryParse(limitText, NumberStyles.Integer, CultureInfo.InvariantCulture, out limit)
                        || limit <= 0)
                    {
                        error = "--limit 需要大于 0 的整数。";
                        return false;
                    }

                    break;

                default:
                    error = $"未知参数：{args[i]}";
                    return false;
            }
        }

        if (showHelp)
        {
            options = options with { ShowHelp = true };
            return true;
        }

        if (string.IsNullOrWhiteSpace(input))
        {
            error = "缺少必填参数 --input。";
            return false;
        }

        if (string.IsNullOrWhiteSpace(output))
        {
            error = "缺少必填参数 --output。";
            return false;
        }

        options = new ImportOptions(input, output, limit, ShowHelp: false);
        return true;
    }

    private static bool TryTakeValue(string[] args, ref int index, out string? value)
    {
        if (index + 1 >= args.Length)
        {
            value = null;
            return false;
        }

        value = args[++index];
        return true;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("""
            EcdictImport · 把 ECDICT 完整 CSV 筛选为知微离线词典 TSV

            用法：
              dotnet run --project tools/EcdictImport -c Release -- --input <ecdict.csv> --output <dict.tsv> [--limit 27000]

            参数：
              --input,  -i   ECDICT 完整 CSV 路径（自行从 https://github.com/skywind3000/ECDICT 获取，仓库不分发）
              --output, -o   输出 TSV 路径（建议 artifacts/dict/dict.tsv；词典数据不随仓库提交）
              --limit,  -l   最多输出词条数，默认 27000
              --help,   -h   显示本帮助

            筛选规则：
              collins>0 或 oxford>0，或 tag 含 zk/gk/cet4/cet6/ky/toefl/ielts，
              或 bnc/frq 词频排名 <= 10000；再按相关度取前 limit 条，最终按字母序输出。

            说明：ECDICT 为 MIT 许可；分发生成的精简词典时请保留 ECDICT 署名与许可声明。
            """);
    }

    private sealed record ImportOptions(string InputPath, string OutputPath, int Limit, bool ShowHelp);
}
