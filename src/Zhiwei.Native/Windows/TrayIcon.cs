using System.Diagnostics;
using System.Runtime.InteropServices;
using Zhiwei.Native.Interop;

namespace Zhiwei.Native.Windows;

/// <summary>托盘右键菜单项。<see cref="Id"/> 为 0 且 <see cref="IsSeparator"/> 为 true 时渲染分隔线。</summary>
public readonly record struct TrayMenuItem(uint Id, string Text, bool IsSeparator = false, bool IsDefault = false);

/// <summary>托盘图标回调的语义分类（已把 NOTIFYICON_VERSION_4 的消息号映射为业务动作）。</summary>
public enum TrayNotificationKind
{
    /// <summary>未知/忽略（例如鼠标移过）。</summary>
    Unknown = 0,

    /// <summary>左键单击/双击：激活主窗口。</summary>
    Activate = 1,

    /// <summary>右键：弹出托盘菜单。</summary>
    ContextMenu = 2,
}

/// <summary>
/// Windows 通知区域（托盘）图标：Shell_NotifyIcon 封装 + 右键弹出菜单。
/// 只允许在 Zhiwei.Native 中出现 P/Invoke（架构红线），App 层通过本类使用。
/// </summary>
public sealed class TrayIcon : IDisposable
{
    /// <summary>默认回调消息号（WM_APP + 1），回调发送到 <c>ownerHwnd</c>。</summary>
    public const uint DefaultCallbackMessage = 0x8000 + 1;

    private const uint IconId = 1;
    private readonly nint _ownerHwnd;
    private readonly uint _callbackMessage;
    private readonly nint _iconHandle;
    private string _toolTip;
    private bool _visible;
    private bool _disposed;

    /// <summary>创建托盘图标对象（不显示，需调用 <see cref="Show"/>）。</summary>
    /// <param name="ownerHwnd">接收回调消息的窗口句柄。</param>
    /// <param name="callbackMessage">回调消息号；0 时使用 <see cref="DefaultCallbackMessage"/>。</param>
    /// <param name="iconHandle">HICON；0 时尝试使用系统默认应用图标。</param>
    /// <param name="toolTip">悬停提示文本。</param>
    public TrayIcon(nint ownerHwnd, uint callbackMessage, nint iconHandle, string toolTip)
    {
        if (ownerHwnd == 0)
        {
            throw new ArgumentException("托盘图标需要有效的窗口句柄。", nameof(ownerHwnd));
        }

        _ownerHwnd = ownerHwnd;
        _callbackMessage = callbackMessage == 0 ? DefaultCallbackMessage : callbackMessage;
        _iconHandle = iconHandle;
        _toolTip = toolTip ?? string.Empty;
    }

    /// <summary>托盘图标当前是否已显示。</summary>
    public bool IsVisible => _visible && !_disposed;

    /// <summary>回调消息号（供宿主窗口 hook 过滤）。</summary>
    public uint CallbackMessage => _callbackMessage;

    /// <summary>
    /// 从可执行文件资源中提取图标句柄（调用方负责在用完后 <see cref="DestroyIcon"/>，通常随进程退出）。
    /// 失败返回 0。
    /// </summary>
    public static nint LoadExecutableIcon(string executablePath, bool large = false)
    {
        try
        {
            var count = NativeMethods.ExtractIconExW(executablePath, 0, out var largeIcon, out var smallIcon, 1);
            if (count == 0)
            {
                return 0;
            }

            // 只保留需要的一个，另一个立即销毁。
            if (large)
            {
                if (smallIcon != 0)
                {
                    NativeMethods.DestroyIcon(smallIcon);
                }

                return largeIcon;
            }

            if (largeIcon != 0)
            {
                NativeMethods.DestroyIcon(largeIcon);
            }

            return smallIcon;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"[tray] load icon failed: {ex.Message}");
            return 0;
        }
    }

    /// <summary>销毁 HICON（<see cref="LoadExecutableIcon"/> 的成对调用）。</summary>
    public static void DestroyIcon(nint iconHandle)
    {
        if (iconHandle != 0)
        {
            NativeMethods.DestroyIcon(iconHandle);
        }
    }

    /// <summary>
    /// 解析 NOTIFYICON_VERSION_4 回调的 lParam：返回高 16 位的通知消息（如 WM_CONTEXTMENU）。
    /// </summary>
    public static int GetNotificationMessage(nint callbackLParam)
    {
        return (int)((long)callbackLParam >> 16) & 0xFFFF;
    }

    /// <summary>把回调 lParam 映射为可读语义：左键激活 / 右键菜单 / 忽略。</summary>
    public static TrayNotificationKind GetNotificationKind(nint callbackLParam)
    {
        var message = GetNotificationMessage(callbackLParam);
        return message switch
        {
            NativeMethods.NinSelect or NativeMethods.NinKeySelect
                or NativeMethods.WmLButtonUp or NativeMethods.WmLButtonDblClkTray => TrayNotificationKind.Activate,
            NativeMethods.WmContextMenu or NativeMethods.WmRButtonUpTray => TrayNotificationKind.ContextMenu,
            _ => TrayNotificationKind.Unknown,
        };
    }

    /// <summary>显示托盘图标（NIM_ADD + 设置版本 4）。</summary>
    public bool Show()
    {
        if (_disposed)
        {
            return false;
        }

        if (_visible)
        {
            return true;
        }

        var data = CreateData();
        data.uFlags = NativeMethods.NifMessage | NativeMethods.NifIcon | NativeMethods.NifTip | NativeMethods.NifShowTip;
        if (!NativeMethods.Shell_NotifyIconW(NativeMethods.NimAdd, ref data))
        {
            var error = Marshal.GetLastWin32Error();
            Trace.TraceWarning($"[tray] NIM_ADD failed win32={error}");
            return false;
        }

        data.uTimeoutOrVersion = NativeMethods.NotifyIconVersion4;
        if (!NativeMethods.Shell_NotifyIconW(NativeMethods.NimSetVersion, ref data))
        {
            Trace.TraceWarning($"[tray] NIM_SETVERSION failed win32={Marshal.GetLastWin32Error()}");
        }

        _visible = true;
        Trace.WriteLine($"[tray] added hwnd=0x{_ownerHwnd:X} icon=0x{_iconHandle:X} tip=\"{_toolTip}\"");
        return true;
    }

    /// <summary>更新悬停提示文本。</summary>
    public bool SetToolTip(string toolTip)
    {
        _toolTip = toolTip ?? string.Empty;
        if (!_visible)
        {
            return true;
        }

        var data = CreateData();
        data.uFlags = NativeMethods.NifTip;
        if (!NativeMethods.Shell_NotifyIconW(NativeMethods.NimModify, ref data))
        {
            Trace.TraceWarning($"[tray] NIM_MODIFY tip failed win32={Marshal.GetLastWin32Error()}");
            return false;
        }

        return true;
    }

    /// <summary>移除托盘图标。</summary>
    public void Hide()
    {
        if (!_visible || _disposed)
        {
            return;
        }

        var data = CreateData();
        if (!NativeMethods.Shell_NotifyIconW(NativeMethods.NimDelete, ref data))
        {
            Trace.TraceWarning($"[tray] NIM_DELETE failed win32={Marshal.GetLastWin32Error()}");
        }

        _visible = false;
        Trace.WriteLine("[tray] removed");
    }

    /// <summary>
    /// 在光标处弹出右键菜单并同步返回被选中的 <see cref="TrayMenuItem.Id"/>；用户取消返回 0。
    /// </summary>
    public static uint ShowContextMenu(nint ownerHwnd, IReadOnlyList<TrayMenuItem> items)
    {
        if (items.Count == 0 || !NativeMethods.GetCursorPos(out var cursor))
        {
            return 0;
        }

        var menu = NativeMethods.CreatePopupMenu();
        if (menu == 0)
        {
            return 0;
        }

        try
        {
            foreach (var item in items)
            {
                if (item.IsSeparator)
                {
                    NativeMethods.AppendMenuW(menu, NativeMethods.MfSeparator, 0, null);
                    continue;
                }

                var flags = item.IsDefault ? 0u : 0u;
                NativeMethods.AppendMenuW(menu, flags, item.Id, item.Text);
            }

            // 托盘菜单必须先把宿主窗口置前，否则点空白处菜单不会消失（SysTraymenu 惯例）。
            NativeMethods.SetForegroundWindow(ownerHwnd);
            var command = NativeMethods.TrackPopupMenuEx(
                menu,
                NativeMethods.TpmReturnCmd | NativeMethods.TpmRightButton,
                cursor.X,
                cursor.Y,
                ownerHwnd,
                0);
            NativeMethods.PostMessageW(ownerHwnd, NativeMethods.WmNull, 0, 0);
            return (uint)Math.Max(command, 0);
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"[tray] menu failed: {ex.Message}");
            return 0;
        }
        finally
        {
            NativeMethods.DestroyMenu(menu);
        }
    }

    private NOTIFYICONDATA CreateData()
    {
        return new NOTIFYICONDATA
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = _ownerHwnd,
            uID = IconId,
            uCallbackMessage = _callbackMessage,
            hIcon = _iconHandle,
            szTip = _toolTip,
            szInfo = string.Empty,
            szInfoTitle = string.Empty,
        };
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Hide();
        _disposed = true;
    }
}
