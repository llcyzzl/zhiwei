using System.Runtime.InteropServices;
using Zhiwei.Native.Interop;

namespace Zhiwei.Native.Windows;

/// <summary>光标、显示器工作区与 DPI 查询。返回的坐标全部是物理像素。</summary>
public static class DisplayInfo
{
    /// <summary>读取当前光标位置（物理像素）。</summary>
    public static bool TryGetCursorPosition(out PixelPoint point)
    {
        if (NativeMethods.GetCursorPos(out var pt))
        {
            point = new PixelPoint(pt.X, pt.Y);
            return true;
        }

        point = default;
        return false;
    }

    /// <summary>取包含指定点（或最近的）显示器的工作区（不含任务栏），物理像素。</summary>
    public static PixelRect GetWorkArea(PixelPoint point)
    {
        var monitor = NativeMethods.MonitorFromPoint(
            new POINT(point.X, point.Y),
            NativeMethods.MonitorDefaultToNearest);
        var info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        if (monitor != 0 && NativeMethods.GetMonitorInfoW(monitor, ref info))
        {
            return new PixelRect(
                info.rcWork.Left,
                info.rcWork.Top,
                info.rcWork.Width,
                info.rcWork.Height);
        }

        // 极少数失败情况（例如会话切换瞬间）退化为主屏 96 DPI 的常见工作区。
        return new PixelRect(0, 0, 1920, 1040);
    }

    /// <summary>窗口所在显示器的 DPI（96 = 100%）。</summary>
    public static int GetDpiForWindow(nint hwnd)
    {
        if (hwnd == 0)
        {
            return 96;
        }

        var dpi = NativeMethods.GetDpiForWindow(hwnd);
        return dpi == 0 ? 96 : (int)dpi;
    }

    /// <summary>窗口矩形（物理像素）。</summary>
    public static bool TryGetWindowRect(nint hwnd, out PixelRect rect)
    {
        if (hwnd != 0 && NativeMethods.GetWindowRect(hwnd, out var nativeRect))
        {
            rect = new PixelRect(
                nativeRect.Left,
                nativeRect.Top,
                nativeRect.Width,
                nativeRect.Height);
            return true;
        }

        rect = default;
        return false;
    }

    /// <summary>当前前台窗口句柄（可能为 0，例如桌面/屏保）。</summary>
    public static nint GetForegroundWindow() => NativeMethods.GetForegroundWindow();

    /// <summary>窗口是否可见（Win32 语义，与 WPF IsVisible 互补）。</summary>
    public static bool IsWindowVisible(nint hwnd) => hwnd != 0 && NativeMethods.IsWindowVisible(hwnd);

    /// <summary>当前进程 ID（用于忽略本进程窗口上的拖动/点击）。</summary>
    public static uint CurrentProcessId => NativeMethods.GetCurrentProcessId();
}
