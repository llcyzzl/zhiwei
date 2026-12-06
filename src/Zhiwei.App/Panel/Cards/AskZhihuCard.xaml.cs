using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Zhiwei.Core;
using Zhiwei.Core.Contracts;

namespace Zhiwei.App.Panel.Cards;

/// <summary>
/// 问知乎（直答）卡：并行做两件事——另发一次搜索填充来源区（前 3 条），
/// 同时消费 <see cref="IZhihuAnswerClient.StreamAnswerAsync"/> 的流式增量。
/// 正文用 <see cref="MarkdownRenderer"/> 渲染，节流刷新；错误保留已生成内容并给重试。
/// </summary>
public partial class AskZhihuCard : UserControl, IPanelCard
{
    /// <summary>页脚 AI 标注中的模型名（与服务端模型对应，展示口径见 docs/01 §7）。</summary>
    private const string ModelDisplayName = "zhida-fast-1p5";

    /// <summary>来源区展示条数上限。</summary>
    private const int MaxSourceCount = 3;

    /// <summary>流式渲染节流间隔（毫秒）。</summary>
    private const int RenderThrottleMilliseconds = 80;

    /// <summary>累计多少字符后立即刷新一次（不等节流计时器）。</summary>
    private const int RenderCharacterThreshold = 200;

    /// <summary>思考区最多展示的字符数（避免超长思考过程拖慢布局）。</summary>
    private const int MaxReasoningDisplayLength = 4000;

    private readonly ResultPanelDependencies _dependencies;
    private readonly StringBuilder _reasoning = new();
    private readonly StringBuilder _content = new();

    private CancellationTokenSource? _answerCancellation;
    private CancellationTokenSource? _sourceCancellation;
    private DispatcherTimer? _renderTimer;
    private string _text = string.Empty;
    private int _charactersSinceRender;
    private bool _streaming;
    private bool _thinkingExpanded = true;
    private bool _thinkingUserToggled;

    public AskZhihuCard(ResultPanelDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        _dependencies = dependencies;
        InitializeComponent();
    }

    /// <summary>正文可复制状态变化（正文为空 ⇄ 非空），窗口据此更新头部复制按钮。</summary>
    public event EventHandler? CopyTextChanged;

    /// <summary>正文增长，窗口在用户没有手动上翻时把外层滚动条跟到底部。</summary>
    public event EventHandler? AutoScrollRequested;

    /// <inheritdoc />
    public string? CopyText => _content.Length == 0 ? null : _content.ToString();

    /// <inheritdoc />
    public void FocusContent() => AnswerBox.Focus();

    /// <inheritdoc />
    public void Stop()
    {
        _answerCancellation?.Cancel();
        _sourceCancellation?.Cancel();
        _renderTimer?.Stop();
        _streaming = false;
    }

    /// <inheritdoc />
    public async Task LoadAsync(string text)
    {
        Stop();
        _text = text ?? string.Empty;
        _reasoning.Clear();
        _content.Clear();
        _charactersSinceRender = 0;
        _thinkingExpanded = true;
        _thinkingUserToggled = false;
        _streaming = false;

        MarkdownRenderer.Clear(AnswerBox);
        ResetViews();

        var trimmed = _text.Trim();
        if (trimmed.Length == 0)
        {
            SourceSection.Visibility = Visibility.Collapsed;
            ShowError(new PanelError(ErrorCodes.SelectionEmpty, "没有可回答的内容", "请先选中一段文字再试。", Retryable: false));
            return;
        }

        var answerSource = new CancellationTokenSource();
        _answerCancellation = answerSource;
        var sourceSource = new CancellationTokenSource();
        _sourceCancellation = sourceSource;

        // 来源与正文并行加载；来源失败 / 为空都不影响正文。
        _ = LoadSourcesAsync(trimmed, sourceSource);
        await StreamAnswerAsync(trimmed, answerSource);
    }

    private async Task StreamAnswerAsync(string question, CancellationTokenSource source)
    {
        var token = source.Token;
        _streaming = true;
        UpdateFooter();

        try
        {
            var history = Array.Empty<AnswerTurn>();
            await foreach (var delta in _dependencies.Answer
                               .StreamAnswerAsync(question, AnswerModel.Fast, history, token)
                               .WithCancellation(token))
            {
                if (!IsCurrent(source))
                {
                    return;
                }

                var added = 0;
                if (delta.Reasoning is { Length: > 0 } reasoning)
                {
                    _reasoning.Append(reasoning);
                    added += reasoning.Length;
                }

                if (delta.Content is { Length: > 0 } content)
                {
                    _content.Append(content);
                    added += content.Length;
                }

                if (added == 0)
                {
                    continue;
                }

                _charactersSinceRender += added;
                ScheduleRender(immediate: _charactersSinceRender >= RenderCharacterThreshold);
            }

            if (!IsCurrent(source))
            {
                return;
            }

            _streaming = false;
            FlushRender();
            ShowCompleted();
        }
        catch (OperationCanceledException)
        {
            if (!IsCurrent(source))
            {
                return;
            }

            _streaming = false;
            FlushRender();
            ShowStopped();
        }
        catch (Exception exception) when (!token.IsCancellationRequested)
        {
            _streaming = false;
            FlushRender();
            ShowError(PanelErrorMapper.FromException(exception));
        }
    }

    private async Task LoadSourcesAsync(string query, CancellationTokenSource source)
    {
        var token = source.Token;
        try
        {
            var results = await _dependencies.Search.SearchAsync(query, SearchScope.Zhihu, token);
            if (!IsCurrentSource(source))
            {
                return;
            }

            var rows = new List<AskSourceRow>(MaxSourceCount);
            foreach (var item in results)
            {
                if (rows.Count >= MaxSourceCount)
                {
                    break;
                }

                var title = string.IsNullOrWhiteSpace(item.Title) ? "（无标题）" : item.Title.Trim();
                var author = item.AuthorName?.Trim();
                var number = rows.Count + 1;
                rows.Add(new AskSourceRow(
                    NumberText: number.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Title: PanelText.Truncate(title, 80),
                    AuthorLine: string.IsNullOrEmpty(author) ? string.Empty : $"作者：{author}",
                    HasAuthor: !string.IsNullOrEmpty(author),
                    Url: item.Url ?? string.Empty));
            }

            SourceSkeleton.Visibility = Visibility.Collapsed;
            if (rows.Count == 0)
            {
                // 没有来源时整块隐藏，避免占位。
                SourceSection.Visibility = Visibility.Collapsed;
                return;
            }

            SourceList.ItemsSource = rows;
            SourceList.Visibility = Visibility.Visible;
            SourceUnavailable.Visibility = Visibility.Collapsed;
        }
        catch (OperationCanceledException)
        {
            // 面板已关闭：不更新界面。
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            if (!IsCurrentSource(source))
            {
                return;
            }

            SourceSkeleton.Visibility = Visibility.Collapsed;
            SourceUnavailable.Visibility = Visibility.Visible;
        }
    }

    private bool IsCurrent(CancellationTokenSource source) =>
        ReferenceEquals(_answerCancellation, source) && !source.IsCancellationRequested;

    private bool IsCurrentSource(CancellationTokenSource source) =>
        ReferenceEquals(_sourceCancellation, source) && !source.IsCancellationRequested;

    private void ResetViews()
    {
        SourceSection.Visibility = Visibility.Visible;
        SourceSkeleton.Visibility = Visibility.Visible;
        SourceList.ItemsSource = null;
        SourceList.Visibility = Visibility.Collapsed;
        SourceUnavailable.Visibility = Visibility.Collapsed;

        ThinkingSection.Visibility = Visibility.Collapsed;
        ThinkingText.Text = string.Empty;
        // 正文为空（尚未流式返回 / 直接报错）时不占位，避免错误卡上方留出空白。
        AnswerBox.Visibility = Visibility.Collapsed;
        AnswerPlaceholder.Visibility = Visibility.Visible;
        AnswerPlaceholder.Text = "正在生成回答…";
        StateText.Visibility = Visibility.Collapsed;
        ErrorPanel.Visibility = Visibility.Collapsed;
        UpdateFooter();
    }

    private void ScheduleRender(bool immediate)
    {
        if (_renderTimer is null)
        {
            _renderTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(RenderThrottleMilliseconds),
            };
            _renderTimer.Tick += OnRenderTimerTick;
        }

        if (immediate)
        {
            _renderTimer.Stop();
            FlushRender();
            return;
        }

        if (!_renderTimer.IsEnabled)
        {
            _renderTimer.Start();
        }
    }

    private void OnRenderTimerTick(object? sender, EventArgs e)
    {
        _renderTimer?.Stop();
        FlushRender();
    }

    private void FlushRender()
    {
        _charactersSinceRender = 0;

        if (_reasoning.Length > 0)
        {
            ThinkingSection.Visibility = Visibility.Visible;
            ThinkingText.Text = PanelText.Truncate(_reasoning.ToString(), MaxReasoningDisplayLength);
        }

        UpdateThinkingVisual();

        MarkdownRenderer.SetMarkdown(AnswerBox, _content.ToString(), _dependencies.OpenUrl);
        // 有正文才显示正文框：空正文（思考中 / 直接报错）时收起，避免占位空白。
        AnswerBox.Visibility = _content.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

        if (_streaming)
        {
            AnswerPlaceholder.Visibility = _content.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            AnswerPlaceholder.Text = "正在生成回答…";
        }
        else
        {
            AnswerPlaceholder.Visibility = Visibility.Collapsed;
        }

        UpdateFooter();
        CopyTextChanged?.Invoke(this, EventArgs.Empty);
        AutoScrollRequested?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateThinkingVisual()
    {
        if (_reasoning.Length == 0)
        {
            ThinkingSection.Visibility = Visibility.Collapsed;
            return;
        }

        ThinkingSection.Visibility = Visibility.Visible;
        if (_content.Length > 0 && !_thinkingUserToggled)
        {
            _thinkingExpanded = false;
        }

        ThinkingBox.Visibility = _thinkingExpanded ? Visibility.Visible : Visibility.Collapsed;

        var waiting = _streaming && _content.Length == 0;
        if (waiting)
        {
            ThinkingToggleButton.Content = _thinkingExpanded ? "思考中…（点击收起）" : "思考中…（点击展开）";
        }
        else
        {
            ThinkingToggleButton.Content = _thinkingExpanded ? "思考过程（点击收起）" : "思考过程（点击展开）";
        }
    }

    private void UpdateFooter()
    {
        StopButton.Visibility = _streaming ? Visibility.Visible : Visibility.Collapsed;
        CopyButton.Visibility = _content.Length > 0 && _dependencies.CopyToClipboard is not null
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void ShowCompleted()
    {
        _renderTimer?.Stop();
        AnswerPlaceholder.Visibility = Visibility.Collapsed;

        if (_content.Length == 0)
        {
            StateText.Text = "没有生成内容，可重试。";
            StateText.Visibility = Visibility.Visible;
        }
        else
        {
            StateText.Visibility = Visibility.Collapsed;
        }

        UpdateFooter();
        AutoScrollRequested?.Invoke(this, EventArgs.Empty);
    }

    private void ShowStopped()
    {
        _renderTimer?.Stop();
        AnswerPlaceholder.Visibility = Visibility.Collapsed;
        StateText.Text = _content.Length == 0 ? "已停止生成。" : "已停止生成，以上为已生成内容。";
        StateText.Visibility = Visibility.Visible;
        UpdateFooter();
    }

    private void ShowError(PanelError error)
    {
        _renderTimer?.Stop();
        ErrorTitleText.Text = error.Title;
        ErrorMessageText.Text = error.Message;
        ErrorRetryButton.Visibility = error.Retryable ? Visibility.Visible : Visibility.Collapsed;
        ErrorPanel.Visibility = Visibility.Visible;
        AnswerPlaceholder.Visibility = Visibility.Collapsed;
        UpdateFooter();
    }

    private void OnThinkingToggleClicked(object sender, RoutedEventArgs e)
    {
        _thinkingUserToggled = true;
        _thinkingExpanded = !_thinkingExpanded;
        UpdateThinkingVisual();
    }

    private void OnStopClicked(object sender, RoutedEventArgs e)
    {
        _answerCancellation?.Cancel();
    }

    private void OnRetryClicked(object sender, RoutedEventArgs e) => _ = LoadAsync(_text);

    private async void OnCopyClicked(object sender, RoutedEventArgs e) =>
        await PanelText.CopyWithFeedbackAsync(CopyButton, _dependencies.CopyToClipboard, CopyText);

    private async void OnCopyMenuClicked(object sender, RoutedEventArgs e) =>
        await PanelText.CopySilentlyAsync(_dependencies.CopyToClipboard, CopyText);

    private void OnSourceClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string url })
        {
            PanelText.TryOpenUrl(_dependencies.OpenUrl, url);
        }
    }

    /// <summary>来源行（DataTemplate 绑定用）。</summary>
    private sealed record AskSourceRow(
        string NumberText,
        string Title,
        string AuthorLine,
        bool HasAuthor,
        string Url);
}
