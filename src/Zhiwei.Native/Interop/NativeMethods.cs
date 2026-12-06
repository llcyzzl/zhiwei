using System.Runtime.InteropServices;

namespace Zhiwei.Native.Interop;

/// <summary>
/// 本仓库唯一的 P/Invoke 入口（架构红线：P/Invoke/COM/剪贴板/全局钩子只允许出现在 Zhiwei.Native）。
/// 全部使用 DllImport + 显式 Win32 结构布局；不引入 unsafe，避免额外编译开关。
/// </summary>
internal static class NativeMethods
{
    // ---- user32：窗口样式 / 显示 ----
    internal const int GwlExStyle = -20;

    internal const uint WsExAppWindow = 0x00040000;
    internal const uint WsExNoActivate = 0x08000000;
    internal const uint WsExToolWindow = 0x00000080;

    internal const int SwHide = 0;
    internal const int SwShowNoActivate = 4;

    internal const uint SwpNoSize = 0x0001;
    internal const uint SwpNoMove = 0x0002;
    internal const uint SwpNoZOrder = 0x0004;
    internal const uint SwpNoActivate = 0x0010;
    internal const uint SwpShowWindow = 0x0040;
    internal const uint SwpNoOwnerZOrder = 0x0100;

    /// <summary>HWND_TOPMOST == (HWND)-1。</summary>
    internal static readonly nint HwndTopmost = new(-1);

    internal const uint MonitorDefaultToNearest = 2;

    // ---- 钩子 ----
    internal const int WhKeyboardLl = 13;
    internal const int WhMouseLl = 14;

    internal const int WmQuit = 0x0012;

    // 鼠标消息（低层钩子的 wParam）
    internal const int WmMouseMove = 0x0200;
    internal const int WmLButtonDown = 0x0201;
    internal const int WmLButtonUp = 0x0202;
    internal const int WmLButtonDblClk = 0x0203;
    internal const int WmRButtonDown = 0x0204;
    internal const int WmMButtonDown = 0x0207;

    // 键盘消息（低层钩子的 wParam）
    internal const int WmKeyDown = 0x0100;
    internal const int WmSysKeyDown = 0x0104;

    internal const ushort VkEscape = 0x1B;
    internal const uint LlkhfInjected = 0x00000010;

    // ---- 剪贴板 ----
    internal const uint GmemMoveable = 0x0002;
    internal const uint GmemZeroInit = 0x0040;

    internal const uint CfText = 1;
    internal const uint CfBitmap = 2;
    internal const uint CfMetafilePict = 3;
    internal const uint CfOemText = 7;
    internal const uint CfUnicodeText = 13;
    internal const uint CfEnhancedMetafile = 14;
    internal const uint CfOwnerDisplay = 0x0080;
    internal const uint CfDspBitmap = 0x0082;
    internal const uint CfDspMetafilePict = 0x0083;
    internal const uint CfDspEnhancedMetafile = 0x008E;
    internal const uint CfGdiObjFirst = 0x0300;
    internal const uint CfGdiObjLast = 0x03FF;

    // ---- SendInput ----
    internal const uint InputKeyboard = 1;
    internal const uint KeyEventKeyUp = 0x0002;

    internal const uint InputMouse = 0;
    internal const uint MouseEventMove = 0x0001;

    private const uint AttachParentProcess = 0xFFFFFFFF;

    // ============ user32：窗口 ============

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", ExactSpelling = true, SetLastError = true)]
    internal static extern nint GetWindowLongPtrW(nint hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", ExactSpelling = true, SetLastError = true)]
    internal static extern nint SetWindowLongPtrW(nint hWnd, int nIndex, nint dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetWindowPos(
        nint hWnd,
        nint hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetWindowRect(nint hWnd, out RECT lpRect);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool IsWindowVisible(nint hWnd);

    [DllImport("user32.dll")]
    internal static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetForegroundWindow(nint hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    internal static extern nint WindowFromPoint(POINT point);

    [DllImport("user32.dll")]
    internal static extern uint GetDpiForWindow(nint hWnd);

    // ============ user32：光标 / 显示器 ============

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    internal static extern nint MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetMonitorInfoW(nint hMonitor, ref MONITORINFO lpmi);

    // ============ user32：钩子 ============

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    internal delegate nint LowLevelMouseProc(int nCode, nint wParam, nint lParam);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    internal delegate nint LowLevelKeyboardProc(int nCode, nint wParam, nint lParam);

    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW", ExactSpelling = true, SetLastError = true)]
    internal static extern nint SetWindowsHookExW(
        int idHook,
        LowLevelMouseProc lpfn,
        nint hMod,
        uint dwThreadId);

    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW", ExactSpelling = true, SetLastError = true)]
    internal static extern nint SetWindowsHookExKeyboardW(
        int idHook,
        LowLevelKeyboardProc lpfn,
        nint hMod,
        uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool UnhookWindowsHookEx(nint hhk);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern nint CallNextHookEx(nint hhk, int nCode, nint wParam, nint lParam);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern int GetMessageW(out MSG lpMsg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll", EntryPoint = "DispatchMessageW", ExactSpelling = true)]
    internal static extern nint DispatchMessageW(ref MSG lpMsg);

    [DllImport("user32.dll", EntryPoint = "PostThreadMessageW", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool PostThreadMessageW(uint idThread, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    internal static extern uint GetDoubleClickTime();

    // ============ user32：剪贴板 ============

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool OpenClipboard(nint hWndNewOwner);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool CloseClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool EmptyClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern nint GetClipboardData(uint uFormat);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern nint SetClipboardData(uint uFormat, nint hMem);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern uint EnumClipboardFormats(uint format);

    [DllImport("user32.dll")]
    internal static extern uint GetClipboardSequenceNumber();

    // ============ user32：输入注入 ============

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern uint SendInput(uint cInputs, [In] INPUT[] pInputs, int cbSize);

    // ============ kernel32 ============

    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", ExactSpelling = true, SetLastError = true)]
    internal static extern nint GetModuleHandleW([MarshalAs(UnmanagedType.LPWStr)] string? lpModuleName);

    [DllImport("kernel32.dll")]
    internal static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll")]
    internal static extern uint GetCurrentProcessId();

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern nint GlobalAlloc(uint uFlags, nuint dwBytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern nint GlobalLock(nint hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GlobalUnlock(nint hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern nuint GlobalSize(nint hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern nint GlobalFree(nint hMem);

    // ============ kernel32：控制台（仅冒烟测试诊断输出）============

    [DllImport("kernel32.dll")]
    internal static extern nint GetConsoleWindow();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool AttachConsole(uint dwProcessId);

    /// <summary>冒烟测试时把输出贴到父进程控制台；失败不影响功能。</summary>
    internal static bool TryAttachParentConsole()
    {
        if (GetConsoleWindow() != 0)
        {
            return true;
        }

        return AttachConsole(AttachParentProcess);
    }

    // ============ advapi32：Windows 凭据管理器（Secret 存储，docs/02 §4）============

    internal const uint CredTypeGeneric = 1;
    internal const uint CredPersistLocalMachine = 2;
    internal const int ErrorNotFound = 1168;

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool CredReadW(
        [MarshalAs(UnmanagedType.LPWStr)] string targetName,
        uint type,
        uint flags,
        out nint credential);

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool CredWriteW(ref CREDENTIAL credential, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool CredDeleteW(
        [MarshalAs(UnmanagedType.LPWStr)] string targetName,
        uint type,
        uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredFree", ExactSpelling = true)]
    internal static extern void CredFree(nint buffer);

    // ============ shell32/user32：托盘图标与右键菜单（设置/退出入口，docs/03 §3）============

    internal const uint NimAdd = 0;
    internal const uint NimModify = 1;
    internal const uint NimDelete = 2;
    internal const uint NimSetVersion = 4;

    internal const uint NifMessage = 0x00000001;
    internal const uint NifIcon = 0x00000002;
    internal const uint NifTip = 0x00000004;
    internal const uint NifShowTip = 0x00000080;

    /// <summary>NOTIFYICON_VERSION_4：回调消息放在 lParam 高 16 位。</summary>
    internal const uint NotifyIconVersion4 = 4;

    internal const uint WmNull = 0x0000;

    // 托盘回调消息（NOTIFYICON_VERSION_4 下位于 lParam 高 16 位；与既有 WM_ 常量数值一致）
    internal const int WmContextMenu = 0x007B;
    internal const int WmRButtonUpTray = 0x0205;
    internal const int WmLButtonDblClkTray = 0x0203;

    /// <summary>WM_USER+0：NOTIFYICON_VERSION_4 下左键激活（单击/双击均会发）。</summary>
    internal const int NinSelect = 0x0400;
    internal const int NinKeySelect = 0x0401;

    internal const uint MfSeparator = 0x00000800;
    internal const uint MfGrayed = 0x00000001;
    internal const uint MfChecked = 0x00000008;

    internal const uint TpmRightButton = 0x0002;
    internal const uint TpmReturnCmd = 0x0100;

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool Shell_NotifyIconW(uint message, ref NOTIFYICONDATA data);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern uint ExtractIconExW(
        [MarshalAs(UnmanagedType.LPWStr)] string filePath,
        int iconIndex,
        out nint largeIcon,
        out nint smallIcon,
        uint iconCount);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool DestroyIcon(nint hIcon);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern nint CreatePopupMenu();

    [DllImport("user32.dll", EntryPoint = "AppendMenuW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool AppendMenuW(nint hMenu, uint flags, nuint itemId, string? newItem);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool DestroyMenu(nint hMenu);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern int TrackPopupMenuEx(nint hMenu, uint flags, int x, int y, nint hWnd, nint tpmParams);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool PostMessageW(nint hWnd, uint message, nint wParam, nint lParam);
}
