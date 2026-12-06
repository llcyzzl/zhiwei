namespace Zhiwei.Core.Recognition;

/// <summary>识别到的 Windows 本地路径。</summary>
public sealed record PathMatch : RecognitionMatch
{
    /// <summary>创建路径匹配。</summary>
    /// <param name="originalText">选区中的原始路径串（已去包裹引号与尾部标点）。</param>
    /// <param name="payload">规范化后的 Windows 路径（统一反斜杠、盘符大写）。</param>
    /// <param name="displayName">UI 展示名（最后一段文件名；根路径展示路径本身）。</param>
    /// <param name="isUnc">是否为 UNC 路径。</param>
    /// <param name="isQuoted">选区中是否用引号包裹了路径。</param>
    /// <param name="environmentVariable">环境变量前缀名（不含 %）；无前缀为 null。</param>
    /// <param name="isExecutable">是否带可执行危险扩展名（动作层只定位、不运行）。</param>
    public PathMatch(
        string originalText,
        string payload,
        string displayName,
        bool isUnc,
        bool isQuoted,
        string? environmentVariable,
        bool isExecutable)
        : base(RecognitionMatchKind.Path, originalText, payload)
    {
        DisplayName = displayName;
        IsUnc = isUnc;
        IsQuoted = isQuoted;
        EnvironmentVariable = environmentVariable;
        IsExecutable = isExecutable;
    }

    /// <summary>UI 展示名：最后一段文件名；盘符/UNC 根路径展示路径本身。</summary>
    public string DisplayName { get; }

    /// <summary>是否为 UNC 路径（\\server\share\...）。</summary>
    public bool IsUnc { get; }

    /// <summary>选区中的路径是否被引号包裹，例如 "D:\My Documents\a.docx"。</summary>
    public bool IsQuoted { get; }

    /// <summary>环境变量前缀名（不含 %），如 USERPROFILE；识别但不展开。无前缀为 null。</summary>
    public string? EnvironmentVariable { get; }

    /// <summary>
    /// 是否带可执行危险扩展名（.exe/.bat/.cmd/.ps1/.msi）。
    /// 动作层据此只定位文件、不运行。
    /// </summary>
    public bool IsExecutable { get; }

    /// <summary>是否通过 %VAR% 环境变量前缀表达（值见 <see cref="EnvironmentVariable"/>）。</summary>
    public bool HasEnvironmentVariable => EnvironmentVariable is not null;

    /// <inheritdoc/>
    public override string DisplayText => DisplayName;
}
