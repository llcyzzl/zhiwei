using System.Runtime.InteropServices;
using Zhiwei.Native.Interop;

namespace Zhiwei.Native.Input;

/// <summary>
/// 键盘输入注入：复制快捷键（Ctrl+Insert / Ctrl+C）与 Esc。
/// 只做 SendInput，不触碰剪贴板与前台窗口。
/// </summary>
public sealed class InputSimulator
{
    private const ushort VkControl = 0x11;
    private const ushort VkInsert = 0x2D;
    private const ushort VkC = 0x43;

    private static readonly int InputSize = Marshal.SizeOf<INPUT>();

    /// <summary>最近一次 SendInput 的 Win32 错误码（0 表示成功）。</summary>
    public int LastError { get; private set; }

    /// <summary>发送 Ctrl+Insert（多数 Windows 应用的标准复制快捷键）。</summary>
    public bool TrySendCtrlInsert() => SendChord(VkControl, VkInsert);

    /// <summary>发送 Ctrl+C（Ctrl+Insert 无效时的兜底）。</summary>
    public bool TrySendCtrlC() => SendChord(VkControl, VkC);

    /// <summary>发送 Esc（冒烟测试与浮条隐藏的兜底）。</summary>
    public bool TrySendEscape() => SendSingleKey(NativeMethods.VkEscape, keyUp: false) &&
                                   SendSingleKey(NativeMethods.VkEscape, keyUp: true);

    /// <summary>
    /// 发送相对鼠标移动（冒烟测试用：验证低层鼠标钩子回调确实被触发）。
    /// dx/dy 为相对物理像素；先移出再移回即可不改变最终光标位置。
    /// </summary>
    public bool TrySendMouseMoveRelative(int dx, int dy)
    {
        var inputs = new[]
        {
            new INPUT
            {
                type = NativeMethods.InputMouse,
                u = new INPUTUNION
                {
                    mi = new MOUSEINPUT
                    {
                        dx = dx,
                        dy = dy,
                        mouseData = 0,
                        dwFlags = NativeMethods.MouseEventMove,
                        time = 0,
                        dwExtraInfo = 0,
                    },
                },
            },
        };
        return Send(inputs);
    }

    private bool SendChord(ushort modifier, ushort key)
    {
        var inputs = new INPUT[4];
        inputs[0] = KeyInput(modifier, keyUp: false);
        inputs[1] = KeyInput(key, keyUp: false);
        inputs[2] = KeyInput(key, keyUp: true);
        inputs[3] = KeyInput(modifier, keyUp: true);
        return Send(inputs);
    }

    private bool SendSingleKey(ushort key, bool keyUp)
    {
        var inputs = new[] { KeyInput(key, keyUp) };
        return Send(inputs);
    }

    private bool Send(INPUT[] inputs)
    {
        LastError = 0;
        var sent = NativeMethods.SendInput((uint)inputs.Length, inputs, InputSize);
        if (sent == (uint)inputs.Length)
        {
            return true;
        }

        LastError = Marshal.GetLastWin32Error();
        return false;
    }

    private static INPUT KeyInput(ushort virtualKey, bool keyUp) => new()
    {
        type = NativeMethods.InputKeyboard,
        u = new INPUTUNION
        {
            ki = new KEYBDINPUT
            {
                wVk = virtualKey,
                wScan = 0,
                dwFlags = keyUp ? NativeMethods.KeyEventKeyUp : 0,
                time = 0,
                dwExtraInfo = 0,
            },
        },
    };
}
