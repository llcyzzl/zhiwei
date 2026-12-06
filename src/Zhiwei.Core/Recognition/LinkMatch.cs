namespace Zhiwei.Core.Recognition;

/// <summary>链接形态。</summary>
public enum LinkForm
{
    /// <summary>带 http:// 或 https:// 协议的绝对链接。</summary>
    Absolute = 1,

    /// <summary>以 www. 开头、缺少协议，执行时补 https://。</summary>
    Www = 2,

    /// <summary>裸域名（example.com/path），执行时补 https://；仅在白名单 TLD 下识别。</summary>
    BareDomain = 3,
}

/// <summary>识别到的链接。</summary>
public sealed record LinkMatch : RecognitionMatch
{
    /// <summary>创建链接匹配。</summary>
    /// <param name="originalText">选区中的原始链接串（已去尾部标点，未补全协议）。</param>
    /// <param name="payload">动作载荷；链接场景与 <paramref name="originalText"/> 相同。</param>
    /// <param name="uri">校验后的绝对 URI；www./裸域名统一补 https://。</param>
    /// <param name="displayDomain">展示域名（取自 <see cref="System.Uri.Host"/>，Unicode 保留原文）。</param>
    /// <param name="form">链接形态。</param>
    public LinkMatch(string originalText, string payload, Uri uri, string displayDomain, LinkForm form)
        : base(RecognitionMatchKind.Link, originalText, payload)
    {
        Uri = uri;
        DisplayDomain = displayDomain;
        Form = form;
    }

    /// <summary>校验后的绝对 URI；www./裸域名统一补 https://。</summary>
    public Uri Uri { get; }

    /// <summary>展示域名，例如 zhuanlan.zhihu.com（Unicode 域名保留原文）。</summary>
    public string DisplayDomain { get; }

    /// <summary>链接形态。</summary>
    public LinkForm Form { get; }

    /// <summary>是否带显式 http/https 协议。</summary>
    public bool HasExplicitScheme => Form == LinkForm.Absolute;

    /// <summary>是否为不带协议、也不带 www. 的裸域名。</summary>
    public bool IsBareDomain => Form == LinkForm.BareDomain;

    /// <inheritdoc/>
    public override string DisplayText => DisplayDomain;
}
