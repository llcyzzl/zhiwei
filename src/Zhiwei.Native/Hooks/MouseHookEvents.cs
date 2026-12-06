using Zhiwei.Native.Windows;

namespace Zhiwei.Native.Hooks;

/// <summary>触发取词的选区手势类型。</summary>
public enum CaptureTrigger
{
    /// <summary>按住左键拖动超过阈值后松开。</summary>
    DragSelection = 0,

    /// <summary>在双击间隔内连续单击两次（“双击选词”）。</summary>
    DoubleClick = 1,
}

/// <summary>鼠标按键。</summary>
public enum MouseButton
{
    Left = 0,
    Right = 1,
    Middle = 2,
}

/// <summary>低层鼠标钩子判定出一次取词手势（在后台线程触发，处理器不要阻塞）。</summary>
public sealed class CaptureRequestedEventArgs : EventArgs
{
    public CaptureRequestedEventArgs(
        CaptureTrigger trigger,
        PixelPoint anchor,
        PixelPoint dragStart,
        nint foregroundWindow,
        uint foregroundProcessId)
    {
        Trigger = trigger;
        Anchor = anchor;
        DragStart = dragStart;
        ForegroundWindow = foregroundWindow;
        ForegroundProcessId = foregroundProcessId;
    }

    /// <summary>手势类型。</summary>
    public CaptureTrigger Trigger { get; }

    /// <summary>浮条锚点：光标松开位置（物理像素，即鼠标当前位置）。</summary>
    public PixelPoint Anchor { get; }

    /// <summary>拖动起点（双击时为第一次点击位置）。</summary>
    public PixelPoint DragStart { get; }

    /// <summary>按下时的前台窗口（用于后续面板焦点恢复与诊断）。</summary>
    public nint ForegroundWindow { get; }

    /// <summary>按下时前台窗口所属进程。</summary>
    public uint ForegroundProcessId { get; }
}

/// <summary>任意鼠标按下（浮条“点击外部隐藏”用）。在后台线程触发。</summary>
public sealed class GlobalMouseDownEventArgs : EventArgs
{
    public GlobalMouseDownEventArgs(
        PixelPoint point,
        MouseButton button,
        nint windowUnderCursor,
        uint processId,
        bool isOwnProcess)
    {
        Point = point;
        Button = button;
        WindowUnderCursor = windowUnderCursor;
        ProcessId = processId;
        IsOwnProcess = isOwnProcess;
    }

    public PixelPoint Point { get; }

    public MouseButton Button { get; }

    public nint WindowUnderCursor { get; }

    public uint ProcessId { get; }

    /// <summary>点击落在本进程窗口上（浮条或主窗口）。</summary>
    public bool IsOwnProcess { get; }
}
