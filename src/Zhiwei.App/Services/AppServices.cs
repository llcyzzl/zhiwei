using System.Net;
using System.Net.Http;
using Zhiwei.Core.Contracts;
using Zhiwei.Core.Translation;
using Zhiwei.Core.Zhihu;
using Zhiwei.Native.Security;

namespace Zhiwei.App.Services;

/// <summary>
/// 应用组合根（docs/02 §3）：集中创建网络、存储、词典与引擎实例，UI 只拿接口用。
/// 生命周期跟 App 一致；<see cref="Dispose"/> 释放共享 <see cref="HttpClient"/>。
/// </summary>
public sealed class AppServices : IDisposable
{
    /// <summary>共享 HttpClient 的总超时（单请求由各引擎自己再收紧，docs/02 §4）。</summary>
    public static readonly TimeSpan HttpClientTimeout = TimeSpan.FromSeconds(120);

    private readonly HttpClient _http;

    /// <summary>创建全部服务（不发起任何网络请求）。</summary>
    public AppServices()
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            ConnectTimeout = TimeSpan.FromSeconds(8),
        };

        _http = new HttpClient(handler)
        {
            Timeout = HttpClientTimeout,
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("zhiwei/0.1 (+https://github.com/llcyzzl/zhiwei)");

        var credentialStore = new CredentialManagerStore();
        SecretStore = new CredentialSecretStore(credentialStore);
        ZhihuOptions = ZhihuApiOptions.Default;

        ZhihuSearch = new ZhihuSearchClient(_http, SecretStore, ZhihuOptions);
        ZhihuAnswer = new ZhihuAnswerClient(_http, SecretStore, ZhihuSearch, ZhihuOptions);
        Translation = new MyMemoryTranslationEngine(_http);

        var dictionaryPath = DictionaryDataLocator.ResolvePath();
        Dictionary = dictionaryPath is null ? null : new DictionaryEngine(dictionaryPath);
    }

    /// <summary>Secret 存储（Windows 凭据管理器）。</summary>
    public ISecretStore SecretStore { get; }

    /// <summary>知乎接口参数（端点、模型、超时）。</summary>
    public ZhihuApiOptions ZhihuOptions { get; }

    /// <summary>知乎搜索客户端。</summary>
    public IZhihuSearchClient ZhihuSearch { get; }

    /// <summary>知乎直答客户端（流式 + 来源）。</summary>
    public IZhihuAnswerClient ZhihuAnswer { get; }

    /// <summary>在线短语翻译（MyMemory）。</summary>
    public ITranslationEngine Translation { get; }

    /// <summary>离线词典；数据未随包提供时为 null（翻译卡自动降级到在线引擎）。</summary>
    public IDictionaryEngine? Dictionary { get; }

    /// <inheritdoc />
    public void Dispose() => _http.Dispose();
}
