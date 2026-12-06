namespace Zhiwei.Core;

/// <summary>应用级常量。版本号唯一来源，UI/日志/HTTP UA 都从这里取。</summary>
public static class AppInfo
{
    /// <summary>语义化版本，与 csproj 的 Version 保持一致。</summary>
    public const string Version = "0.1.0";

    /// <summary>英文产品名，用于目录、UA 与 GitHub 命名。</summary>
    public const string ProductName = "zhiwei";

    /// <summary>中文产品名。</summary>
    public const string DisplayName = "知微";

    /// <summary>一句话定位。</summary>
    public const string Tagline = "有所问，即有所答。";

    /// <summary>本地数据根目录：%LOCALAPPDATA%\zhiwei。</summary>
    public static string DataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        ProductName);
}
