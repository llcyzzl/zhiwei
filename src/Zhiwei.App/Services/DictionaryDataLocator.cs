using System.IO;

namespace Zhiwei.App.Services;

/// <summary>
/// 词典数据（ECDICT 生成的 <c>dict.tsv</c>）定位器。
/// 查找顺序：环境变量 <c>ZHIWEI_DICT_PATH</c> → 程序目录 <c>dict/dict.tsv</c> →
/// 从程序目录向上若干层找 <c>artifacts/dict/dict.tsv</c>（开发期直接跑 bin 时用）。
/// 数据不入库（docs/01 §6：词典数据随包下载/构建，仓库只放导入工具）。
/// </summary>
public static class DictionaryDataLocator
{
    /// <summary>环境变量：显式指定词典文件。</summary>
    public const string EnvironmentVariable = "ZHIWEI_DICT_PATH";

    private const string FileName = "dict.tsv";
    private const int MaxParentLevels = 8;

    /// <summary>返回词典文件路径，找不到返回 null（离线词典降级，不影响其它功能）。</summary>
    public static string? ResolvePath()
    {
        var fromEnvironment = Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(fromEnvironment))
        {
            var full = Path.GetFullPath(fromEnvironment);
            return File.Exists(full) ? full : null;
        }

        var baseDirectory = AppContext.BaseDirectory;
        var packaged = Path.Combine(baseDirectory, "dict", FileName);
        if (File.Exists(packaged))
        {
            return packaged;
        }

        var directory = new DirectoryInfo(baseDirectory);
        for (var level = 0; level < MaxParentLevels && directory is not null; level++)
        {
            var candidate = Path.Combine(directory.FullName, "artifacts", "dict", FileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        return null;
    }

    /// <summary>把找到的词典复制到程序目录 dict/（发布/调试时都没有则跳过，返回 false）。</summary>
    public static bool TryDeployToOutput(string sourcePath, string destinationDirectory)
    {
        if (!File.Exists(sourcePath))
        {
            return false;
        }

        Directory.CreateDirectory(destinationDirectory);
        File.Copy(sourcePath, Path.Combine(destinationDirectory, FileName), overwrite: true);
        return true;
    }
}
