using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Zhiwei.App.Panel;
using Zhiwei.App.Services;
using Zhiwei.Core;
using Zhiwei.Core.Actions;
using Zhiwei.Core.Contracts;
using Zhiwei.Native;
using Zhiwei.Native.Clipboard;
using Zhiwei.Native.Hooks;
using Zhiwei.Native.Input;
using Zhiwei.Native.Selection;
using Zhiwei.Native.Windows;

namespace Zhiwei.App;

/// <summary>
/// 应用编排（取词 + 浮条骨架第一片）：
/// - 启动默认不显示主窗口，常驻低层鼠标钩子（WH_MOUSE_LL）；
/// - 拖选（&gt; 6px）或双击选词 → 剪贴板兜底取词（备份 → Ctrl+Insert/Ctrl+C → 读取 → 恢复）
///   → 浮条显示在光标右下方；
/// - Esc / 点击浮条外部隐藏；浮条带 WS_EX_NOACTIVATE，不抢焦点；
/// - --show-main 显示手动测试窗口；--smoke-test 自动冒烟自检（输出 [smoke] 行，退出码非 0 表示失败）。
/// </summary>
public partial class App : Application
{
    private const string ShowMainArgument = "--show-main";
    private const string SmokeTestArgument = "--smoke-test";
    private const string PanelDemoArgument = "--panel-demo";
    private const string PanelCaptureArgument = "--panel-capture";
    private const string ShowSettingsArgument = "--show-settings";
    private const int MouseHideGraceMs = 250;
    private static readonly TimeSpan SmokeTimeout = TimeSpan.FromSeconds(5);

    private readonly ClipboardService _clipboard = new();
    private readonly UiaSelectionCapture _uiaSelection = new();
    private readonly SelectionActionPlanner _actionPlanner = new();
    private readonly IShellLauncher _shellLauncher = new ShellLauncher();
    private readonly AppServices _services = new();
    private MouseHookService? _mouseHook;
    private EscapeHookService? _escapeHook;
    private ToolbarWindow? _toolbar;
    private MainWindow? _mainWindow;
    private ResultPanelWindow? _panel;
    private nint _panelPreviousForeground;
    private ActionPlan _currentPlan = ActionPlan.Empty;
    private long _toolbarShownAt;
    private int _captureInProgress;
    private bool _smokeTest;
    private bool _shuttingDown;
    private TrayIcon? _tray;
    private nint _trayIconHandle;
    private HwndSource? _trayHookSource;
    private HwndSourceHook? _trayHook;
    private Mutex? _instanceMutex;
    private EventWaitHandle? _instanceActivation;
    private Thread? _instanceListener;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        AttachTraceFileIfRequested();

        var showMain = HasArgument(e.Args, ShowMainArgument);
        _smokeTest = HasArgument(e.Args, SmokeTestArgument);
        if (_smokeTest)
        {
            NativePlatform.TryAttachParentConsole();
        }

        // 单实例：二次启动只通知已有实例显示主窗口，然后立即退出。
        // 冒烟/截图等自动化参数允许并存，避免与正在运行的实例互相干扰。
        if (!_smokeTest
            && !HasArgument(e.Args, PanelCaptureArgument)
            && !TryStartSingleInstance())
        {
            Shutdown(0);
            return;
        }

        _toolbar = new ToolbarWindow();
        _toolbar.ActionRequested += OnToolbarActionRequested;
        _toolbar.IsVisibleChanged += OnToolbarVisibilityChanged;
        _toolbar.Prewarm();

        CreateMouseHook();
        CreateEscapeHook();
        CreateTrayIcon();

        if (showMain)
        {
            ShowMainWindow();
        }

        if (_smokeTest)
        {
            _ = RunSmokeTestAsync();
        }
        else
        {
            Trace.WriteLine("[app] zhiwei started (hidden)。用 --show-main 打开手动测试窗口。");
        }

        // 手动验收用：--panel-demo=<translate|search|ask> 在光标处打开结果面板（发布版也可用，纯本地演示文本）。
        var panelDemo = GetArgumentValue(e.Args, PanelDemoArgument);
        if (!_smokeTest && !string.IsNullOrWhiteSpace(panelDemo))
        {
            Dispatcher.BeginInvoke(new Action(() => ShowPanelDemo(panelDemo)), DispatcherPriority.ApplicationIdle);
        }

        // 开发/验收用：--panel-capture=<png> 把结果面板渲染成截图；--show-settings 打开设置窗口。
        // 具体实现位于可选文件（Panel/PanelCapture.cs、Settings/App.Settings.cs），未实现时调用会被编译器移除。
        var panelCapture = GetArgumentValue(e.Args, PanelCaptureArgument);
        if (!_smokeTest && !string.IsNullOrWhiteSpace(panelCapture))
        {
            Dispatcher.BeginInvoke(
                new Action(() => RunPanelCapture(panelCapture)),
                DispatcherPriority.ApplicationIdle);
        }
        else if (!_smokeTest && HasArgument(e.Args, ShowSettingsArgument))
        {
            Dispatcher.BeginInvoke(new Action(() => ShowSettingsWindow()), DispatcherPriority.ApplicationIdle);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _shuttingDown = true;

        // 先撤托盘图标（依赖浮条窗口句柄，须在窗口关闭前处理）。
        try
        {
            if (_trayHookSource is not null && _trayHook is not null)
            {
                _trayHookSource.RemoveHook(_trayHook);
            }

            _tray?.Dispose();
            _tray = null;
            TrayIcon.DestroyIcon(_trayIconHandle);
            _trayIconHandle = 0;
        }
        catch (Exception ex)
        {
            Trace.TraceError($"[app] tray dispose failed: {ex}");
        }

        try
        {
            if (_toolbar is not null)
            {
                _toolbar.ActionRequested -= OnToolbarActionRequested;
                _toolbar.IsVisibleChanged -= OnToolbarVisibilityChanged;
                _toolbar.Close();
                _toolbar = null;
            }
        }
        catch (Exception ex)
        {
            Trace.TraceError($"[app] toolbar close failed: {ex}");
        }

        _mouseHook?.Dispose();
        _mouseHook = null;
        _escapeHook?.Dispose();
        _escapeHook = null;

        try
        {
            _panel?.Close();
            _panel = null;
        }
        catch (Exception ex)
        {
            Trace.TraceError($"[app] panel close failed: {ex}");
        }

        try
        {
            _services.Dispose();
        }
        catch (Exception ex)
        {
            Trace.TraceError($"[app] services dispose failed: {ex}");
        }

        try
        {
            _instanceActivation?.Dispose();
            _instanceActivation = null;
            _instanceMutex?.Dispose();
            _instanceMutex = null;
        }
        catch (Exception ex)
        {
            Trace.TraceError($"[app] single-instance dispose failed: {ex}");
        }

        base.OnExit(e);
    }

    // ===================== 启动装配 =====================

    private void CreateMouseHook()
    {
        _mouseHook = new MouseHookService();
        _mouseHook.CaptureRequested += OnCaptureRequested;
        _mouseHook.GlobalMouseDown += OnGlobalMouseDown;
        if (_mouseHook.TryStart(out var error))
        {
            Trace.WriteLine("[hook] WH_MOUSE_LL installed");
        }
        else
        {
            Trace.TraceError($"[hook] WH_MOUSE_LL start failed: {error}");
        }
    }

    private void CreateEscapeHook()
    {
        _escapeHook = new EscapeHookService();
        _escapeHook.EscapePressed += OnEscapePressed;
        if (_escapeHook.TryStart(out var error))
        {
            Trace.WriteLine("[hook] WH_KEYBOARD_LL installed（浮条可见时才拦截 Esc）");
        }
        else
        {
            Trace.TraceError($"[hook] WH_KEYBOARD_LL start failed: {error}");
        }
    }

    private void ShowMainWindow()
    {
        if (_mainWindow is not null)
        {
            if (!_mainWindow.IsVisible)
            {
                _mainWindow.Show();
            }

            if (_mainWindow.WindowState == WindowState.Minimized)
            {
                _mainWindow.WindowState = WindowState.Normal;
            }

            _mainWindow.Activate();
            WindowInterop.TrySetForeground(new WindowInteropHelper(_mainWindow).Handle);
            return;
        }

        _mainWindow = new MainWindow();
        _mainWindow.ManualTestRequested += OnManualTestRequested;
        _mainWindow.Closed += (_, _) =>
        {
            _mainWindow = null;
            if (_shuttingDown)
            {
                return;
            }

            if (_tray is null)
            {
                // 托盘不可用：关闭主窗口即退出，避免留下不可见进程。
                Shutdown();
            }
            else
            {
                Trace.WriteLine("[app] 主窗口关闭：知微仍在托盘运行（右键托盘图标可退出）");
            }
        };
        _mainWindow.Show();
        _mainWindow.Activate();
    }

    // ===================== 单实例 + 系统托盘 =====================

    private const string InstanceMutexName = "Local\\zhiwei.single-instance";
    private const string InstanceActivationName = "Local\\zhiwei.single-instance.activate";
    private const uint TrayMenuOpenMainWindow = 1;
    private const uint TrayMenuOpenSettings = 2;
    private const uint TrayMenuExit = 3;

    /// <summary>获取单实例锁；若已有实例在运行则发出激活信号并返回 false。</summary>
    private bool TryStartSingleInstance()
    {
        try
        {
            _instanceMutex = new Mutex(initiallyOwned: true, InstanceMutexName, out var createdNew);
            if (!createdNew)
            {
                _instanceMutex.Dispose();
                _instanceMutex = null;
                using var existing = EventWaitHandle.OpenExisting(InstanceActivationName);
                existing.Set();
                Trace.WriteLine("[instance] 已有实例在运行，已请求其显示主窗口，本实例退出。");
                return false;
            }

            _instanceActivation = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceActivationName);
            _instanceListener = new Thread(InstanceListenerLoop)
            {
                IsBackground = true,
                Name = "zhiwei-instance-activation",
            };
            _instanceListener.Start();
            Trace.WriteLine("[instance] 单实例锁已获取");
            return true;
        }
        catch (Exception ex)
        {
            // 取不到锁（如受限环境）时按多实例继续，不阻断产品功能。
            Trace.TraceWarning($"[instance] 单实例初始化失败，按多实例继续：{ex.Message}");
            return true;
        }
    }

    private void InstanceListenerLoop()
    {
        var activation = _instanceActivation;
        if (activation is null)
        {
            return;
        }

        while (!_shuttingDown)
        {
            try
            {
                if (!activation.WaitOne(1000))
                {
                    continue;
                }
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch (Exception ex)
            {
                Trace.TraceWarning($"[instance] 等待激活信号失败：{ex.Message}");
                return;
            }

            try
            {
                Dispatcher.BeginInvoke(new Action(ShowMainWindow));
            }
            catch (Exception ex)
            {
                Trace.TraceWarning($"[instance] 激活主窗口失败：{ex.Message}");
                return;
            }
        }
    }

    /// <summary>创建系统托盘图标（左键显示主窗口、右键弹菜单）。</summary>
    private void CreateTrayIcon()
    {
        if (!NativePlatform.IsWindows || _toolbar is null || _tray is not null)
        {
            return;
        }

        try
        {
            var hwnd = new WindowInteropHelper(_toolbar).Handle;
            if (hwnd == 0)
            {
                Trace.TraceWarning("[tray] 浮条窗口句柄尚未创建，跳过托盘图标");
                return;
            }

            var executablePath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(executablePath))
            {
                _trayIconHandle = TrayIcon.LoadExecutableIcon(executablePath);
            }

            _tray = new TrayIcon(hwnd, TrayIcon.DefaultCallbackMessage, _trayIconHandle, "知微 zhiwei · 划词即问");
            _trayHookSource = HwndSource.FromHwnd(hwnd);
            if (_trayHookSource is not null)
            {
                _trayHook = OnTrayWndMessage;
                _trayHookSource.AddHook(_trayHook);
            }

            if (!_tray.Show())
            {
                _tray.Dispose();
                _tray = null;
                Trace.TraceWarning("[tray] 托盘图标创建失败，关闭主窗口将退出程序");
            }
        }
        catch (Exception ex)
        {
            Trace.TraceError($"[tray] 创建托盘图标异常：{ex}");
            _tray = null;
        }
    }

    private nint OnTrayWndMessage(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (_tray is null || msg != _tray.CallbackMessage)
        {
            return 0;
        }

        handled = true;
        switch (TrayIcon.GetNotificationKind(lParam))
        {
            case TrayNotificationKind.Activate:
                _tray?.SetToolTip("知微 zhiwei · 划词即问");
                ShowMainWindow();
                break;

            case TrayNotificationKind.ContextMenu:
                ShowTrayMenu(hwnd);
                break;
        }

        return 0;
    }

    private void ShowTrayMenu(nint ownerHwnd)
    {
        var itemIds = new List<TrayMenuItem>
        {
            new(TrayMenuOpenMainWindow, "打开知微", IsDefault: true),
            new(TrayMenuOpenSettings, "设置…"),
            new(0, string.Empty, IsSeparator: true),
            new(TrayMenuExit, "退出"),
        };

        var selected = TrayIcon.ShowContextMenu(ownerHwnd, itemIds);
        switch (selected)
        {
            case TrayMenuOpenMainWindow:
                ShowMainWindow();
                break;

            case TrayMenuOpenSettings:
                ShowSettingsWindow();
                break;

            case TrayMenuExit:
                _shuttingDown = true;
                Shutdown();
                break;
        }
    }

    // ===================== 取词流水线 =====================

    private void OnCaptureRequested(object? sender, CaptureRequestedEventArgs e)
    {
        if (Interlocked.Exchange(ref _captureInProgress, 1) == 1)
        {
            Trace.WriteLine("[capture] skipped: previous capture still running");
            return;
        }

        Trace.WriteLine(
            $"[capture] gesture={e.Trigger} anchor=({e.Anchor.X},{e.Anchor.Y}) foregroundPid={e.ForegroundProcessId}");

        _ = Task.Run(() =>
        {
            CaptureOutcome outcome;
            var plan = ActionPlan.Empty;
            try
            {
                // 主路径：UIA TextPattern（只读、不碰剪贴板、250ms 软预算）。
                var uia = _uiaSelection.TryCapture();
                if (uia.IsSuccess)
                {
                    plan = _actionPlanner.Plan(uia.Text);
                    outcome = new CaptureOutcome(true, uia.Text, SelectionSource.UiaTextPattern, null, true);
                    Trace.WriteLine(
                        $"[capture] source=uia chars={uia.Text.Length} diag={uia.Diagnostic}");
                }
                else if (uia.Failure == UiaSelectionFailureReason.PasswordField)
                {
                    // 密码框：绝不回退剪贴板（避免读取/扰动密码内容）。
                    outcome = new CaptureOutcome(false, string.Empty, SelectionSource.UiaTextPattern, ErrorCodes.SelectionEmpty, true);
                    Trace.TraceWarning("[capture] source=uia password field → 放弃取词");
                }
                else
                {
                    Trace.WriteLine(
                        $"[capture] source=uia unavailable failure={uia.Failure} diag={uia.Diagnostic}; fallback to clipboard");
                    var result = _clipboard.CaptureSelectionText();
                    if (result.IsSuccess)
                    {
                        // 识别 + 路径存在性校验都在后台线程完成，UI 线程只应用结果（避免卡住浮条）。
                        plan = _actionPlanner.Plan(result.Text);
                        outcome = new CaptureOutcome(true, result.Text, SelectionSource.ClipboardSimulation, null, result.Restored);
                    }
                    else
                    {
                        outcome = new CaptureOutcome(
                            false, string.Empty, SelectionSource.ClipboardSimulation, MapCaptureStatus(result.Status), result.Restored);
                    }
                }
            }
            catch (Exception ex)
            {
                Trace.TraceError($"[capture] unexpected failure: {ex}");
                outcome = new CaptureOutcome(false, string.Empty, SelectionSource.ClipboardSimulation, ErrorCodes.CaptureFailed, true);
            }
            finally
            {
                Interlocked.Exchange(ref _captureInProgress, 0);
            }

            if (!Dispatcher.HasShutdownStarted)
            {
                Dispatcher.BeginInvoke(new Action(() => OnCaptureCompleted(outcome, plan)));
            }
        });
    }

    private void OnCaptureCompleted(CaptureOutcome outcome, ActionPlan plan)
    {
        if (_shuttingDown)
        {
            return;
        }

        if (outcome.Success)
        {
            ShowToolbar(outcome.Text, plan);
            if (outcome.Source == SelectionSource.ClipboardSimulation && !outcome.Restored)
            {
                Trace.TraceWarning(
                    $"[capture] {ErrorCodes.ClipboardRestoreFailed}: 采集期间剪贴板被其他程序改写，已跳过恢复以免覆盖新内容");
            }

            var sourceName = outcome.Source == SelectionSource.UiaTextPattern ? "UIA 直读" : "剪贴板兜底";
            _mainWindow?.SetStatus(
                $"已取词 {outcome.Text.Length} 字（{sourceName}），浮条已显示（链接/路径动作位：{(plan.HasShellAction ? "显示" : "不显示")}）；" +
                "按 Esc 或点击浮条外部隐藏。");
            return;
        }

        var code = outcome.ErrorCode ?? ErrorCodes.CaptureFailed;
        Trace.TraceWarning($"[capture] failed code={code} source={outcome.Source}");
        _mainWindow?.SetStatus($"取词失败：{code}", isError: true);
    }

    private static string MapCaptureStatus(ClipboardCaptureStatus status) => status switch
    {
        ClipboardCaptureStatus.ClipboardBusy => ErrorCodes.ClipboardBusy,
        ClipboardCaptureStatus.SelectionEmpty => ErrorCodes.SelectionEmpty,
        ClipboardCaptureStatus.CopyNotReceived => ErrorCodes.CaptureFailed,
        ClipboardCaptureStatus.ReadFailed => ErrorCodes.CaptureFailed,
        _ => ErrorCodes.CaptureFailed,
    };

    // ===================== 浮条显示 / 隐藏 =====================

    private void ShowToolbar(string text, ActionPlan? plan = null)
    {
        if (_toolbar is null)
        {
            return;
        }

        _currentPlan = plan ?? ActionPlan.Empty;
        _toolbar.ShowAtCursor(text, _currentPlan);
        _toolbarShownAt = Environment.TickCount64;
    }

    private void OnToolbarVisibilityChanged(object? sender, DependencyPropertyChangedEventArgs e)
    {
        var visible = e.NewValue is true;
        if (_escapeHook is not null)
        {
            // 只有浮条可见时才拦截 Esc，其余时间 Esc 保持系统默认行为。
            _escapeHook.Enabled = visible;
        }

        Trace.WriteLine($"[toolbar] {(visible ? "shown" : "hidden")}");
    }

    private void OnGlobalMouseDown(object? sender, GlobalMouseDownEventArgs e)
    {
        // 钩子回调在后台线程触发：先做廉价过滤，再切回 UI 线程判断窗口状态。
        if (_toolbar is null || !_toolbar.IsVisible)
        {
            return;
        }

        if (Environment.TickCount64 - _toolbarShownAt < MouseHideGraceMs)
        {
            // 触发浮条弹出的那次 mouse-up 附近不隐藏，避免“刚出现就被收掉”。
            return;
        }

        if (e.IsOwnProcess && _toolbar.ContainsScreenPoint(e.Point))
        {
            // 点击浮条自身：交给动作按钮处理。
            return;
        }

        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_toolbar is null || !_toolbar.IsVisible)
            {
                return;
            }

            _toolbar.HideToolbar();
            Trace.WriteLine($"[toolbar] hidden by outside click at ({e.Point.X},{e.Point.Y})");
        }));
    }

    private void OnEscapePressed(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_toolbar is null || !_toolbar.IsVisible)
            {
                return;
            }

            _toolbar.HideToolbar();
            Trace.WriteLine("[toolbar] hidden by Esc");
        }));
    }

    // ===================== 手动测试入口 =====================

    private void OnManualTestRequested(object? sender, EventArgs e) => ShowTestToolbar();

    /// <summary>手动测试：在光标右下方显示取词浮条（与真实取词走同一条显示路径）。</summary>
    private void ShowTestToolbar(string? text = null)
    {
        var content = string.IsNullOrWhiteSpace(text)
            ? "手动测试：拖选或双击任意应用里的文字，浮条会出现在光标右下方；Esc / 点击外部隐藏。"
            : text.Trim();
        ShowToolbar(content, _actionPlanner.Plan(content));
        _mainWindow?.SetStatus($"浮条已显示在光标处（{content.Length} 字）；按 Esc 或点击浮条外部隐藏。");
        Trace.WriteLine($"[manual] ShowAtCursor textLen={content.Length}");
    }

    private void OnToolbarActionRequested(object? sender, ToolbarActionRequestedEventArgs e)
    {
        Trace.WriteLine($"[toolbar] action={e.Action} kind={e.Kind} textLen={e.Text.Length}");
        Debug.WriteLine($"[toolbar] action={e.Action} kind={e.Kind} textLen={e.Text.Length}");

        if (e.Action == ToolbarAction.LinkOrPath)
        {
            ExecuteCurrentShellAction();
            return;
        }

        // 「更多」= 打开设置窗口（docs/01 §8.1 设置入口；面板与设置互斥，先收起浮条）。
        if (e.Action == ToolbarAction.More)
        {
            _toolbar?.HideToolbar();
            ShowSettingsWindow();
            return;
        }

        // 结果面板（docs/01 §8.4）：搜索 / 翻译 / 问知乎（含「看山」）统一在光标处打开面板。
        var mode = e.Action switch
        {
            ToolbarAction.Search => PanelMode.Search,
            ToolbarAction.Translate => PanelMode.Translate,
            ToolbarAction.AskZhihu or ToolbarAction.KanShan => PanelMode.AskZhihu,
            _ => (PanelMode?)null,
        };

        if (mode is { } targetMode)
        {
            OpenResultPanel(e.Text, targetMode);
            return;
        }

        // 「更多」等其余动作：保留事件，在浮条内给状态提示；不崩溃、不发起网络请求。
        var name = GetActionDisplayName(e.Action);
        Trace.WriteLine($"[toolbar] action not implemented yet: {e.Action}");
        _toolbar?.ShowStatus($"「{name}」功能开发中");
        _mainWindow?.SetStatus($"「{name}」功能开发中（面板尚未接入，动作未执行）");
    }

    // ===================== 结果面板 =====================

    private void OpenResultPanel(string text, PanelMode mode)
    {
        if (_toolbar is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            _toolbar.ShowStatus("没有可处理的文本", isError: true);
            return;
        }

        try
        {
            _panel ??= CreateResultPanel();
            // 浮条是 WS_EX_NOACTIVATE，点击它不会改变前台窗口；这里记录用户原窗口以便关闭面板后还原焦点。
            _panelPreviousForeground = DisplayInfo.GetForegroundWindow();

            _toolbar.HideToolbar();
            _panel.ShowPanel(text, mode, onClosed: () => Trace.WriteLine($"[panel] closed mode={mode}"));
            _mainWindow?.SetStatus($"面板已打开（{DescribePanelMode(mode)}，{text.Length} 字）");
            Trace.WriteLine($"[panel] opened mode={mode} textLen={text.Length}");
        }
        catch (Exception ex)
        {
            // 面板失败不能让取词主流程崩溃：退回浮条状态提示。
            Trace.TraceError($"[panel] open failed: {ex}");
            _toolbar.ShowStatus("面板打开失败", isError: true);
            _mainWindow?.SetStatus($"面板打开失败：{ex.Message}", isError: true);
        }
    }

    private ResultPanelWindow CreateResultPanel()
    {
        var dependencies = new ResultPanelDependencies(
            Dictionary: _services.Dictionary,
            Translation: _services.Translation,
            Search: _services.ZhihuSearch,
            Answer: _services.ZhihuAnswer,
            OpenUrl: url => _shellLauncher.Launch(new ShellAction(ShellActionKind.OpenUrl, url)),
            RestoreForegroundFocus: RestorePanelPreviousForeground,
            CopyToClipboard: text =>
            {
                if (!_clipboard.TryPutText(text, out var error))
                {
                    Trace.TraceWarning($"[panel] clipboard write failed win32={error}");
                }

                return Task.CompletedTask;
            });

        var panel = new ResultPanelWindow(dependencies);
        // WPF 窗口关闭后不能再次 Show：面板自己会在 Closing 里还原焦点，这里只负责清引用以便下次新建。
        panel.Closed += (_, _) => _panel = null;
        return panel;
    }

    private void RestorePanelPreviousForeground()
    {
        var previous = _panelPreviousForeground;
        _panelPreviousForeground = 0;
        if (previous == 0)
        {
            return;
        }

        if (!WindowInterop.TrySetForeground(previous))
        {
            Trace.WriteLine("[panel] foreground restore skipped (window gone or denied)");
        }
    }

    private static string DescribePanelMode(PanelMode mode) => mode switch
    {
        PanelMode.Search => "搜索",
        PanelMode.Translate => "词典/翻译",
        PanelMode.AskZhihu => "问知乎",
        _ => mode.ToString(),
    };

    /// <summary>执行当前识别到的链接/路径动作（真实 Shell 调用在 <see cref="ShellLauncher"/>）。</summary>
    private void ExecuteCurrentShellAction()
    {
        if (_toolbar is null)
        {
            return;
        }

        if (_currentPlan.ShellAction is not { } action)
        {
            _toolbar.ShowStatus("没有可执行的链接或路径", isError: true);
            Trace.TraceWarning(
                $"[action] LinkOrPath clicked without executable target (textLen={_currentPlan.Recognition.Text.Length})");
            return;
        }

        var result = _shellLauncher.Launch(action);
        if (result.Success)
        {
            // 动作已交给系统 → 立即隐藏浮条（docs/01 §8.4）。
            _toolbar.HideToolbar();
            Trace.WriteLine($"[action] executed kind={action.Kind}");
            _mainWindow?.SetStatus($"已{DescribeShellAction(action.Kind)}；浮条已隐藏。");
            return;
        }

        Trace.TraceWarning(
            $"[action] failed kind={action.Kind} code={result.ErrorCode ?? "<null>"} detail={result.Detail ?? "<null>"}");
        _toolbar.ShowStatus(DescribeLaunchError(result.ErrorCode), isError: true);
        _mainWindow?.SetStatus($"动作执行失败：{result.ErrorCode ?? ErrorCodes.ShellLaunchFailed}", isError: true);
    }

    private static string DescribeLaunchError(string? errorCode) => errorCode switch
    {
        ErrorCodes.PathNotFound => "路径不存在，未执行",
        ErrorCodes.LinkInvalid => "链接协议不受支持，已取消",
        ErrorCodes.InvalidArgument => "没有可执行的目标，已取消",
        _ => "打开失败，已取消",
    };

    private static string DescribeShellAction(ShellActionKind kind) => kind switch
    {
        ShellActionKind.OpenUrl => "在默认浏览器中打开链接",
        ShellActionKind.OpenPath => "打开路径",
        ShellActionKind.RevealPath => "在资源管理器中定位文件（未运行）",
        _ => "执行动作",
    };

    private static string GetActionDisplayName(ToolbarAction action) => action switch
    {
        ToolbarAction.KanShan => "看山",
        ToolbarAction.LinkOrPath => "链接/路径",
        ToolbarAction.Search => "搜索",
        ToolbarAction.Translate => "翻译",
        ToolbarAction.AskZhihu => "知乎",
        ToolbarAction.More => "更多",
        _ => action.ToString(),
    };

    // ===================== 冒烟测试（--smoke-test） =====================

    private async Task RunSmokeTestAsync()
    {
        var exitCode = 0;
        string? failure = null;

        try
        {
            var check = await RunSmokeChecksAsync();
            if (check is not null)
            {
                exitCode = check.Code;
                failure = check.Message;
            }
        }
        catch (Exception ex)
        {
            exitCode = 29;
            failure = ex.ToString();
        }

        if (failure is null)
        {
            LogSmoke("RESULT: PASS");
        }
        else
        {
            LogSmoke($"RESULT: FAIL [{exitCode}] {failure}");
        }

        Trace.Flush();
        Shutdown(exitCode);
    }

    private async Task<SmokeFailure?> RunSmokeChecksAsync()
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

        if (_toolbar is null)
        {
            return new SmokeFailure(29, "ToolbarWindow 未初始化");
        }

        if (_mouseHook is not { IsRunning: true })
        {
            return new SmokeFailure(28, "WH_MOUSE_LL 未安装");
        }

        if (_escapeHook is not { IsRunning: true })
        {
            return new SmokeFailure(28, "WH_KEYBOARD_LL 未安装");
        }

        LogSmoke($"hooks mouse={_mouseHook.IsRunning} escape={_escapeHook.IsRunning}");

        const string sample = "冒烟测试：这是浮条取词文本。";
        LogSmoke("step: show toolbar at cursor");
        ShowTestToolbar(sample);
        if (!await WaitUntilAsync(() => _toolbar.IsVisible, SmokeTimeout))
        {
            return new SmokeFailure(21, "浮条没有显示（IsVisible=false）");
        }

        await Task.Delay(120);

        var hwnd = new WindowInteropHelper(_toolbar).Handle;
        var win32Visible = DisplayInfo.IsWindowVisible(hwnd);
        var styleOk = WindowInterop.HasNoActivateStyle(hwnd);
        var dpi = DisplayInfo.GetDpiForWindow(hwnd);
        DisplayInfo.TryGetWindowRect(hwnd, out var rect);
        var workArea = DisplayInfo.GetWorkArea(new PixelPoint(rect.X, rect.Y));
        var expectedWidth = ScaleDip(ToolbarWindow.ToolbarWidthDip, dpi);
        var expectedHeight = ScaleDip(ToolbarWindow.ToolbarHeightDip, dpi);
        var foreground = DisplayInfo.GetForegroundWindow();
        var inWorkArea = rect.X >= workArea.X &&
                         rect.Y >= workArea.Y &&
                         rect.Right <= workArea.Right &&
                         rect.Bottom <= workArea.Bottom;

        LogSmoke(
            $"hwnd=0x{hwnd:X} win32Visible={win32Visible} exStyleOk={styleOk} dpi={dpi} " +
            $"rect=({rect.X},{rect.Y},{rect.Width},{rect.Height}) expected=({expectedWidth}x{expectedHeight}) " +
            $"workArea=({workArea.X},{workArea.Y},{workArea.Width},{workArea.Height}) foreground=0x{foreground:X}");

        if (hwnd == 0 || !win32Visible)
        {
            return new SmokeFailure(21, "Win32 IsWindowVisible 为 false");
        }

        if (!styleOk)
        {
            return new SmokeFailure(22, "浮条缺少 WS_EX_NOACTIVATE / WS_EX_TOOLWINDOW");
        }

        if (rect.Width != expectedWidth || rect.Height != expectedHeight)
        {
            return new SmokeFailure(23, "浮条尺寸与目标显示器 DPI 不匹配");
        }

        if (!inWorkArea)
        {
            return new SmokeFailure(23, "浮条超出显示器工作区");
        }

        if (foreground == hwnd)
        {
            return new SmokeFailure(24, "浮条抢到了前台焦点");
        }

        if (_toolbar.CapturedText != sample)
        {
            return new SmokeFailure(27, "浮条未记录取词文本");
        }

        LogSmoke("step: action routing (link/path slot visibility)");
        ShowTestToolbar("https://example.com/smoke");
        await Task.Delay(120);
        if (!_toolbar.IsLinkOrPathAvailable)
        {
            return new SmokeFailure(30, "识别到链接但链接/路径动作位未显示");
        }

        ShowTestToolbar(sample);
        await Task.Delay(120);
        if (_toolbar.IsLinkOrPathAvailable)
        {
            return new SmokeFailure(31, "普通文本不应显示链接/路径动作位");
        }

        var missingPath = Path.Combine(Path.GetTempPath(), $"zhiwei-smoke-missing-{Guid.NewGuid():N}.txt");
        ShowTestToolbar(missingPath);
        await Task.Delay(120);
        if (_toolbar.IsLinkOrPathAvailable)
        {
            return new SmokeFailure(32, "不存在的路径不应显示链接/路径动作位");
        }

        ShowTestToolbar(sample);
        await Task.Delay(80);
        LogSmoke(
            $"action routing linkSlot=true plainSlot=false missingPathSlot=false（不执行任何真实动作，仅校验识别/显示分流）");

        LogSmoke("step: mouse hook callback budget (max 1000us)");
        _mouseHook.EnableDiagnostics = true;
        var input = new InputSimulator();
        if (!input.TrySendMouseMoveRelative(1, 1) || !input.TrySendMouseMoveRelative(-1, -1))
        {
            return new SmokeFailure(26, $"SendInput(鼠标移动) 失败 win32={input.LastError}");
        }

        await Task.Delay(120);
        LogSmoke($"mouse hook callbacks={_mouseHook.CallbackCount} maxCallbackUs={_mouseHook.MaxCallbackMicroseconds}");
        if (_mouseHook.CallbackCount == 0)
        {
            return new SmokeFailure(28, "鼠标钩子没有收到注入的移动事件");
        }

        if (_mouseHook.MaxCallbackMicroseconds > 1000)
        {
            return new SmokeFailure(28, $"鼠标钩子回调超过 1ms：{_mouseHook.MaxCallbackMicroseconds}µs");
        }

        LogSmoke("step: Esc hides toolbar");
        if (!input.TrySendEscape())
        {
            return new SmokeFailure(26, $"SendInput(Esc) 失败 win32={input.LastError}");
        }

        if (!await WaitUntilAsync(() => !_toolbar.IsVisible, SmokeTimeout))
        {
            return new SmokeFailure(25, "Esc 没有隐藏浮条");
        }

        LogSmoke("PASS: 显示 → NOACTIVATE/TOOLWINDOW 样式 → DPI/工作区夹紧 → 不抢焦点 → 取词文本 → 动作位识别分流 → 回调 ≤1ms → Esc 隐藏");
        return null;
    }

    // ===================== 工具方法 =====================

    private static bool HasArgument(string[] args, string expected) =>
        args.Any(arg => string.Equals(arg, expected, StringComparison.OrdinalIgnoreCase));

    /// <summary>读取 <c>--name=value</c> 形式的参数值；不存在返回 null。</summary>
    private static string? GetArgumentValue(string[] args, string name)
    {
        var prefix = name + "=";
        foreach (var arg in args)
        {
            if (arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return arg[prefix.Length..];
            }
        }

        return null;
    }

    /// <summary>手动验收面板：<c>--panel-demo=translate|search|ask</c>，用演示文本走真实打开路径。</summary>
    private void ShowPanelDemo(string request)
    {
        var (mode, text) = request.Trim().ToLowerInvariant() switch
        {
            "translate" or "translation" => (PanelMode.Translate, "固态电池的能量密度是传统锂电池的 2-3 倍，但循环寿命和成本仍是量产瓶颈。"),
            "dict" or "word" => (PanelMode.Translate, "resilient"),
            "search" => (PanelMode.Search, "固态电池"),
            "ask" or "zhihu" => (PanelMode.AskZhihu, "固态电池为什么难量产？"),
            _ => ((PanelMode?)null, string.Empty),
        };

        if (mode is { } targetMode)
        {
            OpenResultPanel(text, targetMode);
        }
        else
        {
            Trace.TraceWarning($"[panel-demo] 未知模式：{request}（可用 translate|search|ask）");
            _mainWindow?.SetStatus($"未知面板演示模式：{request}", isError: true);
        }
    }

    /// <summary>
    /// 排查用：设置环境变量 ZHIWEI_TRACE_FILE 后把 Trace 输出追加到文件（默认只进调试器输出）。
    /// 不记录取词正文/密钥；仅用于本地诊断，发布包不需要。
    /// </summary>
    private static void AttachTraceFileIfRequested()
    {
        var path = Environment.GetEnvironmentVariable("ZHIWEI_TRACE_FILE");
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            Trace.Listeners.Add(new TextWriterTraceListener(path));
            Trace.AutoFlush = true;
            Trace.WriteLine($"[trace] file listener attached: {path}");
        }
        catch (Exception ex)
        {
            Trace.TraceError($"[trace] attach file listener failed: {ex}");
        }
    }

    private static int ScaleDip(int dip, int dpi) =>
        (int)Math.Round(dip * (dpi / 96.0), MidpointRounding.AwayFromZero);

    private static async Task<bool> WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        while (Environment.TickCount64 < deadline)
        {
            if (condition())
            {
                return true;
            }

            await Task.Delay(20);
        }

        return condition();
    }

    private static void LogSmoke(string message)
    {
        var line = $"[smoke] {message}";
        Trace.WriteLine(line);
        WriteConsole(line);
    }

    private static void WriteConsole(string line)
    {
        try
        {
            Console.Out.WriteLine(line);
            Console.Out.Flush();
        }
        catch (IOException)
        {
            // 没有附到控制台（例如直接双击 exe）时忽略。
        }
        catch (ObjectDisposedException)
        {
            // 控制台已关闭时忽略。
        }
    }

    private sealed record CaptureOutcome(
        bool Success,
        string Text,
        SelectionSource Source,
        string? ErrorCode,
        bool Restored);

    private sealed record SmokeFailure(int Code, string Message);

    /// <summary>开发验收：把结果面板渲染为 PNG（见 --panel-capture，实现位于 Panel/PanelCapture.cs）。</summary>
    partial void RunPanelCapture(string outputPath);

    /// <summary>打开设置窗口（见 --show-settings，实现位于 Settings/App.Settings.cs）。</summary>
    partial void ShowSettingsWindow();
}
