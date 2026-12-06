namespace Zhiwei.Core.Actions;

/// <summary>
/// 文件系统存在性探测抽象：规划层用它实现「路径不存在时不显示动作」（docs/01 D-032）；
/// 单测注入假实现即可在无 IO 的情况下覆盖「不存在不执行」。
/// </summary>
public interface IPathProbe
{
    /// <summary>文件是否存在。</summary>
    bool FileExists(string path);

    /// <summary>目录是否存在。</summary>
    bool DirectoryExists(string path);
}
