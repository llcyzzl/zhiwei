namespace Zhiwei.Core.Actions;

/// <summary>基于真实文件系统的探测实现（只读，不做任何写入）；Core 允许直接使用文件系统 API。</summary>
public sealed class FileSystemPathProbe : IPathProbe
{
    /// <summary>共享实例（无状态）。</summary>
    public static FileSystemPathProbe Instance { get; } = new();

    private FileSystemPathProbe()
    {
    }

    /// <inheritdoc />
    public bool FileExists(string path) => File.Exists(path);

    /// <inheritdoc />
    public bool DirectoryExists(string path) => Directory.Exists(path);
}
