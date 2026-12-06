using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Zhiwei.Native.Interop;
using Zhiwei.Native.Windows;

namespace Zhiwei.Native.Hooks;

/// <summary>
/// WH_MOUSE_LL 低层鼠标钩子（docs/02 §4.1）：
/// - 钩子跑在独立后台线程 + 消息循环里，回调里只做整数状态机与事件投递，不碰剪贴板/UIA；
/// - 拖选判定：左键 down → move 距离 &gt; 6px → up；
/// - 双击判定：两次 down 在系统双击时间内且位移 ≤ 4px，在第二次 up 触发；
/// - 180ms 防抖；忽略本进程窗口上的手势（避免从浮条/主窗口自身取词）；
/// - 另发 GlobalMouseDown，供 App 判断“点击浮条外部就隐藏”，无需抢焦点。
/// </summary>
public sealed class MouseHookService : IDisposable
{
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(5);
    private static readonly uint CurrentProcessId = NativeMethods.GetCurrentProcessId();

    [ThreadStatic]
    private static MouseHookService? t_instance;

    private readonly object _gate = new();
    private readonly NativeMethods.LowLevelMouseProc _proc;
    private readonly ManualResetEventSlim _ready = new(false);

    private Thread? _thread;
    private uint _threadId;
    private nint _hook;
    private string? _startError;
    private bool _running;
    private bool _disposed;

    // 以下状态只在钩子线程访问（回调内），不需要锁。
    private bool _leftDown;
    private bool _dragged;
    private PixelPoint _downPoint;
    private nint _downForegroundWindow;
    private uint _downForegroundProcessId;
    private long _lastLeftDownTick;
    private PixelPoint _lastLeftDownPoint;
    private bool _pendingDoubleClick;
    private long _lastCaptureTick;

    private long _callbackCount;
    private long _maxCallbackMicroseconds;

    public MouseHookService()
    {
        _proc = MouseHookProc;
    }

    /// <summary>拖动多少像素后视为选区（docs/02：&gt; 6px）。</summary>
    public int DragThresholdPx { get; init; } = 6;

    /// <summary>两次取词之间的防抖间隔。</summary>
    public int DebounceMs { get; init; } = 180;

    /// <summary>双击判定允许的最大位移。</summary>
    public int DoubleClickMaxMovePx { get; init; } = 4;

    /// <summary>打开回调耗时诊断（默认关闭，避免热路径多取时间戳）。</summary>
    public bool EnableDiagnostics { get; set; }

    /// <summary>已处理的钩子回调次数。</summary>
    public long CallbackCount => Interlocked.Read(ref _callbackCount);

    /// <summary>回调耗时峰值（微秒），用于验证“回调 ≤ 1ms”。</summary>
    public long MaxCallbackMicroseconds => Interlocked.Read(ref _maxCallbackMicroseconds);

    public bool IsRunning => Volatile.Read(ref _running);

    /// <summary>一次取词手势。在后台线程触发，处理器应尽快返回并把耗时工作丢给线程池。</summary>
    public event EventHandler<CaptureRequestedEventArgs>? CaptureRequested;

    /// <summary>任意鼠标按下。在后台线程触发。</summary>
    public event EventHandler<GlobalMouseDownEventArgs>? GlobalMouseDown;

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
                Name = "zhiwei-mouse-hook",
            };
            _thread.Start();
        }

        if (!_ready.Wait(StartTimeout))
        {
            Stop();
            error = "安装 WH_MOUSE_LL 超时";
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
            _hook = NativeMethods.SetWindowsHookExW(NativeMethods.WhMouseLl, _proc, module, 0);
            if (_hook == 0)
            {
                _startError = $"SetWindowsHookEx(WH_MOUSE_LL) 失败：{new Win32Exception(Marshal.GetLastWin32Error()).Message}";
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
            Trace.TraceError($"mouse hook thread crashed: {ex}");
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

    private static nint MouseHookProc(int nCode, nint wParam, nint lParam)
    {
        var service = t_instance;
        if (nCode >= 0 && service is not null)
        {
            var diagnostics = service.EnableDiagnostics;
            var start = diagnostics ? Stopwatch.GetTimestamp() : 0L;
            try
            {
                service.ProcessMouseMessage(unchecked((int)wParam), lParam);
            }
            catch (Exception ex)
            {
                // 绝不能把异常抛回系统钩子链。
                Trace.TraceError($"mouse hook callback failed: {ex}");
            }

            if (diagnostics)
            {
                service.RecordCallbackDuration(start);
            }
        }

        return NativeMethods.CallNextHookEx(0, nCode, wParam, lParam);
    }

    private void ProcessMouseMessage(int message, nint lParam)
    {
        switch (message)
        {
            case NativeMethods.WmMouseMove:
                HandleMouseMove(lParam);
                break;
            case NativeMethods.WmLButtonDown:
                HandleLeftDown(lParam);
                break;
            case NativeMethods.WmLButtonUp:
                HandleLeftUp(lParam);
                break;
            case NativeMethods.WmRButtonDown:
            case NativeMethods.WmMButtonDown:
            {
                var data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                var hwnd = NativeMethods.WindowFromPoint(data.pt);
                var isOwn = IsOwnWindow(hwnd, out var processId);
                RaiseGlobalMouseDown(
                    data.pt,
                    message == NativeMethods.WmRButtonDown ? MouseButton.Right : MouseButton.Middle,
                    hwnd,
                    processId,
                    isOwn);
                break;
            }
        }
    }

    private void HandleLeftDown(nint lParam)
    {
        var data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
        var hwnd = NativeMethods.WindowFromPoint(data.pt);
        var isOwn = IsOwnWindow(hwnd, out var processId);
        RaiseGlobalMouseDown(data.pt, MouseButton.Left, hwnd, processId, isOwn);

        _pendingDoubleClick = false;
        _dragged = false;
        if (isOwn)
        {
            // 浮条/主窗口上的点击不参与取词，同时中断双击序列。
            _leftDown = false;
            _lastLeftDownTick = 0;
            return;
        }

        var point = new PixelPoint(data.pt.X, data.pt.Y);
        var now = Environment.TickCount64;
        _leftDown = true;
        _downPoint = point;
        _downForegroundWindow = NativeMethods.GetForegroundWindow();
        _downForegroundProcessId = GetWindowProcessId(_downForegroundWindow);

        var isDoubleClick = _lastLeftDownTick != 0 &&
                            now - _lastLeftDownTick <= NativeMethods.GetDoubleClickTime() &&
                            DistanceSquared(point, _lastLeftDownPoint) <= DoubleClickMaxMovePx * DoubleClickMaxMovePx;
        if (isDoubleClick)
        {
            _pendingDoubleClick = true;
            _lastLeftDownTick = 0;
        }
        else
        {
            _lastLeftDownTick = now;
            _lastLeftDownPoint = point;
        }
    }

    private void HandleMouseMove(nint lParam)
    {
        if (!_leftDown || _dragged)
        {
            return;
        }

        var data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
        var dx = data.pt.X - _downPoint.X;
        var dy = data.pt.Y - _downPoint.Y;
        if (dx * dx + dy * dy > DragThresholdPx * DragThresholdPx)
        {
            _dragged = true;
        }
    }

    private void HandleLeftUp(nint lParam)
    {
        if (!_leftDown)
        {
            return;
        }

        _leftDown = false;
        var data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
        var point = new PixelPoint(data.pt.X, data.pt.Y);
        var now = Environment.TickCount64;
        var dragged = _dragged || DistanceSquared(point, _downPoint) > DragThresholdPx * DragThresholdPx;
        var pendingDoubleClick = _pendingDoubleClick;
        _dragged = false;
        _pendingDoubleClick = false;

        if (now - _lastCaptureTick < DebounceMs)
        {
            return;
        }

        if (dragged)
        {
            _lastCaptureTick = now;
            RaiseCaptureRequested(CaptureTrigger.DragSelection, point);
        }
        else if (pendingDoubleClick)
        {
            _lastCaptureTick = now;
            RaiseCaptureRequested(CaptureTrigger.DoubleClick, point);
        }
    }

    private void RaiseCaptureRequested(CaptureTrigger trigger, PixelPoint anchor)
    {
        var args = new CaptureRequestedEventArgs(
            trigger,
            anchor,
            _downPoint,
            _downForegroundWindow,
            _downForegroundProcessId);
        ThreadPool.QueueUserWorkItem(_ => DispatchCaptureRequested(args));
    }

    private void DispatchCaptureRequested(CaptureRequestedEventArgs args)
    {
        try
        {
            CaptureRequested?.Invoke(this, args);
        }
        catch (Exception ex)
        {
            Trace.TraceError($"CaptureRequested handler failed: {ex}");
        }
    }

    private void RaiseGlobalMouseDown(
        POINT point,
        MouseButton button,
        nint hwnd,
        uint processId,
        bool isOwn)
    {
        var args = new GlobalMouseDownEventArgs(
            new PixelPoint(point.X, point.Y),
            button,
            hwnd,
            processId,
            isOwn);
        ThreadPool.QueueUserWorkItem(_ => DispatchGlobalMouseDown(args));
    }

    private void DispatchGlobalMouseDown(GlobalMouseDownEventArgs args)
    {
        try
        {
            GlobalMouseDown?.Invoke(this, args);
        }
        catch (Exception ex)
        {
            Trace.TraceError($"GlobalMouseDown handler failed: {ex}");
        }
    }

    private void RecordCallbackDuration(long startTimestamp)
    {
        var elapsed = Stopwatch.GetTimestamp() - startTimestamp;
        var micros = elapsed * 1_000_000L / Stopwatch.Frequency;
        Interlocked.Increment(ref _callbackCount);
        var current = Interlocked.Read(ref _maxCallbackMicroseconds);
        while (micros > current)
        {
            var original = Interlocked.CompareExchange(ref _maxCallbackMicroseconds, micros, current);
            if (original == current)
            {
                break;
            }

            current = original;
        }
    }

    private static bool IsOwnWindow(nint hwnd, out uint processId)
    {
        processId = 0;
        if (hwnd == 0)
        {
            return false;
        }

        NativeMethods.GetWindowThreadProcessId(hwnd, out processId);
        return processId == CurrentProcessId;
    }

    private static uint GetWindowProcessId(nint hwnd)
    {
        if (hwnd == 0)
        {
            return 0;
        }

        NativeMethods.GetWindowThreadProcessId(hwnd, out var processId);
        return processId;
    }

    private static int DistanceSquared(PixelPoint a, PixelPoint b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return dx * dx + dy * dy;
    }
}
