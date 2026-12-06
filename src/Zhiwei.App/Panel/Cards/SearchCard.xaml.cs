using System.Windows;
using System.Windows.Controls;
using Zhiwei.Core.Contracts;

namespace Zhiwei.App.Panel.Cards;

/// <summary>
/// 搜索卡：默认搜索知乎站内内容（<see cref="SearchScope.Zhihu"/>），可切换到全网（<see cref="SearchScope.Global"/>），
/// 最多展示 10 条结果。标题可点击交给 App 打开，摘要截断为 2 行以内。
/// </summary>
public partial class SearchCard : UserControl, IPanelCard
{
    /// <summary>结果条数上限（docs/01 §7：面板内最多 10 条）。</summary>
    private const int MaxResults = 10;

    /// <summary>摘要最大长度（配合 2 行显示）。</summary>
    private const int MaxExcerptLength = 100;

    /// <summary>标题最大长度（避免过长的标题撑高面板）。</summary>
    private const int MaxTitleLength = 120;

    private readonly ResultPanelDependencies _dependencies;

    private CancellationTokenSource? _cancellation;
    private string _text = string.Empty;
    private SearchScope _scope = SearchScope.Zhihu;
    private bool _scopeReady;

    public SearchCard(ResultPanelDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        _dependencies = dependencies;
        InitializeComponent();
        _scopeReady = true;
    }

    /// <inheritdoc />
    public string? CopyText => null;

    /// <inheritdoc />
    public void FocusContent() => Focus();

    /// <inheritdoc />
    public void Stop()
    {
        // 只取消不释放：取消后代码可能仍会访问 token.IsCancellationRequested 做收尾。
        _cancellation?.Cancel();
        _cancellation = null;
    }

    /// <inheritdoc />
    public async Task LoadAsync(string text)
    {
        Stop();
        _text = text ?? string.Empty;

        var trimmed = _text.Trim();
        if (trimmed.Length == 0)
        {
            EmptyText.Text = "没有可搜索的内容";
            ShowView(EmptyPanel);
            return;
        }

        var source = new CancellationTokenSource();
        _cancellation = source;
        var token = source.Token;
        ShowView(LoadingPanel);

        try
        {
            var results = await _dependencies.Search.SearchAsync(trimmed, _scope, token);
            if (!IsCurrent(source))
            {
                return;
            }

            var rows = new List<SearchRow>(Math.Min(results.Count, MaxResults));
            foreach (var item in results)
            {
                if (rows.Count >= MaxResults)
                {
                    break;
                }

                rows.Add(CreateRow(item));
            }

            if (rows.Count == 0)
            {
                EmptyText.Text = "未找到相关结果";
                ShowView(EmptyPanel);
                return;
            }

            ResultsList.ItemsSource = rows;
            ShowView(ResultsList);
        }
        catch (OperationCanceledException)
        {
            // 面板已关闭 / 重新查询：无需处理。
        }
        catch (Exception exception) when (!token.IsCancellationRequested)
        {
            ShowError(PanelErrorMapper.FromException(exception));
        }
    }

    /// <summary>切换知乎站内 / 全网后，用当前文本重新查询。</summary>
    private async void OnScopeChanged(object sender, RoutedEventArgs e)
    {
        if (!_scopeReady)
        {
            return;
        }

        var next = GlobalScopeButton.IsChecked == true ? SearchScope.Global : SearchScope.Zhihu;
        if (next == _scope)
        {
            return;
        }

        _scope = next;
        var text = _text;
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        try
        {
            await LoadAsync(text);
        }
        catch (Exception)
        {
            // LoadAsync 内部已把异常映射为错误卡；这里只防御异步事件处理器漏出的异常。
        }
    }

    private bool IsCurrent(CancellationTokenSource source) =>
        ReferenceEquals(_cancellation, source) && !source.IsCancellationRequested;

    private static SearchRow CreateRow(ZhihuSearchItem item)
    {
        var title = string.IsNullOrWhiteSpace(item.Title) ? "（无标题）" : item.Title.Trim();
        var excerpt = PanelText.Truncate(item.Excerpt, MaxExcerptLength);
        var author = item.AuthorName?.Trim();

        return new SearchRow(
            Title: PanelText.Truncate(title, MaxTitleLength),
            Excerpt: excerpt,
            AuthorLine: string.IsNullOrEmpty(author) ? string.Empty : $"作者：{author}",
            HasExcerpt: excerpt.Length > 0,
            HasAuthor: !string.IsNullOrEmpty(author),
            Url: item.Url ?? string.Empty);
    }

    private void ShowView(FrameworkElement view)
    {
        LoadingPanel.Visibility = Visibility.Collapsed;
        ResultsList.Visibility = Visibility.Collapsed;
        EmptyPanel.Visibility = Visibility.Collapsed;
        ErrorPanel.Visibility = Visibility.Collapsed;
        view.Visibility = Visibility.Visible;
    }

    private void ShowError(PanelError error)
    {
        ErrorTitleText.Text = error.Title;
        ErrorMessageText.Text = error.Message;
        ErrorRetryButton.Visibility = error.Retryable ? Visibility.Visible : Visibility.Collapsed;
        ShowView(ErrorPanel);
    }

    private void OnItemClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string url })
        {
            PanelText.TryOpenUrl(_dependencies.OpenUrl, url);
        }
    }

    private void OnRetryClicked(object sender, RoutedEventArgs e) => _ = LoadAsync(_text);

    /// <summary>搜索结果行（DataTemplate 绑定用）。</summary>
    private sealed record SearchRow(
        string Title,
        string Excerpt,
        string AuthorLine,
        bool HasExcerpt,
        bool HasAuthor,
        string Url);
}
