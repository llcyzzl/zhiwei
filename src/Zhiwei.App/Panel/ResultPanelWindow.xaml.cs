using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Zhiwei.App.Panel.Cards;
using Zhiwei.Native.Windows;

namespace Zhiwei.App.Panel;

/// <summary>
/// 划词结果面板：无边框圆角浮层，按 <see cref="PanelMode"/> 承载词典/翻译、知乎搜索、问知乎三张卡片。
/// 窗口为激活式窗口：打开时抢焦点（便于 Esc / Ctrl+C），失活 120 ms 后自动关闭并把焦点还给原窗口。
/// </summary>
public sealed partial class ResultPanelWindow : Window
{
    private const int PanelWidthDip = 420;
    private const int InitialPanelHeightDip = 240;
    private const int ShadowMarginDip = 12;
    private const int AnchorGapDip = 8;
    private const int DeactivateCloseDelayMs = 120;
    private const int AnimationDurationMs = 120;
    private const double PhysicalTolerancePixels = 2.0;

    private readonly ResultPanelDependencies _dependencies;
    private readonly TranslateCard _translateCard;
    private readonly SearchCard _searchCard;
    private readonly AskZhihuCard _askZhihuCard;
    private readonly FrameworkElement[] _allCards;

    private IPanelCard? _activeCard;
    private PanelMode _mode = PanelMode.Translate;
    private string _text = string.Empty;
    private Action? _onClosed;
    private bool _isShowing;
    private bool _closed;
    private bool _positioned;

    private PixelPoint _anchor;
    private PixelRect _workArea;
    private PixelRect _expectedWindowRect;
    private int _dpi = 96;
    private bool _closeCleanupDone;

    public ResultPanelWindow(ResultPanelDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        _dependencies = dependencies;

        InitializeComponent();

        _translateCard = new TranslateCard(dependencies);
        _searchCard = new SearchCard(dependencies);
        _askZhihuCard = new AskZhihuCard(dependencies);
        _allCards = [_translateCard, _searchCard, _askZhihuCard];

        foreach (var card in _allCards)
        {
            card.Visibility = Visibility.Collapsed;
            CardHost.Children.Add(card);
        }

        _askZhihuCard.CopyTextChanged += OnActiveCardCopyTextChanged;
        _askZhihuCard.AutoScrollRequested += OnAskAutoScrollRequested;

        UpdateHeader();
        UpdateCopyButtonState();
    }

    /// <summary>面板当前是否处于显示状态。</summary>
    public bool IsShowingPanel => _isShowing;

    /// <summary>
    /// 截图验收（--panel-capture）期间抑制「失焦自动关闭」，避免等网络内容时被用户切走焦点导致面板提前关闭。
    /// </summary>
    internal bool SuppressDeactivateClose { get; set; }

    /// <summary>
    /// 绑定划词文本与模式、加载对应卡片并显示面板。
    /// 每个窗口实例只应显示一次；关闭后需创建新实例。
    /// </summary>
    public void ShowPanel(string text, PanelMode mode, Action? onClosed = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (_closed)
        {
            throw new InvalidOperationException("面板已关闭，请创建新的 ResultPanelWindow 实例。");
        }

        _text = text;
        _mode = mode;
        _onClosed = onClosed;

        UpdateHeader();
        SelectCard(mode);

        if (!_isShowing)
        {
            _isShowing = true;
            PositionPanelAtCursor();
            Show();
            UpdateLayout();
            CorrectPhysicalPosition();
        }

        _ = LoadActiveCardAsync();
        Activate();
        _activeCard?.FocusContent();
        PlayEntranceAnimation();
    }

    /// <summary>关闭面板（触发 <see cref="Window.Closing"/> 中的回调与清理）。</summary>
    public void ClosePanel()
    {
        if (!_isShowing)
        {
            return;
        }

        _isShowing = false;
        Close();
    }

    private async Task LoadActiveCardAsync()
    {
        var card = _activeCard;
        if (card is null)
        {
            return;
        }

        try
        {
            await card.LoadAsync(_text);
        }
        catch (OperationCanceledException)
        {
            // 关闭/切换模式导致的取消属于正常流程。
        }
        catch (Exception exception)
        {
            // 卡片契约是自行吞咽异常；这里只做最后兜底，避免 async void 边界崩溃。
            Trace.TraceError($"ResultPanelWindow: 卡片加载失败 {exception}");
        }
    }

    private void SelectCard(PanelMode mode)
    {
        _translateCard.Visibility = mode == PanelMode.Translate ? Visibility.Visible : Visibility.Collapsed;
        _searchCard.Visibility = mode == PanelMode.Search ? Visibility.Visible : Visibility.Collapsed;
        _askZhihuCard.Visibility = mode == PanelMode.AskZhihu ? Visibility.Visible : Visibility.Collapsed;

        _activeCard = mode switch
        {
            PanelMode.Search => _searchCard,
            PanelMode.AskZhihu => _askZhihuCard,
            _ => _translateCard,
        };

        UpdateCopyButtonState();
    }

    private void UpdateHeader()
    {
        switch (_mode)
        {
            case PanelMode.Search:
                ModeBadgeText.Text = "搜";
                HeaderTitleText.Text = "知乎搜索";
                break;
            case PanelMode.AskZhihu:
                ModeBadgeText.Text = "问";
                HeaderTitleText.Text = "问知乎";
                break;
            default:
                ModeBadgeText.Text = "译";
                HeaderTitleText.Text = "翻译";
                break;
        }
    }

    private void UpdateCopyButtonState()
    {
        var visible = _mode == PanelMode.AskZhihu
            && _dependencies.CopyToClipboard is not null
            && _activeCard?.CopyText is { Length: > 0 };
        HeaderCopyButton.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }

    private void PlayEntranceAnimation()
    {
        if (!SystemParameters.ClientAreaAnimation)
        {
            return;
        }

        var duration = TimeSpan.FromMilliseconds(AnimationDurationMs);
        var easing = new QuadraticEase { EasingMode = EasingMode.EaseOut };

        BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, duration) { EasingFunction = easing });

        var scale = new DoubleAnimation(0.98, 1.0, duration) { EasingFunction = easing };
        PanelScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, scale);
        PanelScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, scale);
    }

    /// <summary>按鼠标位置把面板放到光标右下 +8,+8；越界时向上/向左翻转并夹紧工作区。</summary>
    private void PositionPanelAtCursor()
    {
        if (!DisplayInfo.TryGetCursorPosition(out var cursor))
        {
            // 拿不到光标：保持 Windows 的默认位置（窗口仍可用）。
            return;
        }

        var workArea = DisplayInfo.GetWorkArea(cursor);
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        var dpi = DisplayInfo.GetDpiForWindow(hwnd);
        if (dpi <= 0)
        {
            dpi = 96;
        }

        // 先按“估计 DPI”粗定位，把窗口挪到光标所在显示器，之后读到的 DPI 才是该屏的真实 DPI（PerMonitorV2）。
        var coarseContentRect = ToolbarPlacement.Calculate(
            cursor,
            workArea,
            PanelWidthDip,
            InitialPanelHeightDip,
            AnchorGapDip,
            dpi);
        WindowInterop.SetPositionNoActivate(hwnd, ExpandToWindowRect(coarseContentRect, dpi), show: false);

        dpi = DisplayInfo.GetDpiForWindow(hwnd);
        if (dpi <= 0)
        {
            dpi = 96;
        }

        _anchor = cursor;
        _workArea = workArea;
        _dpi = dpi;

        var contentRect = ToolbarPlacement.Calculate(
            cursor,
            workArea,
            PanelWidthDip,
            InitialPanelHeightDip,
            AnchorGapDip,
            dpi);
        _expectedWindowRect = ClampWindowRect(ExpandToWindowRect(contentRect, dpi), workArea);

        ApplyDipPosition(_expectedWindowRect, dpi);
        _positioned = true;
    }

    private static PixelRect ExpandToWindowRect(PixelRect contentRect, int dpi)
    {
        if (dpi <= 0)
        {
            dpi = 96;
        }

        var margin = (int)Math.Round(ShadowMarginDip * (dpi / 96.0), MidpointRounding.AwayFromZero);
        return new PixelRect(
            contentRect.X - margin,
            contentRect.Y - margin,
            contentRect.Width + (margin * 2),
            contentRect.Height + (margin * 2));
    }

    private static PixelRect ClampWindowRect(PixelRect rect, PixelRect workArea)
    {
        var x = rect.X;
        var y = rect.Y;
        var width = Math.Min(rect.Width, workArea.Width);
        var height = Math.Min(rect.Height, workArea.Height);

        if (x + width > workArea.Right)
        {
            x = workArea.Right - width;
        }

        if (y + height > workArea.Bottom)
        {
            y = workArea.Bottom - height;
        }

        x = Math.Max(workArea.X, x);
        y = Math.Max(workArea.Y, y);

        return new PixelRect(x, y, width, height);
    }

    private void ApplyDipPosition(PixelRect physicalRect, int dpi)
    {
        if (dpi <= 0)
        {
            dpi = 96;
        }

        Left = physicalRect.X * 96.0 / dpi;
        Top = physicalRect.Y * 96.0 / dpi;
    }

    /// <summary>
    /// Show 之后做一次物理像素级校验：WPF 的 DIP→物理换算在混合 DPI 下可能有偏差，
    /// 用实测窗口矩形重新夹紧，必要时用 Win32 定位校正（尺寸取实测值，避免与 SizeToContent 抢尺寸）。
    /// </summary>
    private void CorrectPhysicalPosition()
    {
        if (!_positioned)
        {
            return;
        }

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == 0)
        {
            return;
        }

        if (!DisplayInfo.TryGetWindowRect(hwnd, out var actual))
        {
            return;
        }

        var targetX = _expectedWindowRect.X;
        var targetY = _expectedWindowRect.Y;

        if (targetX + actual.Width > _workArea.Right)
        {
            targetX = _workArea.Right - actual.Width;
        }

        if (targetY + actual.Height > _workArea.Bottom)
        {
            targetY = _workArea.Bottom - actual.Height;
        }

        targetX = Math.Max(_workArea.X, targetX);
        targetY = Math.Max(_workArea.Y, targetY);

        if (Math.Abs(actual.X - targetX) <= PhysicalTolerancePixels
            && Math.Abs(actual.Y - targetY) <= PhysicalTolerancePixels)
        {
            return;
        }

        ApplyDipPosition(new PixelRect(targetX, targetY, actual.Width, actual.Height), _dpi);

        if (!DisplayInfo.TryGetWindowRect(hwnd, out var afterDip))
        {
            return;
        }

        if (Math.Abs(afterDip.X - targetX) <= PhysicalTolerancePixels
            && Math.Abs(afterDip.Y - targetY) <= PhysicalTolerancePixels)
        {
            return;
        }

        WindowInterop.SetPositionNoActivate(
            hwnd,
            new PixelRect(targetX, targetY, afterDip.Width, afterDip.Height),
            show: false);
    }

    private void StopCards()
    {
        foreach (var card in _allCards)
        {
            try
            {
                ((IPanelCard)card).Stop();
            }
            catch (Exception exception)
            {
                Trace.TraceError($"ResultPanelWindow: 停止卡片失败 {exception}");
            }
        }
    }

    private void OnWindowSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (!_isShowing || !_positioned)
        {
            return;
        }

        // 内容自适应变高时保持面板可见（夹紧到工作区内）。
        CorrectPhysicalPosition();
    }

    private async void OnWindowDeactivated(object? sender, EventArgs e)
    {
        if (!_isShowing || SuppressDeactivateClose)
        {
            return;
        }

        // 延迟 120 ms，避免刚打开时因焦点切换抖动被立刻关掉。
        await Task.Delay(DeactivateCloseDelayMs);

        if (!_isShowing || IsActive)
        {
            return;
        }

        ClosePanel();
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            ClosePanel();
            return;
        }

        if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            _ = CopyActiveCardAsync();
        }
    }

    private async Task CopyActiveCardAsync()
    {
        var text = _activeCard?.CopyText;
        if (string.IsNullOrEmpty(text) || _dependencies.CopyToClipboard is null)
        {
            return;
        }

        if (HeaderCopyButton.Visibility == Visibility.Visible)
        {
            await PanelText.CopyWithFeedbackAsync(HeaderCopyButton, _dependencies.CopyToClipboard, text);
        }
        else
        {
            await PanelText.CopySilentlyAsync(_dependencies.CopyToClipboard, text);
        }
    }

    private async void OnHeaderCopyClicked(object sender, RoutedEventArgs e)
    {
        await CopyActiveCardAsync();
    }

    private void OnHeaderCloseClicked(object sender, RoutedEventArgs e)
    {
        ClosePanel();
    }

    private void OnActiveCardCopyTextChanged(object? sender, EventArgs e)
    {
        UpdateCopyButtonState();
    }

    private void OnAskAutoScrollRequested(object? sender, EventArgs e)
    {
        if (!_isShowing)
        {
            return;
        }

        // 等布局完成后再滚动，避免使用过期的 ExtentHeight。
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(TryAutoScrollToEnd));
    }

    private void TryAutoScrollToEnd()
    {
        if (!_isShowing)
        {
            return;
        }

        if (ContentScroll.ScrollableHeight <= 0)
        {
            return;
        }

        // 用户主动上翻时不打断阅读；接近底部（32 px 内）才跟随。
        if (ContentScroll.VerticalOffset >= ContentScroll.ScrollableHeight - 32)
        {
            ContentScroll.ScrollToEnd();
        }
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        // 关闭清理只跑一次：ClosePanel 先把 _isShowing 置 false，因此这里不能用它当门闩。
        _isShowing = false;
        RunCloseCleanup();
    }

    private void RunCloseCleanup()
    {
        if (_closeCleanupDone)
        {
            return;
        }

        _closeCleanupDone = true;

        StopCards();

        try
        {
            _dependencies.RestoreForegroundFocus?.Invoke();
        }
        catch (Exception exception)
        {
            Trace.TraceError($"ResultPanelWindow: 还原焦点失败 {exception}");
        }

        var onClosed = _onClosed;
        _onClosed = null;
        if (onClosed is null)
        {
            return;
        }

        try
        {
            onClosed();
        }
        catch (Exception exception)
        {
            Trace.TraceError($"ResultPanelWindow: onClosed 回调失败 {exception}");
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _closed = true;
        _isShowing = false;
        RunCloseCleanup();
        _askZhihuCard.CopyTextChanged -= OnActiveCardCopyTextChanged;
        _askZhihuCard.AutoScrollRequested -= OnAskAutoScrollRequested;
    }
}
