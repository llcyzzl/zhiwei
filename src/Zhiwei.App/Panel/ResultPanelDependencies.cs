using Zhiwei.Core.Contracts;
using Zhiwei.Core.Translation;

namespace Zhiwei.App.Panel;

/// <summary>
/// 结果面板的外部依赖（由 App 组合根注入）。
/// 面板本身不创建 HttpClient、不读写剪贴板、不写文件：这些能力全部通过本 record 传入。
/// </summary>
/// <param name="Dictionary">离线词典；未配置时为 null（跳过词典，直接走在线翻译）。</param>
/// <param name="Translation">在线翻译引擎。</param>
/// <param name="Search">知乎搜索客户端（填充搜索卡 / 直答来源区）。</param>
/// <param name="Answer">知乎直答流式客户端。</param>
/// <param name="OpenUrl">打开链接（由 App 交 Native 层执行；面板只调用，不直接 Shell 执行）。</param>
/// <param name="RestoreForegroundFocus">关闭面板时把焦点还给打开前的窗口；失败静默。</param>
/// <param name="CopyToClipboard">写剪贴板（由 Native 层实现）；为 null 时复制按钮不出现。</param>
public sealed record ResultPanelDependencies(
    IDictionaryEngine? Dictionary,
    ITranslationEngine Translation,
    IZhihuSearchClient Search,
    IZhihuAnswerClient Answer,
    Action<string> OpenUrl,
    Action? RestoreForegroundFocus,
    Func<string, Task>? CopyToClipboard);
