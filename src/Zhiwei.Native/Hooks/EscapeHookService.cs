using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Zhiwei.Native.Interop;

namespace Zhiwei.Native.Hooks;

/// <summary>
/// WH_KEYBOARD_LL 低层键盘钩子，只负责监听 Esc。
/// 浮条可见时才启用（<see cref="Enabled"/> = true）：命中 Esc 先触发 <see cref="EscapePressed"/>，
/// 再返回 1 吞掉按键，Esc 不会继续传给前台应用或系统。
/// 钩子安装在独立后台线程上，安装/卸载与消息循环在同一线程（避免跨线程卸载卡死）。
/// </summary>
public sealed class EscapeHookService : IDisposable
{
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(5);

    [ThreadStatic]
    private static EscapeHookService? t_instance;

    private readonly object _gate = new();
    private readonly NativeMethods.LowLevelKeyboardProc _proc;
    private readonly ManualResetEventSlim _ready = new(false);

    private Thread? _thread;
    private uint _threadId;
    private nint _hook;
    private string? _startError;
    private bool _running;
    private volatile bool _enabled;
    private bool _disposed;

    public EscapeHookService()
    {
        _proc = KeyboardHookProc;
    }

    /// <summary>是否拦截 Esc。浮条显示期间为 true，隐藏后置 false（钩子保留，不反复装卸）。</summary>
    public bool Enabled
    {
        get => _enabled;
        set => _enabled = value;
    }

    public bool IsRunning => Volatile.Read(ref _running);

    /// <summary>Esc 被按下（在后台线程触发，处理器应切回 UI 线程）。</summary>
    public event EventHandler? EscapePressed;

    /// <summary>安装钩子。失败时通过 <paramref name="error"/> 返回原因，不抛异常。</summary>
    public bool TryStart(out string? error)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_thread is not null)
            {
                error = null;
                return true;
            }

            _ready.Reset();
            _startError = null;
            _running = true;
            _thread = new Thread(HookThreadMain)
            {
                IsBackground = true,
                Name = "zhiwei-escape-hook",
            };
            _thread.Start();
        }

        if (!_ready.Wait(StartTimeout))
        {
            Stop();
            error = "安装 WH_KEYBOARD_LL 超时";
            return false;
        }

        if (_startError is not null)
        {
            error = _startError;
            Stop();
            return false;
        }

        error = null;
        return true;
    }

    /// <summary>卸载钩子并结束钩子线程（可以在任意线程调用）。</summary>
    public void Stop()
    {
        Thread? thread;
        lock (_gate)
        {
            thread = _thread;
            if (thread is null)
            {
                return;
            }

            _running = false;
            if (_threadId != 0)
            {
                NativeMethods.PostThreadMessageW(_threadId, NativeMethods.WmQuit, 0, 0);
            }
        }

        thread.Join(TimeSpan.FromSeconds(2));
        lock (_gate)
        {
            if (ReferenceEquals(_thread, thread) && !thread.IsAlive)
            {
                _thread = null;
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();
        _ready.Dispose();
    }

    private void HookThreadMain()
    {
        t_instance = this;
        try
        {
            _threadId = NativeMethods.GetCurrentThreadId();
            var module = NativeMethods.GetModuleHandleW(null);
            _hook = NativeMethods.SetWindowsHookExKeyboardW(NativeMethods.WhKeyboardLl, _proc, module, 0);
            if (_hook == 0)
            {
                _startError = $"SetWindowsHookEx(WH_KEYBOARD_LL) 失败：{new Win32Exception(Marshal.GetLastWin32Error()).Message}";
                return;
            }

            _ready.Set();
            while (Volatile.Read(ref _running))
            {
                var result = NativeMethods.GetMessageW(out var msg, 0, 0, 0);
                if (result <= 0)
                {
                    break;
                }

                NativeMethods.TranslateMessage(ref msg);
                NativeMethods.DispatchMessageW(ref msg);
            }
        }
        catch (Exception ex)
        {
            _startError ??= ex.Message;
            Trace.TraceError($"escape hook thread crashed: {ex}");
        }
        finally
        {
            if (_hook != 0)
            {
                NativeMethods.UnhookWindowsHookEx(_hook);
                _hook = 0;
            }

            t_instance = null;
            _ready.Set();
        }
    }

    private static nint KeyboardHookProc(int nCode, nint wParam, nint lParam)
    {
        var service = t_instance;
        if (nCode >= 0 && service is not null)
        {
            try
            {
                var message = unchecked((int)wParam);
                if ((message == NativeMethods.WmKeyDown || message == NativeMethods.WmSysKeyDown) && service.Enabled)
                {
                    var data = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                    if (data.vkCode == NativeMethods.VkEscape)
                    {
                        service.RaiseEscapePressed();
                        return 1; // 吞掉 Esc，避免传给前台应用
                    }
                }
            }
            catch (Exception ex)
            {
                Trace.TraceError($"escape hook callback failed: {ex}");
            }
        }

        return NativeMethods.CallNextHookEx(0, nCode, wParam, lParam);
    }

    private void RaiseEscapePressed()
    {
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                EscapePressed?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                Trace.TraceError($"EscapePressed handler failed: {ex}");
            }
        });
    }
}
