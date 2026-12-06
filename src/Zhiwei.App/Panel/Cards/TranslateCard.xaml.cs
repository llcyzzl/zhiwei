using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Zhiwei.Core.Contracts;
using Zhiwei.Core.Translation;

namespace Zhiwei.App.Panel.Cards;

/// <summary>
/// 翻译卡：优先命中离线词典（ECDICT），未命中或非单词时走在线翻译；异常统一显示人话错误卡。
/// 文案口径见 docs/01 §6：词典标注「ECDICT · 离线」，在线翻译标注引擎与是否离线、查询耗时。
/// </summary>
public partial class TranslateCard : UserControl, IPanelCard
{
    /// <summary>原文折叠阈值（超过后显示「展开」）。</summary>
    private const int OriginalTruncateLength = 140;

    private readonly ResultPanelDependencies _dependencies;

    private CancellationTokenSource? _cancellation;
    private string _text = string.Empty;
    private string _original = string.Empty;
    private string? _copyText;
    private bool _originalExpanded;

    public TranslateCard(ResultPanelDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        _dependencies = dependencies;
        InitializeComponent();
    }

    /// <inheritdoc />
    public string? CopyText => _copyText;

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
        _originalExpanded = false;
        _copyText = null;

        var trimmed = _text.Trim();
        if (trimmed.Length == 0)
        {
            ShowView(EmptyPanel);
            return;
        }

        var source = new CancellationTokenSource();
        _cancellation = source;
        var token = source.Token;
        ShowView(LoadingPanel);

        try
        {
            if (_dependencies.Dictionary is { } dictionary && PanelText.IsDictionaryCandidate(trimmed))
            {
                var watch = Stopwatch.StartNew();
                try
                {
                    await dictionary.EnsureLoadedAsync(token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception)
                {
                    // 词典文件缺失 / 加载失败时静默降级为在线翻译。
                }

                if (!IsCurrent(source))
                {
                    return;
                }

                DictionaryEntry? entry = null;
                try
                {
                    entry = dictionary.Lookup(trimmed);
                }
                catch (Exception exception)
                {
                    Trace.TraceError($"[panel] 词典查询失败: {exception.Message}");
                }

                watch.Stop();
                if (entry is not null)
                {
                    ShowDictionary(entry, watch.ElapsedMilliseconds);
                    return;
                }
            }

            var translationWatch = Stopwatch.StartNew();
            var result = await _dependencies.Translation.TranslateAsync(trimmed, PanelText.DetectTargetLanguage(trimmed), token);
            translationWatch.Stop();
            if (!IsCurrent(source))
            {
                return;
            }

            ShowTranslation(trimmed, result, translationWatch.ElapsedMilliseconds);
        }
        catch (OperationCanceledException)
        {
            // 用户关闭面板 / 重新查询：保留当前视图即可。
        }
        catch (Exception exception) when (!token.IsCancellationRequested)
        {
            ShowError(PanelErrorMapper.FromException(exception));
        }
    }

    private bool IsCurrent(CancellationTokenSource source) =>
        ReferenceEquals(_cancellation, source) && !source.IsCancellationRequested;

    private void ShowView(FrameworkElement view)
    {
        LoadingPanel.Visibility = Visibility.Collapsed;
        EmptyPanel.Visibility = Visibility.Collapsed;
        DictionaryPanel.Visibility = Visibility.Collapsed;
        TranslationPanel.Visibility = Visibility.Collapsed;
        ErrorPanel.Visibility = Visibility.Collapsed;
        view.Visibility = Visibility.Visible;
    }

    private void ShowDictionary(DictionaryEntry entry, long elapsedMilliseconds)
    {
        DictWordText.Text = entry.Word;
        DictPhoneticText.Text = entry.Phonetic ?? string.Empty;
        DictPhoneticText.Visibility = string.IsNullOrWhiteSpace(entry.Phonetic) ? Visibility.Collapsed : Visibility.Visible;

        var partOfSpeech = PanelText.SplitPartOfSpeech(entry.PartOfSpeech);
        PartOfSpeechList.ItemsSource = partOfSpeech;
        PartOfSpeechList.Visibility = partOfSpeech.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        var definitions = PanelText.SplitDefinitions(entry.Translation);
        DefinitionList.ItemsSource = definitions;
        DefinitionList.Visibility = definitions.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        DictSourceText.Text = $"ECDICT · 离线 · 查询耗时 {PanelText.FormatElapsed(elapsedMilliseconds)}";

        var phonetic = string.IsNullOrWhiteSpace(entry.Phonetic) ? string.Empty : $" {entry.Phonetic}";
        _copyText = $"{entry.Word}{phonetic}\n{entry.Translation}";
        ShowView(DictionaryPanel);
    }

    private void ShowTranslation(string original, TranslationResult result, long elapsedMilliseconds)
    {
        _original = original;
        UpdateOriginalText();

        TranslatedText.Text = result.Text;
        EngineText.Text = FormatEngineLine(result);
        ElapsedText.Text = $"查询耗时 {PanelText.FormatElapsed(elapsedMilliseconds)}";

        _copyText = string.IsNullOrWhiteSpace(result.Text) ? null : result.Text;
        CopyButton.Visibility = _dependencies.CopyToClipboard is not null && _copyText is not null
            ? Visibility.Visible
            : Visibility.Collapsed;
        ShowView(TranslationPanel);
    }

    /// <summary>
    /// 组装「翻译引擎」标注行：引擎名本身已带（在线）/（离线）时不再重复追加状态
    /// （docs/01 §8.4 要求标注引擎与联网状态，但不能出现「MyMemory（在线）· 在线」这种重复）。
    /// </summary>
    private static string FormatEngineLine(TranslationResult result)
    {
        var status = result.IsOffline ? "离线" : "在线";
        return result.Engine.Contains(status, StringComparison.Ordinal)
            ? $"翻译引擎：{result.Engine}"
            : $"翻译引擎：{result.Engine} · {status}";
    }

    private void UpdateOriginalText()
    {
        var truncated = _original.Length > OriginalTruncateLength;
        OriginalText.Text = _originalExpanded || !truncated
            ? _original
            : PanelText.Truncate(_original, OriginalTruncateLength);
        ExpandButton.Visibility = truncated ? Visibility.Visible : Visibility.Collapsed;
        ExpandButton.Content = _originalExpanded ? "收起" : "展开";
    }

    private void ShowError(PanelError error)
    {
        ErrorTitleText.Text = error.Title;
        ErrorMessageText.Text = error.Message;
        ErrorRetryButton.Visibility = error.Retryable ? Visibility.Visible : Visibility.Collapsed;
        _copyText = null;
        ShowView(ErrorPanel);
    }

    private void OnExpandClicked(object sender, RoutedEventArgs e)
    {
        _originalExpanded = !_originalExpanded;
        UpdateOriginalText();
    }

    private void OnRetryClicked(object sender, RoutedEventArgs e) => _ = LoadAsync(_text);

    private async void OnCopyClicked(object sender, RoutedEventArgs e) =>
        await PanelText.CopyWithFeedbackAsync(CopyButton, _dependencies.CopyToClipboard, _copyText);
}
