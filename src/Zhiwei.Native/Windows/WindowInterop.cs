using Zhiwei.Native.Interop;

namespace Zhiwei.Native.Windows;

/// <summary>
/// 浮条窗口需要的原生窗口操作：扩展样式、不激活显示、物理像素定位。
/// 所有调用都在 WPF 窗口句柄创建后（OnSourceInitialized）执行。
/// </summary>
public static class WindowInterop
{
    /// <summary>设置 WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW，并去掉 WS_EX_APPWINDOW。</summary>
    public static void ApplyToolbarStyles(nint hwnd)
    {
        if (hwnd == 0)
        {
            return;
        }

        var style = NativeMethods.GetWindowLongPtrW(hwnd, NativeMethods.GwlExStyle);
        var updated = style | (nint)NativeMethods.WsExNoActivate | (nint)NativeMethods.WsExToolWindow;
        updated &= ~(nint)NativeMethods.WsExAppWindow;
        NativeMethods.SetWindowLongPtrW(hwnd, NativeMethods.GwlExStyle, updated);
    }

    /// <summary>
    /// 冒烟测试用：检查窗口是否同时带有 WS_EX_NOACTIVATE 与 WS_EX_TOOLWINDOW，
    /// 以验证浮条不会进入 Alt-Tab、不会抢焦点。
    /// </summary>
    public static bool HasNoActivateStyle(nint hwnd)
    {
        if (hwnd == 0)
        {
            return false;
        }

        var style = NativeMethods.GetWindowLongPtrW(hwnd, NativeMethods.GwlExStyle);
        var required = (nint)(NativeMethods.WsExNoActivate | NativeMethods.WsExToolWindow);
        return (style & required) == required;
    }

    /// <summary>SW_SHOWNOACTIVATE 显示，不抢焦点。</summary>
    public static void ShowNoActivate(nint hwnd)
    {
        if (hwnd != 0)
        {
            NativeMethods.ShowWindow(hwnd, NativeMethods.SwShowNoActivate);
        }
    }

    /// <summary>隐藏窗口（SW_HIDE），不会激活任何窗口。</summary>
    public static void HideWindow(nint hwnd)
    {
        if (hwnd != 0)
        {
            NativeMethods.ShowWindow(hwnd, NativeMethods.SwHide);
        }
    }

    /// <summary>
    /// 面板关闭后把焦点还给打开面板前的窗口（docs/01 §9.5：失败静默，不重试、不抢占）。
    /// </summary>
    /// <returns>是否成功把前台切换过去。</returns>
    public static bool TrySetForeground(nint hwnd)
    {
        if (hwnd == 0)
        {
            return false;
        }

        return NativeMethods.SetForegroundWindow(hwnd);
    }

    /// <summary>
    /// 以物理像素矩形定位窗口。可选直接显示；始终带 SWP_NOACTIVATE，保证浮条不抢焦点。
    /// </summary>
    public static void SetPositionNoActivate(nint hwnd, PixelRect rect, bool show)
    {
        if (hwnd == 0)
        {
            return;
        }

        var flags = NativeMethods.SwpNoActivate | NativeMethods.SwpNoZOrder | NativeMethods.SwpNoOwnerZOrder;
        if (show)
        {
            flags |= NativeMethods.SwpShowWindow;
        }

        NativeMethods.SetWindowPos(
            hwnd,
            NativeMethods.HwndTopmost,
            rect.X,
            rect.Y,
            rect.Width,
            rect.Height,
            flags);
    }
}
