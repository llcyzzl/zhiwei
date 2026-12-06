using Zhiwei.Native.Interop;

namespace Zhiwei.Native;

/// <summary>
/// Windows 原生层入口。所有 P/Invoke 与 COM 交互只能出现在本程序集；
/// 上层（App/Core）通过接口使用，便于单测与替换。
/// </summary>
public static class NativePlatform
{
    public static bool IsWindows => OperatingSystem.IsWindows();

    /// <summary>
    /// 冒烟测试用：把控制台输出接到父进程（例如从 PowerShell 启动 zhiwei.exe --smoke-test）。
    /// 没有父控制台时返回 false，不影响功能。
    /// </summary>
    public static bool TryAttachParentConsole() => NativeMethods.TryAttachParentConsole();

    /// <summary>浮条窗口样式：不抢焦点 + 工具窗 + 置顶。值见 docs/02 §6。</summary>
    public const uint WsExToolWindow = 0x00000080;
    public const uint WsExTopmost = 0x00000008;
    public const uint WsExNoActivate = 0x08000000;

    public const int WmMouseActivate = 0x0021;
    public const int MaNoActivate = 3;
}
