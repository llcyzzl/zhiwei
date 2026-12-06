using System.Text;
using Zhiwei.Core;
using Zhiwei.Core.Contracts;
using Zhiwei.Core.Zhihu;
using Zhiwei.Native.Security;

namespace Zhiwei.Tools.ZhihuSmoke;

/// <summary>
/// 知乎真实接口冒烟工具（可选，CI 不触网）：用本机 Access Secret 调一次知乎站内搜索或直答，
/// 打印脱敏结果并按 docs/03 附录 B 的约定返回退出码，由 <c>scripts/smoke-live.ps1</c> 透传。
/// </summary>
/// <remarks>
/// Secret 只从环境变量 <c>ZHIHU_ACCESS_SECRET</c> 或 Windows 凭据管理器条目
/// <c>zhiwei/zhihu_access_secret</c> 读取，任何情况下都不打印 Secret 值。
/// </remarks>
internal static class Program
{
    private const string DefaultQuery = "固态电池";
    private const string SecretEnvironmentVariable = "ZHIHU_ACCESS_SECRET";
    private const int AskCharBudget = 300;
    private const int SearchDisplayCount = 3;

    private static readonly TimeSpan AskTimeBudget = TimeSpan.FromSeconds(10);

    // 退出码约定（docs/03 附录 B）：0 成功 / 2 参数 / 3 鉴权 / 4 额度或限流 / 5 网络 / 6 服务端 / 7 密钥链。
    private const int ExitSuccess = 0;
    private const int ExitFailure = 1;
    private const int ExitUsage = 2;
    private const int ExitAuth = 3;
    private const int ExitQuota = 4;
    private const int ExitNetwork = 5;
    private const int ExitServer = 6;
    private const int ExitKeychain = 7;

    private static async Task<int> Main(string[] args)
    {
        ConfigureConsoleEncoding();
        try
        {
            return await RunAsync(args).ConfigureAwait(false);
        }
        catch (CredentialManagerException ex)
        {
            WriteError($"读取 Windows 凭据管理器失败：{ex.Message}（Win32={ex.Win32Error}）。");
            return ExitKeychain;
        }
        catch (ZhihuApiException ex)
        {
            // 只输出稳定错误码与 message；不打印请求头/Secret。
            WriteError($"{ex.ErrorCode}: {ex.Message}");
            return MapZhihuError(ex);
        }
        catch (OperationCanceledException)
        {
            WriteError($"{ErrorCodes.Timeout}: 请求超时或被取消。");
            return ExitNetwork;
        }
        catch (HttpRequestException ex)
        {
            WriteError($"{ErrorCodes.NetworkError}: {ex.Message}");
            return ExitNetwork;
        }
        catch (Exception ex)
        {
            WriteError($"未预期的错误：{ex.Message}");
            return ExitFailure;
        }
    }

    private static async Task<int> RunAsync(string[] args)
    {
        if (!TryParseArguments(args, out var mode, out var value, out var helpRequested, out var parseError))
        {
            WriteError(parseError ?? "参数解析失败。");
            PrintUsage(Console.Error);
            return ExitUsage;
        }

        if (helpRequested)
        {
            PrintUsage(Console.Out);
            return ExitSuccess;
        }

        var secret = ResolveSecret(out var fromEnvironment);
        if (string.IsNullOrWhiteSpace(secret))
        {
            WriteError(
                $"未找到知乎 Access Secret。请设置环境变量 {SecretEnvironmentVariable}，"
                + $"或在 Windows 凭据管理器写入条目 {ZhihuApiOptions.SecretName}。");
            return ExitAuth;
        }

        Console.WriteLine(fromEnvironment
            ? $"[鉴权] 使用环境变量 {SecretEnvironmentVariable}（Secret 值不打印）。"
            : $"[鉴权] 使用 Windows 凭据管理器条目 {ZhihuApiOptions.SecretName}（Secret 值不打印）。");

        using var http = new HttpClient();
        var store = new ResolvedSecretStore(secret);
        var searchClient = new ZhihuSearchClient(http, store, ZhihuApiOptions.Default);

        if (mode == SmokeMode.Ask)
        {
            return await RunAskAsync(http, store, searchClient, value).ConfigureAwait(false);
        }

        return await RunSearchAsync(searchClient, value).ConfigureAwait(false);
    }

    /// <summary>解析命令行：默认只跑一次搜索示例；<c>--search</c> 与 <c>--ask</c> 二选一。</summary>
    private static bool TryParseArguments(
        string[] args,
        out SmokeMode mode,
        out string value,
        out bool helpRequested,
        out string? error)
    {
        mode = SmokeMode.Search;
        value = DefaultQuery;
        helpRequested = false;
        error = null;

        string? searchQuery = null;
        string? askQuestion = null;
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "--help":
                case "-h":
                case "-?":
                    helpRequested = true;
                    break;
                case "--search":
                    if (!TryReadValue(args, ref i, out searchQuery, out error))
                    {
                        return false;
                    }

                    break;
                case "--ask":
                    if (!TryReadValue(args, ref i, out askQuestion, out error))
                    {
                        return false;
                    }

                    break;
                default:
                    error = $"未知参数：{arg}。可用参数：--search <query>、--ask <question>、--help。";
                    return false;
            }
        }

        if (helpRequested)
        {
            return true;
        }

        if (searchQuery is not null && askQuestion is not null)
        {
            error = "--search 与 --ask 只能二选一。";
            return false;
        }

        if (searchQuery is not null)
        {
            mode = SmokeMode.Search;
            value = searchQuery;
        }
        else if (askQuestion is not null)
        {
            mode = SmokeMode.Ask;
            value = askQuestion;
        }

        return true;
    }

    private static bool TryReadValue(string[] args, ref int index, out string? value, out string? error)
    {
        error = null;
        value = null;
        if (index + 1 >= args.Length || string.IsNullOrWhiteSpace(args[index + 1]))
        {
            error = $"参数 {args[index]} 需要一个非空值。";
            return false;
        }

        value = args[index + 1].Trim();
        index++;
        return true;
    }

    /// <summary>Secret 解析：环境变量优先，其次 Windows 凭据管理器；都不存在返回 null。</summary>
    /// <exception cref="CredentialManagerException">凭据管理器读取失败（非「条目不存在」）。</exception>
    private static string? ResolveSecret(out bool fromEnvironment)
    {
        var environmentValue = Environment.GetEnvironmentVariable(SecretEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(environmentValue))
        {
            fromEnvironment = true;
            return environmentValue.Trim();
        }

        fromEnvironment = false;
        if (!CredentialManagerStore.IsSupported)
        {
            return null;
        }

        var stored = new CredentialManagerStore().Read(ZhihuApiOptions.SecretName);
        return string.IsNullOrWhiteSpace(stored) ? null : stored.Trim();
    }

    /// <summary>站内搜索：打印命中数与前 3 条「标题 | URL | 作者」。</summary>
    private static async Task<int> RunSearchAsync(IZhihuSearchClient client, string query)
    {
        Console.WriteLine($"[搜索] 关键词：{query}（知乎站内，Count={ZhihuSearchClient.DefaultCount}）");
        var items = await client
            .SearchAsync(query, SearchScope.Zhihu, CancellationToken.None)
            .ConfigureAwait(false);

        Console.WriteLine($"[搜索] 命中 {items.Count} 条");
        if (items.Count == 0)
        {
            Console.WriteLine("[搜索] 接口调用成功，但未返回结果（退出码 0）。");
            return ExitSuccess;
        }

        var shown = 0;
        foreach (var item in items)
        {
            if (shown >= SearchDisplayCount)
            {
                break;
            }

            shown++;
            var author = string.IsNullOrWhiteSpace(item.AuthorName) ? "(未知作者)" : item.AuthorName.Trim();
            Console.WriteLine($"  {shown}. {item.Title} | {item.Url} | {author}");
        }

        Console.WriteLine($"[搜索] 已展示前 {shown} 条，接口可用（退出码 0）。");
        return ExitSuccess;
    }

    /// <summary>
    /// 直答：消费 10 秒或累计 300 字符后取消并打印已生成 delta 数/字符数/来源数。
    /// 取消不代表失败——收到过任一增量即视为通道可用；一个增量都没收到按超时（退出码 5）处理。
    /// </summary>
    private static async Task<int> RunAskAsync(
        HttpClient http,
        ISecretStore store,
        IZhihuSearchClient searchClient,
        string question)
    {
        var answerClient = new ZhihuAnswerClient(http, store, searchClient, ZhihuApiOptions.Default);
        Console.WriteLine($"[直答] 问题：{question}（模型：{ZhihuApiOptions.Default.FastModel}）");
        Console.WriteLine(
            $"[直答] 接收中：最多 {AskTimeBudget.TotalSeconds:0} 秒或累计 {AskCharBudget} 字符后自动停止（取消不代表失败）。");

        using var cts = new CancellationTokenSource(AskTimeBudget);
        var deltaCount = 0;
        var contentChars = 0;
        var reasoningChars = 0;
        var stoppedByBudget = false;
        var completedNaturally = false;
        var preview = new StringBuilder();
        try
        {
            await foreach (var delta in answerClient
                .StreamAnswerAsync(question, AnswerModel.Fast, Array.Empty<AnswerTurn>(), cts.Token)
                .ConfigureAwait(false))
            {
                deltaCount++;
                if (!string.IsNullOrEmpty(delta.Content))
                {
                    contentChars += delta.Content.Length;
                    if (preview.Length < 80)
                    {
                        preview.Append(delta.Content);
                    }
                }

                if (!string.IsNullOrEmpty(delta.Reasoning))
                {
                    reasoningChars += delta.Reasoning.Length;
                }

                if (contentChars >= AskCharBudget)
                {
                    stoppedByBudget = true;
                    cts.Cancel();
                    break;
                }
            }

            completedNaturally = !stoppedByBudget;
        }
        catch (OperationCanceledException) when (deltaCount > 0 || cts.IsCancellationRequested)
        {
            // 10 秒预算到点：已收到的增量仍说明通道可用，不算失败。
            stoppedByBudget = true;
        }

        var sourceCount = answerClient.LastSources?.Count ?? 0;
        Console.WriteLine(
            $"[直答] delta 数：{deltaCount}；正文字符数：{contentChars}；思考字符数：{reasoningChars}；"
            + $"LastSources 数：{sourceCount}");

        var previewText = preview.ToString().ReplaceLineEndings(" ").Trim();
        if (previewText.Length > 0)
        {
            Console.WriteLine($"[直答] 正文预览：{previewText}");
        }

        if (deltaCount == 0)
        {
            WriteError($"{ErrorCodes.Timeout}: 10 秒内未收到任何直答增量（无首包）。");
            return ExitNetwork;
        }

        var ending = completedNaturally
            ? "流自然结束"
            : $"达到 {AskTimeBudget.TotalSeconds:0} 秒/{AskCharBudget} 字符预算后取消（预期行为）";
        Console.WriteLine($"[直答] 已收到首包，通道可用；结束方式：{ending}（退出码 0）。");
        return ExitSuccess;
    }

    /// <summary>按 <see cref="ZhihuApiException.ErrorCode"/> 与 HTTP 状态/业务码映射退出码。</summary>
    private static int MapZhihuError(ZhihuApiException ex)
    {
        // 知乎开放平台除 ErrorCodes 已覆盖的 30001（频率/并发限制）外，还有 30002 = 当日配额耗尽；
        // Core 对未知业务码统一落到 SERVER_ERROR，这里按退出码语义把它归到 4（额度/限流）而非 6（服务端）。
        var looksLikeQuotaExhausted = ex.ApiCode == "30002"
            || (ex.ApiCode?.Contains("quota", StringComparison.OrdinalIgnoreCase) ?? false)
            || ex.Message.Contains("quota", StringComparison.OrdinalIgnoreCase)
            || ex.Message.Contains("额度", StringComparison.Ordinal);
        if (looksLikeQuotaExhausted)
        {
            return ExitQuota;
        }

        switch (ex.ErrorCode)
        {
            case ErrorCodes.AuthRequired:
            case ErrorCodes.AuthInvalid:
                return ExitAuth;
            case ErrorCodes.QuotaExceeded:
            case ErrorCodes.RateLimited:
                return ExitQuota;
            case ErrorCodes.NetworkError:
            case ErrorCodes.Timeout:
                return ExitNetwork;
            case ErrorCodes.ServerError:
                return ExitServer;
        }

        if (ex.HttpStatus is 401 or 403)
        {
            return ExitAuth;
        }

        if (ex.HttpStatus is 408)
        {
            return ExitNetwork;
        }

        if (ex.HttpStatus is 429 || ex.ApiCode == "30001")
        {
            return ExitQuota;
        }

        if (ex.HttpStatus >= 500)
        {
            return ExitServer;
        }

        return ExitFailure;
    }

    private static void PrintUsage(TextWriter writer)
    {
        writer.WriteLine("ZhihuSmoke - 知微知乎真实接口冒烟工具（可选，CI 不触网）");
        writer.WriteLine();
        writer.WriteLine("用法：");
        writer.WriteLine("  scripts/smoke-live.ps1 [--search <query> | --ask <question>]");
        writer.WriteLine("  dotnet run --project tools/ZhihuSmoke -c Release -- [--search <query> | --ask <question>]");
        writer.WriteLine();
        writer.WriteLine("参数（不带参数时默认执行一次搜索示例：固态电池）：");
        writer.WriteLine("  --search <query>   知乎站内搜索：打印前 3 条「标题 | URL | 作者」与命中数");
        writer.WriteLine("  --ask <question>   知乎直答：最多 10 秒或累计 300 字符后停止，打印增量数/字符数/来源数");
        writer.WriteLine("  --help, -h         显示本帮助");
        writer.WriteLine();
        writer.WriteLine(
            $"Secret：环境变量 {SecretEnvironmentVariable} 优先，否则读 Windows 凭据管理器条目 "
            + $"{ZhihuApiOptions.SecretName}（不打印 Secret 值）。");
        writer.WriteLine();
        writer.WriteLine("退出码：0 成功 / 1 其它 / 2 参数 / 3 鉴权 / 4 额度或限流 / 5 网络或超时 / 6 服务端 / 7 密钥链。");
    }

    private static void WriteError(string message) => Console.Error.WriteLine($"[错误] {message}");

    /// <summary>控制台统一 UTF-8，避免 Windows PowerShell 下中文输出乱码；重定向失败时忽略。</summary>
    private static void ConfigureConsoleEncoding()
    {
        try
        {
            Console.OutputEncoding = Encoding.UTF8;
            Console.InputEncoding = Encoding.UTF8;
        }
        catch (IOException)
        {
            // 输出被重定向到管道/文件时可能无法切换控制台代码页，忽略即可。
        }
    }

    private enum SmokeMode
    {
        Search = 1,
        Ask = 2,
    }

    /// <summary>已解析 Secret 的只读 <see cref="ISecretStore"/>：客户端每次读取都返回同一个值，绝不落日志。</summary>
    private sealed class ResolvedSecretStore : ISecretStore
    {
        private readonly string _secret;

        public ResolvedSecretStore(string secret) => _secret = secret;

        public Task<string?> GetAsync(string name, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<string?>(_secret);
        }

        public Task SetAsync(string name, string value, CancellationToken cancellationToken)
            => throw new NotSupportedException("冒烟工具只读凭据，不写入。");

        public Task DeleteAsync(string name, CancellationToken cancellationToken)
            => throw new NotSupportedException("冒烟工具只读凭据，不删除。");
    }
}
