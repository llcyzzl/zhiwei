namespace Zhiwei.Native.Selection;

/// <summary>取词来源。与 Core 的 <c>SelectionSource</c> 对齐，由 App 层负责映射。</summary>
public enum SelectionCaptureSource
{
    /// <summary>没有取到。</summary>
    None = 0,

    /// <summary>通过 UI Automation TextPattern 读取到选区。</summary>
    UiaTextPattern = 1,
}

/// <summary>UIA TextPattern 取词的失败原因；全部失败均由 <see cref="UiaSelectionCapture.TryCapture"/> 返回，不向调用方抛异常。</summary>
public enum UiaSelectionFailureReason
{
    /// <summary>没有失败（成功）。</summary>
    None = 0,

    /// <summary>拿不到 UIA 焦点元素（例如桌面/提权窗口/无前台窗口）。</summary>
    NoFocusedElement = 1,

    /// <summary>焦点元素及前台窗口的控件树里都没有支持 TextPattern 的元素。</summary>
    NoTextPattern = 2,

    /// <summary>找到了 TextPattern，但没有选区或选区文本为空/全空白。</summary>
    NoSelection = 3,

    /// <summary>焦点落在密码框；按 docs/02 §4 失败矩阵直接放弃，不读取任何文本。</summary>
    PasswordField = 4,

    /// <summary>超过本次取词预算仍未返回（UIA/应用卡死），调用方应降级到 IAccessible 或剪贴板。</summary>
    Timeout = 5,

    /// <summary>UIA 线程创建失败或出现未预期异常（已写入 Trace）。</summary>
    UiaException = 6,
}

/// <summary>
/// 一次 UIA TextPattern 取词的结构化结果。
/// </summary>
/// <param name="Source">取词来源；成功时固定为 <see cref="SelectionCaptureSource.UiaTextPattern"/>。</param>
/// <param name="Text">选区文本（未归一化，可能含换行）；失败时为空字符串。</param>
/// <param name="HasSelection">是否确实存在非空白选区（失败时为 false）。</param>
/// <param name="Failure">失败原因；成功时为 <see cref="UiaSelectionFailureReason.None"/>。</param>
/// <param name="Diagnostic">诊断信息（元素类型/耗时/异常名），不含选中文本内容，便于日志与兼容矩阵记录。</param>
public sealed record UiaSelectionResult(
    SelectionCaptureSource Source,
    string Text,
    bool HasSelection,
    UiaSelectionFailureReason Failure,
    string? Diagnostic)
{
    /// <summary>是否取词成功（来源为 UIA 且有非空选区）。</summary>
    public bool IsSuccess => Failure == UiaSelectionFailureReason.None && HasSelection;

    /// <summary>构造一个成功结果。</summary>
    public static UiaSelectionResult Success(string text, string? diagnostic = null) =>
        new(SelectionCaptureSource.UiaTextPattern, text, HasSelection: true, UiaSelectionFailureReason.None, diagnostic);

    /// <summary>构造一个失败结果。</summary>
    public static UiaSelectionResult Fail(UiaSelectionFailureReason failure, string? diagnostic = null) =>
        new(SelectionCaptureSource.None, string.Empty, HasSelection: false, failure, diagnostic);
}
