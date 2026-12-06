using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Zhiwei.Core.Actions;
using Zhiwei.Native;
using Zhiwei.Native.Windows;

namespace Zhiwei.App;

/// <summary>
/// 取词浮条（docs/01 §8 / docs/02 §5）：
/// - 无边框、置顶、不进任务栏；WS_EX_NOACTIVATE + WS_EX_TOOLWINDOW，永不激活；
/// - ShowAtCursor(text, plan)：出现在光标右下方 8px，按显示器工作区翻转/夹紧，DPI 感知；
///   链接/路径动作位仅在识别到且可安全执行时出现（docs/01 D-019），其余动作位顺序不变；
/// - 6 个固定动作位，点击只触发 <see cref="ActionRequested"/>，是否隐藏浮条由 App 按执行结果决定；
/// - 执行失败/功能未实现时用窗口内状态层显示轻量提示（不弹 MessageBox、不抢焦点）；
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
    private static readonly TimeSpan StatusAutoHideDelay = TimeSpan.FromSeconds(3);
    private static readonly Brush ErrorStatusBrush = CreateFrozenBrush(0xFF, 0xB4, 0xB4);
    private static readonly Brush InfoStatusBrush = CreateFrozenBrush(0xD8, 0xE2, 0xF0);

    private readonly DispatcherTimer _statusTimer;
    private string _capturedText = string.Empty;
    private bool _shown;

    public ToolbarWindow()
    {
        InitializeComponent();
        SourceInitialized += OnSourceInitialized;
        _statusTimer = new DispatcherTimer { Interval = StatusAutoHideDelay };
        _statusTimer.Tick += OnStatusTimerTick;
    }

    /// <summary>浮条动作位被点击。</summary>
    public event EventHandler<ToolbarActionRequestedEventArgs>? ActionRequested;

    /// <summary>最近一次取词文本（浮条本身不展示正文，仅用于看山 tooltip 与后续动作）。</summary>
    public string CapturedText => _capturedText;

    /// <summary>是否已通过 ShowAtCursor 显示。</summary>
    public bool IsShown => _shown;

    /// <summary>链接/路径动作位当前是否显示（识别到可执行的链接或路径时为 true）。</summary>
    public bool IsLinkOrPathAvailable => LinkOrPathButton.Visibility == Visibility.Visible;

    /// <summary>在光标右下方显示浮条；已显示时只重新定位并更新文本与动作位。</summary>
    /// <param name="text">选区文本。</param>
    /// <param name="plan">识别/动作计划；null 表示没有可执行的链接或路径。</param>
    public void ShowAtCursor(string text, ActionPlan? plan = null)
    {
        _capturedText = text ?? string.Empty;
        KanShanButton.ToolTip = BuildKanShanTooltip();
        ApplyActionPlan(plan);
        HideStatus();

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
            $"rect=({target.X},{target.Y},{target.Width},{target.Height}) textLen={_capturedText.Length} " +
            $"linkOrPath={IsLinkOrPathAvailable}");
    }

    /// <summary>
    /// 在浮条内显示一条轻量状态文字（覆盖动作位），到时自动隐藏；用于动作失败或功能未实现。
    /// 不弹 MessageBox、不激活窗口、不抢焦点。
    /// </summary>
    public void ShowStatus(string message, bool isError = false, TimeSpan? autoHideAfter = null)
    {
        if (string.IsNullOrWhiteSpace(message) || !IsVisible)
        {
            return;
        }

        StatusText.Text = message.Trim();
        StatusText.Foreground = isError ? ErrorStatusBrush : InfoStatusBrush;
        StatusPanel.Visibility = Visibility.Visible;
        _statusTimer.Stop();
        _statusTimer.Interval = autoHideAfter ?? StatusAutoHideDelay;
        _statusTimer.Start();
        Trace.WriteLine($"[toolbar] status shown error={isError} textLen={StatusText.Text.Length}");
    }

    /// <summary>隐藏浮条（不激活任何窗口）。</summary>
    public void HideToolbar()
    {
        _statusTimer.Stop();
        HideStatus();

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

        // 是否隐藏浮条由 App 根据执行结果决定：执行成功/打开页面时隐藏，失败或功能开发中则显示状态。
        ActionRequested?.Invoke(this, new ToolbarActionRequestedEventArgs(action, _capturedText));
    }

    /// <summary>应用识别/动作计划：决定链接/路径动作位是否出现（其余动作位顺序与数量固定）。</summary>
    private void ApplyActionPlan(ActionPlan? plan)
    {
        var hasAction = plan?.HasShellAction == true;
        LinkOrPathButton.Visibility = hasAction ? Visibility.Visible : Visibility.Collapsed;
        LinkOrPathColumn.Width = hasAction ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        LinkOrPathButton.ToolTip = hasAction ? BuildLinkOrPathTooltip(plan!) : "打开链接 / 路径";
    }

    private static string BuildLinkOrPathTooltip(ActionPlan plan)
    {
        var target = plan.TargetDisplayText ?? "选中内容";
        return plan.ShellAction?.Kind switch
        {
            ShellActionKind.OpenUrl => $"打开链接：{target}",
            ShellActionKind.RevealPath => $"定位文件：{target}",
            _ => $"打开路径：{target}",
        };
    }

    private void HideStatus()
    {
        _statusTimer.Stop();
        StatusPanel.Visibility = Visibility.Collapsed;
        StatusText.Text = string.Empty;
    }

    private void OnStatusTimerTick(object? sender, EventArgs e)
    {
        _statusTimer.Stop();
        Trace.WriteLine("[toolbar] status auto hide");
        HideToolbar();
    }

    private static Brush CreateFrozenBrush(byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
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
