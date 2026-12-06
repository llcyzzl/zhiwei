using System.Diagnostics;
using System.Text;
using System.Windows.Automation;
using Zhiwei.Native.Interop;

namespace Zhiwei.Native.Selection;

/// <summary>
/// UIA TextPattern 取词主路径（docs/02 §4）：
/// <list type="number">
/// <item>先取 <see cref="AutomationElement.FocusedElement"/>，在该元素及其祖先链上找 TextPattern 并 GetSelection；</item>
/// <item>焦点元素读不到时退化为 <c>GetForegroundWindow</c> → <see cref="AutomationElement.FromHandle"/>，
/// 在控件树中按广度优先查找带 TextPattern 且选区非空的元素；</item>
/// <item>全程在专用 STA 线程执行并带硬超时：UIA 卡死/抛异常时返回结构化失败，不阻塞调用方、不修改剪贴板。</item>
/// </list>
/// 本类只负责“读选区文本”，不归一化、不做黑名单/全屏判断、不改剪贴板，这些属于上层流水线。
/// 每次调用可安全地并发使用（内部不共享可变状态），但单次调用会启动一个后台 STA 线程。
/// </summary>
public sealed class UiaSelectionCapture
{
    /// <summary>默认取词预算（毫秒）。与 docs/02 §4 的「UIA 超时 250ms」一致，并满足任务要求的 ≤300ms。</summary>
    public const int DefaultBudgetMs = 250;

    private const int MinBudgetMs = 20;
    private const int MaxBudgetMs = 2000;
    private const int MaxAncestorDepth = 5;
    private const int MaxForegroundNodes = 200;
    private const int MaxForegroundDepth = 8;
    private const int MaxNotes = 10;

    private readonly int _budgetMs;

    /// <summary>创建一个 UIA 取词器。</summary>
    /// <param name="budgetMs">单次取词预算（毫秒），默认 <see cref="DefaultBudgetMs"/>；超出 [20, 2000] 会被夹取。</param>
    public UiaSelectionCapture(int budgetMs = DefaultBudgetMs)
    {
        _budgetMs = Math.Clamp(budgetMs, MinBudgetMs, MaxBudgetMs);
    }

    /// <summary>当前生效的单次取词预算（毫秒）。</summary>
    public int BudgetMs => _budgetMs;

    /// <summary>
    /// 读取当前选区文本。任何 UIA 异常、超时、密码框都会转成 <see cref="UiaSelectionResult"/> 失败返回，不向调用方抛出。
    /// 不修改剪贴板；建议 App 以单例复用本对象，避免每次取词重复初始化 UIA 客户端。
    /// </summary>
    public UiaSelectionResult TryCapture()
    {
        try
        {
            return TryCaptureCore();
        }
        catch (Exception ex)
        {
            // 最后的兜底：线程创建、事件原语等任何意外异常都不允许抛给调用方。
            Trace.TraceError($"[uia] 取词失败: {ex}");
            return UiaSelectionResult.Fail(UiaSelectionFailureReason.UiaException, $"UIA 异常：{ex.GetType().Name}");
        }
    }

    /// <summary>实际取词实现：专用 STA 线程 + 硬超时；所有异常已收敛为失败结果。</summary>
    private UiaSelectionResult TryCaptureCore()
    {
        if (!OperatingSystem.IsWindows())
        {
            return UiaSelectionResult.Fail(UiaSelectionFailureReason.UiaException, "当前平台不是 Windows");
        }

        var budgetMs = _budgetMs;
        var stopwatch = Stopwatch.StartNew();
        UiaSelectionResult? result = null;
        Exception? thrown = null;
        var done = new ManualResetEventSlim(initialState: false);

        var thread = new Thread(() =>
        {
            try
            {
                result = CaptureCore(stopwatch, budgetMs);
            }
            catch (Exception ex)
            {
                // 兜底：CaptureCore 内部已逐段捕获，这里记录未预期异常，绝不向调用方抛出。
                thrown = ex;
            }
            finally
            {
                done.Set();
            }
        })
        {
            IsBackground = true,
            Name = "zhiwei-uia-capture",
        };

        try
        {
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }
        catch (Exception ex)
        {
            Trace.TraceError($"[uia] 启动 UIA 采集线程失败: {ex}");
            return UiaSelectionResult.Fail(UiaSelectionFailureReason.UiaException, $"启动 STA 线程失败：{ex.GetType().Name}");
        }

        // 预算从进入 TryCapture 开始算，扣掉建线程/SetApartmentState 的耗时，保证总墙钟时间不超过预算。
        var remainingMs = budgetMs - (int)stopwatch.ElapsedMilliseconds;
        if (remainingMs <= 0 || !done.Wait(remainingMs))
        {
            // UIA 可能卡在跨进程 COM 调用里，没有安全的中止手段；线程为后台线程，直接返回失败由上层降级。
            Trace.TraceWarning($"[uia] 超时：budget={budgetMs}ms elapsed={stopwatch.ElapsedMilliseconds}ms");
            return UiaSelectionResult.Fail(UiaSelectionFailureReason.Timeout, $"UIA 超过 {budgetMs}ms 未返回");
        }

        done.Dispose();

        if (thrown is not null)
        {
            Trace.TraceError($"[uia] 未捕获异常: {thrown}");
            return UiaSelectionResult.Fail(UiaSelectionFailureReason.UiaException, $"UIA 异常：{thrown.GetType().Name}");
        }

        return result ?? UiaSelectionResult.Fail(UiaSelectionFailureReason.UiaException, "UIA 线程未返回结果");
    }

    /// <summary>UIA 线程入口：先焦点元素链，再前台窗口控件树；自身不抛异常（各段已捕获）。</summary>
    private static UiaSelectionResult CaptureCore(Stopwatch stopwatch, int budgetMs)
    {
        var state = new CaptureState(stopwatch, budgetMs);

        AutomationElement? focused = null;
        try
        {
            focused = AutomationElement.FocusedElement;
        }
        catch (Exception ex)
        {
            state.AddNote($"FocusedElement:{ex.GetType().Name}");
        }

        if (focused is null)
        {
            state.AddNote("focused=null");
        }
        else
        {
            state.AddNote($"focused={Describe(focused)}");
            var current = focused;
            for (var depth = 0; current is not null && depth <= MaxAncestorDepth; depth++)
            {
                if (TryExtractSelection(current, state, out var success))
                {
                    return success!;
                }

                if (state.TimedOut || state.Expired)
                {
                    state.TimedOut = true;
                    break;
                }

                current = TryGetParent(current, state);
            }
        }

        if (!state.TimedOut && !state.Expired)
        {
            if (TryForegroundWindow(state, out var foregroundSuccess))
            {
                return foregroundSuccess!;
            }
        }
        else
        {
            state.TimedOut = true;
        }

        var failure = state.SawPassword
            ? UiaSelectionFailureReason.PasswordField
            : state.TimedOut
                ? UiaSelectionFailureReason.Timeout
                : state.SawTextPattern
                    ? UiaSelectionFailureReason.NoSelection
                    : focused is null
                        ? UiaSelectionFailureReason.NoFocusedElement
                        : UiaSelectionFailureReason.NoTextPattern;

        var diagnostic = BuildDiagnostic(state);
        if (failure == UiaSelectionFailureReason.Timeout)
        {
            Trace.TraceWarning($"[uia] 失败 reason={failure} {diagnostic}");
        }
        else
        {
            Trace.WriteLine($"[uia] 失败 reason={failure} {diagnostic}");
        }

        return UiaSelectionResult.Fail(failure, diagnostic);
    }

    /// <summary>探测单个元素：密码框直接标记放弃；有 TextPattern 则读选区；成功时写出结果。</summary>
    private static bool TryExtractSelection(AutomationElement element, CaptureState state, out UiaSelectionResult? result)
    {
        result = null;
        if (state.Expired)
        {
            state.TimedOut = true;
            return false;
        }

        var isPassword = TryGetIsPassword(element, state);
        if (isPassword == true)
        {
            state.SawPassword = true;
            state.AddNote($"password={Describe(element)}");
            return false;
        }

        TextPattern textPattern;
        try
        {
            if (!element.TryGetCurrentPattern(TextPattern.Pattern, out var patternObject) || patternObject is not TextPattern pattern)
            {
                return false;
            }

            textPattern = pattern;
        }
        catch (Exception ex)
        {
            state.AddNote($"TryGetCurrentPattern:{ex.GetType().Name}");
            return false;
        }

        state.SawTextPattern = true;
        state.AddNote($"pattern={Describe(element)}");

        try
        {
            if (textPattern.SupportedTextSelection == SupportedTextSelection.None)
            {
                return false;
            }

            var ranges = textPattern.GetSelection();
            if (ranges is null || ranges.Length == 0)
            {
                state.AddNote("ranges=0");
                return false;
            }

            var builder = new StringBuilder();
            foreach (var range in ranges)
            {
                try
                {
                    var part = range.GetText(-1);
                    if (!string.IsNullOrEmpty(part))
                    {
                        if (builder.Length > 0)
                        {
                            builder.Append(Environment.NewLine);
                        }

                        builder.Append(part);
                    }
                }
                catch (Exception ex)
                {
                    state.AddNote($"GetText:{ex.GetType().Name}");
                }
            }

            var text = builder.ToString();
            if (string.IsNullOrWhiteSpace(text))
            {
                state.AddNote("ranges=空白");
                return false;
            }

            var diagnostic = $"chars={text.Length} {BuildDiagnostic(state)}";
            Trace.WriteLine($"[uia] 成功 {diagnostic}");
            result = UiaSelectionResult.Success(text, diagnostic);
            return true;
        }
        catch (Exception ex)
        {
            state.AddNote($"GetSelection:{ex.GetType().Name}");
            return false;
        }
    }

    /// <summary>焦点元素读不到时的退化路径：前台窗口控件树 BFS 查找带 TextPattern 的元素。</summary>
    private static bool TryForegroundWindow(CaptureState state, out UiaSelectionResult? result)
    {
        result = null;

        nint hwnd;
        try
        {
            hwnd = NativeMethods.GetForegroundWindow();
        }
        catch (Exception ex)
        {
            state.AddNote($"GetForegroundWindow:{ex.GetType().Name}");
            return false;
        }

        if (hwnd == 0)
        {
            state.AddNote("foreground=0");
            return false;
        }

        uint pid = 0;
        try
        {
            NativeMethods.GetWindowThreadProcessId(hwnd, out pid);
        }
        catch (Exception ex)
        {
            state.AddNote($"GetWindowThreadProcessId:{ex.GetType().Name}");
        }

        state.AddNote($"foreground=0x{hwnd:X} pid={pid}");
        if (pid == (uint)Environment.ProcessId)
        {
            state.AddNote("foreground=本进程，跳过");
            return false;
        }

        AutomationElement root;
        try
        {
            root = AutomationElement.FromHandle(hwnd);
        }
        catch (Exception ex)
        {
            state.AddNote($"FromHandle:{ex.GetType().Name}");
            return false;
        }

        var queue = new Queue<(AutomationElement Element, int Depth)>();
        queue.Enqueue((root, 0));
        var visited = 0;

        while (queue.Count > 0 && visited < MaxForegroundNodes)
        {
            if (state.Expired)
            {
                state.TimedOut = true;
                break;
            }

            var (element, depth) = queue.Dequeue();
            visited++;

            if (TryExtractSelection(element, state, out result))
            {
                return true;
            }

            if (state.TimedOut)
            {
                break;
            }

            if (depth >= MaxForegroundDepth)
            {
                continue;
            }

            AutomationElement? child;
            try
            {
                child = TreeWalker.ControlViewWalker.GetFirstChild(element);
            }
            catch (Exception ex)
            {
                state.AddNote($"GetFirstChild:{ex.GetType().Name}");
                continue;
            }

            while (child is not null)
            {
                try
                {
                    if (!IsOwnProcess(child))
                    {
                        queue.Enqueue((child, depth + 1));
                    }

                    child = TreeWalker.ControlViewWalker.GetNextSibling(child);
                }
                catch (Exception ex)
                {
                    state.AddNote($"GetNextSibling:{ex.GetType().Name}");
                    break;
                }
            }
        }

        state.AddNote($"foregroundNodes={visited}");
        return false;
    }

    private static AutomationElement? TryGetParent(AutomationElement element, CaptureState state)
    {
        try
        {
            return TreeWalker.ControlViewWalker.GetParent(element);
        }
        catch (Exception ex)
        {
            state.AddNote($"GetParent:{ex.GetType().Name}");
            return null;
        }
    }

    private static bool? TryGetIsPassword(AutomationElement element, CaptureState state)
    {
        try
        {
            return element.Current.IsPassword;
        }
        catch (Exception ex)
        {
            state.AddNote($"IsPassword:{ex.GetType().Name}");
            return null;
        }
    }

    private static bool IsOwnProcess(AutomationElement element)
    {
        try
        {
            return element.Current.ProcessId == Environment.ProcessId;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>元素摘要（控件类型 + 进程 id），不读取元素名称，避免把选中正文/窗口标题写进日志。</summary>
    private static string Describe(AutomationElement element)
    {
        try
        {
            var controlType = element.Current.ControlType is { } type
                ? type.ProgrammaticName.Replace("ControlType.", string.Empty, StringComparison.Ordinal)
                : "?";
            return $"{controlType}(pid={element.Current.ProcessId})";
        }
        catch (Exception)
        {
            return "?";
        }
    }

    private static string BuildDiagnostic(CaptureState state) =>
        $"elapsedMs={state.Watch.ElapsedMilliseconds} notes=[{string.Join("; ", state.Notes)}]";

    /// <summary>UIA 线程内共享的采集状态；不含选中文本内容。</summary>
    private sealed class CaptureState(Stopwatch watch, int budgetMs)
    {
        private readonly List<string> _notes = [];

        public Stopwatch Watch { get; } = watch;

        public int BudgetMs { get; } = budgetMs;

        public bool Expired => Watch.ElapsedMilliseconds >= BudgetMs;

        public bool TimedOut { get; set; }

        public bool SawTextPattern { get; set; }

        public bool SawPassword { get; set; }

        public IReadOnlyList<string> Notes => _notes;

        public void AddNote(string note)
        {
            if (_notes.Count < MaxNotes)
            {
                _notes.Add(note);
            }
        }
    }
}
