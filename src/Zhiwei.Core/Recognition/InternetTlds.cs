using System.Collections.Frozen;

namespace Zhiwei.Core.Recognition;

/// <summary>
/// 裸域名识别的标准顶级域名（TLD）白名单。
/// 保守策略：只收录常见、真实存在的通用/国家/地区/国际化顶级域名。
/// 刻意排除与常见文件扩展名冲突的真实 TLD（md、py、sh、cc、ai、in、zip、pl、rs、pm、as、la、so、mov、ps 等），
/// 避免把 <c>readme.md</c>、<c>logo.ai</c>、<c>hello.sh</c> 这类选区误判成链接。
/// </summary>
public static class InternetTlds
{
    /// <summary>白名单（大小写不敏感，条目不含前导点）。</summary>
    public static IReadOnlySet<string> Standard { get; } = new[]
    {
        // 通用 / 常见新顶级域名
        "academy", "accounting", "agency", "apartments", "app", "art", "asia", "attorney",
        "auto", "awesome", "bank", "bar", "beer", "best", "bike", "blog", "business",
        "cafe", "capital", "cars", "care", "careers", "cat", "center", "charity", "chat",
        "biz", "city", "click", "clinic", "cloud", "club", "codes", "college", "com",
        "community", "company", "computer", "consulting", "cool", "coop", "courses",
        "credit", "dating", "deals", "degree", "design", "dev", "digital", "domains",
        "download", "earth", "eco", "edu", "education", "email", "energy", "engineering",
        "estate", "exchange",
        "expert", "farm", "finance", "fit", "flights", "food", "forum", "foundation",
        "fun", "fund", "garden", "gift", "global", "gov", "green", "group", "guide",
        "guru", "health", "help", "home", "host", "hosting", "hotel", "house", "icu",
        "info", "institute", "insurance", "int", "international", "jobs", "kitchen",
        "land", "law", "lawyer", "legal", "life", "link", "live", "llc", "loans", "love",
        "ltd", "market", "media", "mil", "money", "mortgage", "museum", "name", "net",
        "news", "ninja", "online", "org", "page", "pharmacy", "photos", "pics", "plus",
        "press", "pro", "properties", "pub", "realty", "recipes", "rentals", "research",
        "restaurant", "review", "reviews", "rocks", "run", "sale", "school", "science",
        "services", "shop", "shopping", "site", "social", "software", "solar",
        "solutions", "space", "store", "studio", "study", "style", "support", "systems",
        "tax", "taxi", "team", "tech", "technology", "tel", "tips", "today", "tools",
        "top", "tours", "town", "trade", "training", "travel", "university", "video",
        "vip", "wiki", "wine", "work", "works", "world", "xyz", "yoga", "zone",
        // 常见国家/地区代码（排除与文件扩展名冲突者）
        "ac", "ae", "am", "ar", "at", "au", "az", "ba", "be", "bg", "bh", "bo", "br",
        "by", "ca", "ch", "cl", "cn", "co", "cr", "cy", "cz", "de", "dk", "do", "ec",
        "ee", "eg", "es", "eu", "fi", "fm", "fr", "ge", "gg", "gl", "gr", "gt", "hk",
        "hr", "hu", "id", "ie", "il", "im", "io", "is", "it", "je", "jo", "jp", "ke",
        "kg", "kr", "kw", "kz", "li", "lk", "lt", "lu", "lv", "ly", "ma", "me", "mn",
        "mo", "mt", "mx", "my", "ng", "nl", "no", "np", "nz", "om", "pa", "pe", "ph",
        "pk", "pr", "pt", "qa", "ro", "ru", "sa", "se", "sg", "si", "sk", "sv", "th",
        "tk", "tr", "tv", "tw", "ua", "ug", "uk", "us", "uy", "uz", "ve", "vn", "ws",
        "za", "zm", "zw",
        // 国际化顶级域名（支持 例子.中国 这类中文域名）
        "中国", "中國", "公司", "网络", "网址", "在线", "商城", "集团", "我爱你", "中文网",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>白名单条目数（用于诊断与注册表展示）。</summary>
    public static int Count => Standard.Count;

    /// <summary>
    /// 判断顶级域名是否在白名单中。可带前导点（如 <c>".com"</c>），大小写不敏感；
    /// null/空串返回 false。
    /// </summary>
    public static bool IsStandard(string? tld)
    {
        if (string.IsNullOrEmpty(tld))
        {
            return false;
        }

        var value = tld[0] == '.' ? tld[1..] : tld;
        return value.Length > 0 && Standard.Contains(value);
    }
}
