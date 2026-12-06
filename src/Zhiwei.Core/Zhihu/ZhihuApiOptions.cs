namespace Zhiwei.Core.Zhihu;

/// <summary>
/// 知乎开放平台客户端配置（不可变 record）。默认值即产品默认策略（docs/02 §6）：
/// 直连 <c>developer.zhihu.com</c>，搜索/直答共用 Bearer Access Secret，直答默认走快速档模型。
/// </summary>
/// <remarks>
/// <para>
/// 超时语义（docs/02 §6 SSE 解析规格）：连接 8s、首包 8s、静默 20s、总 120s。
/// 由于连接阶段由 <see cref="System.Net.Http.HttpClient"/> 的底层 Handler 负责，本层在发送阶段
/// 使用「连接预算 + 首包预算」作为整体上限（默认 16s），并在逐次读取流时使用静默预算、整个请求使用总预算。
/// </para>
/// <para>本类型不包含任何密钥；Access Secret 只通过 <see cref="Contracts.ISecretStore"/> 按 <see cref="SecretName"/> 读取。</para>
/// </remarks>
public sealed record ZhihuApiOptions
{
    /// <summary>默认服务地址（不带末尾斜杠）。</summary>
    public const string DefaultBaseAddress = "https://developer.zhihu.com";

    /// <summary>知乎 Access Secret 在 Windows 凭据管理器中的条目名（固定值，禁止改动）。</summary>
    public const string SecretName = "zhiwei/zhihu_access_secret";

    /// <summary>默认快速回答模型。</summary>
    public const string DefaultFastModel = "zhida-fast-1p5";

    /// <summary>默认深度思考模型。</summary>
    public const string DefaultThinkingModel = "zhida-thinking-1p5";

    /// <summary>服务地址，默认 <see cref="DefaultBaseAddress"/>；必须是 http/https 绝对地址。</summary>
    public string BaseAddress { get; init; } = DefaultBaseAddress;

    /// <summary>快速回答（<see cref="Contracts.AnswerModel.Fast"/>）模型名。</summary>
    public string FastModel { get; init; } = DefaultFastModel;

    /// <summary>深度思考（<see cref="Contracts.AnswerModel.Thinking"/>）模型名。</summary>
    public string ThinkingModel { get; init; } = DefaultThinkingModel;

    /// <summary>连接预算，默认 8 秒（发送阶段与首包预算合并计算上限）。</summary>
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(8);

    /// <summary>首包（响应头）预算，默认 8 秒。</summary>
    public TimeSpan FirstByteTimeout { get; init; } = TimeSpan.FromSeconds(8);

    /// <summary>流式读取静默预算，默认 20 秒；超过该时间没有新数据即判定超时。</summary>
    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>单次请求总预算，默认 120 秒。</summary>
    public TimeSpan TotalTimeout { get; init; } = TimeSpan.FromSeconds(120);

    /// <summary>默认配置（不可变，可用 <c>with</c> 派生测试/自定义配置）。</summary>
    public static ZhihuApiOptions Default { get; } = new();

    /// <summary>按直答档位取模型名。</summary>
    /// <param name="model">直答档位。</param>
    /// <returns>模型名。</returns>
    public string GetModel(Contracts.AnswerModel model)
        => model == Contracts.AnswerModel.Thinking ? ThinkingModel : FastModel;

    /// <summary>取得校验后的服务基地址（去掉末尾斜杠，保留可能存在的路径前缀）。</summary>
    /// <exception cref="ArgumentException">地址为空或不是 http/https 绝对地址。</exception>
    public Uri GetBaseUri()
    {
        var text = BaseAddress?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            throw new ArgumentException("知乎 API BaseAddress 不能为空。", nameof(BaseAddress));
        }

        text = text.TrimEnd('/');
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException("知乎 API BaseAddress 必须是 http/https 绝对地址。", nameof(BaseAddress));
        }

        return uri;
    }

    /// <summary>发送阶段（连接 + 首包）整体预算。</summary>
    internal TimeSpan GetSendBudget()
    {
        var budget = ConnectTimeout + FirstByteTimeout;
        return budget > TimeSpan.Zero ? budget : FirstByteTimeout;
    }
}
