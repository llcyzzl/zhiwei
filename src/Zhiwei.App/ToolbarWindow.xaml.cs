using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using Zhiwei.Native;
using Zhiwei.Native.Windows;

namespace Zhiwei.App;

/// <summary>
/// 取词浮条（docs/01 §8 / docs/02 §5）：
/// - 无边框、置顶、不进任务栏；WS_EX_NOACTIVATE + WS_EX_TOOLWINDOW，永不激活；
/// - ShowAtCursor(text)：出现在光标右下方 8px，按显示器工作区翻转/夹紧，DPI 感知；
/// - 6 个固定动作位，点击只触发 <see cref="ActionRequested"/> 并隐藏浮条；
/// - 隐藏由 App 编排（Esc / 点击外部），本窗口不抢焦点、不自己处理键盘。
/// </summary>
public partial class ToolbarWindow : Window
{
    /// <summary>浮条宽度（DIP）：6 个 40px 动作位。</summary>
    public const int ToolbarWidthDip = 240;

    /// <summary>浮条高度（DIP）。</summary>
    public const int ToolbarHeightDip = 40;

    private const int AnchorGapDip = 8;
    private const int FallbackDpi = 96;

    private string _capturedText = string.Empty;
    private bool _shown;

    public ToolbarWindow()
    {
        InitializeComponent();
        SourceInitialized += OnSourceInitialized;
    }

    /// <summary>浮条动作位被点击。</summary>
    public event EventHandler<ToolbarActionRequestedEventArgs>? ActionRequested;

    /// <summary>最近一次取词文本（浮条本身不展示正文，仅用于看山 tooltip 与后续动作）。</summary>
    public string CapturedText => _capturedText;

    /// <summary>是否已通过 ShowAtCursor 显示。</summary>
    public bool IsShown => _shown;

    /// <summary>在光标右下方显示浮条；已显示时只重新定位并更新文本。</summary>
    public void ShowAtCursor(string text)
    {
        _capturedText = text ?? string.Empty;
        KanShanButton.ToolTip = BuildKanShanTooltip();

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == 0 || !IsVisible)
        {
            Opacity = 0;
            Show();
            hwnd = new WindowInteropHelper(this).Handle;
        }

        if (hwnd == 0)
        {
            Trace.TraceError("[toolbar] 无法创建窗口句柄，浮条未显示");
            return;
        }

        if (!DisplayInfo.TryGetCursorPosition(out var cursor))
        {
            cursor = new PixelPoint(0, 0);
            Trace.TraceWarning("[toolbar] GetCursorPos 失败，改用 (0,0) 作为回退锚点");
        }

        // 第一段：按 96 DPI 粗定位到光标所在显示器，让 GetDpiForWindow 反映目标屏 DPI。
        var workArea = DisplayInfo.GetWorkArea(cursor);
        var coarse = ToolbarPlacement.Calculate(
            cursor,
            workArea,
            ToolbarWidthDip,
            ToolbarHeightDip,
            AnchorGapDip,
            FallbackDpi);
        WindowInterop.SetPositionNoActivate(hwnd, coarse, show: false);

        // 第二段：按目标屏 DPI 精确计算，再以 SWP_NOACTIVATE 显示。
        var dpi = DisplayInfo.GetDpiForWindow(hwnd) > 0 ? DisplayInfo.GetDpiForWindow(hwnd) : FallbackDpi;
        var target = ToolbarPlacement.Calculate(
            cursor,
            workArea,
            ToolbarWidthDip,
            ToolbarHeightDip,
            AnchorGapDip,
            dpi);
        WindowInterop.SetPositionNoActivate(hwnd, target, show: true);

        UpdateLayout();
        Opacity = 1;
        _shown = true;
        Trace.WriteLine(
            $"[toolbar] shown hwnd=0x{hwnd:X} cursor=({cursor.X},{cursor.Y}) dpi={dpi} " +
            $"rect=({target.X},{target.Y},{target.Width},{target.Height}) textLen={_capturedText.Length}");
    }

    /// <summary>隐藏浮条（不激活任何窗口）。</summary>
    public void HideToolbar()
    {
        if (!IsVisible && !_shown)
        {
            return;
        }

        Hide();
        Opacity = 1;
        _shown = false;
        Trace.WriteLine("[toolbar] hide");
    }

    /// <summary>判断物理像素点是否落在浮条窗口矩形内（用于“点击浮条自身不隐藏”）。</summary>
    public bool ContainsScreenPoint(PixelPoint point)
    {
        if (!IsVisible)
        {
            return false;
        }

        var hwnd = new WindowInteropHelper(this).Handle;
        return DisplayInfo.TryGetWindowRect(hwnd, out var rect) && rect.Contains(point);
    }

    /// <summary>预热：提前创建句柄并应用扩展样式，减少第一次显示时的延迟。</summary>
    public void Prewarm()
    {
        if (new WindowInteropHelper(this).Handle != 0)
        {
            return;
        }

        Opacity = 0;
        Show();
        UpdateLayout();
        Hide();
        Opacity = 1;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        WindowInterop.ApplyToolbarStyles(hwnd);
        if (PresentationSource.FromVisual(this) is HwndSource source)
        {
            source.AddHook(WndProc);
        }
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == NativePlatform.WmMouseActivate)
        {
            // 点击浮条时不激活窗口（docs/02 §5.2）。
            handled = true;
            return NativePlatform.MaNoActivate;
        }

        return 0;
    }

    private void OnActionClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string tag } ||
            !Enum.TryParse<ToolbarAction>(tag, out var action))
        {
            Trace.TraceWarning($"[toolbar] 未知动作位 tag={((sender as FrameworkElement)?.Tag as string) ?? "<null>"}");
            return;
        }

        Trace.WriteLine(
            $"[toolbar] action={action} textLen={_capturedText.Length} preview={Preview(_capturedText)}");
        ActionRequested?.Invoke(this, new ToolbarActionRequestedEventArgs(action, _capturedText));
        HideToolbar();
    }

    private string BuildKanShanTooltip()
    {
        if (string.IsNullOrEmpty(_capturedText))
        {
            return "看山 · AI 动作占位（尚未取到文本）";
        }

        return $"看山 · AI 动作占位\n已取词：{Preview(_capturedText)}";
    }

    private static string Preview(string text) =>
        text.Length <= 60 ? text : text[..60] + "…";
}
