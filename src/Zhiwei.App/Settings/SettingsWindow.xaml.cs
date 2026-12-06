using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Zhiwei.Core;
using Zhiwei.Core.Contracts;
using Zhiwei.Core.Zhihu;

namespace Zhiwei.App.Settings;

/// <summary>
/// 知微设置窗口：录入 / 更新 / 删除知乎 Access Secret，并做一次只读搜索验证。
/// <para>
/// 安全约定：Secret 只经 <see cref="ISecretStore"/> 写入 Windows 凭据管理器；
/// 不写标题栏、不写日志、不拼进任何异常/状态文案，密码框在保存成功后立即清空。
/// </para>
/// </summary>
public partial class SettingsWindow : Window
{
    /// <summary>验证搜索的超时预算（docs/02 §4：连接/首包 8s 量级，验证不拖住窗口）。</summary>
    private static readonly TimeSpan VerifyTimeout = TimeSpan.FromSeconds(8);

    private readonly ISecretStore _secretStore;
    private readonly IZhihuSearchClient _searchClient;
    private CancellationTokenSource? _verifyCts;
    private bool _busy;
    private bool _configured;
    private bool _closed;

    /// <summary>创建设置窗口。</summary>
    /// <param name="secretStore">Secret 存储（App 组合根注入）。</param>
    /// <param name="searchClient">知乎搜索客户端，仅用于保存后的连通性/鉴权验证。</param>
    public SettingsWindow(ISecretStore secretStore, IZhihuSearchClient searchClient)
    {
        ArgumentNullException.ThrowIfNull(secretStore);
        ArgumentNullException.ThrowIfNull(searchClient);

        _secretStore = secretStore;
        _searchClient = searchClient;

        InitializeComponent();
    }

    /// <summary>窗口关闭：标记关闭并取消仍在进行的验证请求。</summary>
    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _verifyCts?.Cancel();
        base.OnClosed(e);
    }

    // ===================== 状态 =====================

    private async void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        SecretBox.Focus();
        await RefreshConfiguredStateAsync();
    }

    /// <summary>从凭据管理器读取「是否已配置」并刷新状态行/按钮；不读取、不展示 Secret 内容。</summary>
    private async Task RefreshConfiguredStateAsync()
    {
        if (_closed)
        {
            return;
        }

        try
        {
            var configured = !string.IsNullOrWhiteSpace(
                await _secretStore.GetAsync(ZhihuApiOptions.SecretName, CancellationToken.None));

            _configured = configured;
            ConfiguredDot.Fill = configured
                ? (Brush)FindResource("SuccessBrush")
                : (Brush)FindResource("TextSecondaryBrush");
            ConfiguredStatusText.Text = configured ? "已配置" : "未配置";
            ConfiguredStatusText.ToolTip = configured
                ? "已从 Windows 凭据管理器读取到 Secret（界面不显示内容）"
                : "尚未保存知乎 Access Secret";
        }
        catch (Exception ex)
        {
            // 不拼接异常消息，避免任何敏感信息进入 UI；日志只记录异常类型。
            _configured = false;
            ConfiguredDot.Fill = (Brush)FindResource("DangerBrush");
            ConfiguredStatusText.Text = "无法读取凭据状态";
            SetStatus("无法访问 Windows 凭据管理器，请检查系统权限后重试。", StatusTone.Error);
            Trace.TraceWarning($"[settings] read secret state failed type={ex.GetType().Name}");
        }

        UpdateButtons();
    }

    private void UpdateButtons()
    {
        SaveButton.IsEnabled = !_busy;
        DeleteButton.IsEnabled = !_busy && _configured;
        SecretBox.IsEnabled = !_busy;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        UpdateButtons();
        Cursor = busy ? Cursors.Wait : Cursors.Arrow;
    }

    private void SetStatus(string text, StatusTone tone)
    {
        if (_closed)
        {
            return;
        }

        StatusText.Text = text;
        StatusText.Foreground = (Brush)FindResource(tone switch
        {
            StatusTone.Success => "SuccessBrush",
            StatusTone.Warning => "WarningBrush",
            StatusTone.Error => "DangerBrush",
            _ => "TextSecondaryBrush",
        });
    }

    // ===================== 保存并验证 =====================

    private async void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var secret = SecretBox.Password.Trim();
        if (secret.Length == 0)
        {
            SetStatus("请先输入 Access Secret。", StatusTone.Error);
            SecretBox.Focus();
            return;
        }

        if (!IsValidSecret(secret))
        {
            // 校验失败不写库、不覆盖既有凭据。
            SetStatus("Secret 格式不正确（应为 32–64 位十六进制）", StatusTone.Error);
            SecretBox.Focus();
            SecretBox.SelectAll();
            return;
        }

        SetBusy(true);
        SetStatus("正在保存并验证…", StatusTone.Info);
        try
        {
            try
            {
                await _secretStore.SetAsync(ZhihuApiOptions.SecretName, secret, CancellationToken.None);
            }
            catch (OperationCanceledException) when (_closed)
            {
                return;
            }
            catch (Exception ex)
            {
                Trace.TraceWarning($"[settings] save secret failed type={ex.GetType().Name}");
                SetStatus("保存失败：无法写入 Windows 凭据管理器。", StatusTone.Error);
                return;
            }

            // 保存成功后立即清空输入框；后续验证/切窗都不再持有 Secret 明文引用。
            SecretBox.Clear();
            await RefreshConfiguredStateAsync();
            Trace.WriteLine("[settings] secret saved");

            var (message, tone) = await VerifySavedSecretAsync();
            if (message is not null)
            {
                SetStatus(message, tone);
            }
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"[settings] save handler failed type={ex.GetType().Name}");
            SetStatus("操作失败，请稍后重试。", StatusTone.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>
    /// 保存后验证：只读搜索一次。成功 → 验证通过；鉴权失败 → Secret 无效；
    /// 限流/额度 → 已保存（验证被限流）；网络/超时 → 已保存（网络不可用）。
    /// 验证失败不影响「已保存」这一事实，状态行会明确说明已保存。
    /// </summary>
    private async Task<(string? Message, StatusTone Tone)> VerifySavedSecretAsync()
    {
        using var cts = new CancellationTokenSource(VerifyTimeout);
        _verifyCts = cts;

        try
        {
            await _searchClient.SearchAsync("test", SearchScope.Zhihu, cts.Token);
            return ("验证通过", StatusTone.Success);
        }
        catch (OperationCanceledException) when (!_closed)
        {
            // 8 秒预算耗尽或窗口关闭期间取消：按网络不可用处理（已保存）。
            return ("已保存（网络不可用）", StatusTone.Warning);
        }
        catch (OperationCanceledException)
        {
            return (null, StatusTone.Info);
        }
        catch (ZhihuApiException ex)
        {
            Trace.WriteLine($"[settings] verify failed code={ex.ErrorCode}");
            return ex.ErrorCode switch
            {
                ErrorCodes.AuthInvalid => ("Secret 无效", StatusTone.Error),
                ErrorCodes.AuthRequired => ("已保存（未读取到 Secret，请重新打开设置验证）", StatusTone.Warning),
                ErrorCodes.RateLimited or ErrorCodes.QuotaExceeded => ("已保存（验证被限流，稍后重试）", StatusTone.Warning),
                ErrorCodes.NetworkError or ErrorCodes.Timeout => ("已保存（网络不可用）", StatusTone.Warning),
                _ => ("已保存（验证未通过：知乎服务暂时不可用，稍后重试）", StatusTone.Warning),
            };
        }
        catch (Exception ex)
        {
            // 只记录异常类型，避免把任何可能的敏感值带进日志/UI。
            Trace.TraceWarning($"[settings] verify exception type={ex.GetType().Name}");
            return ("已保存（验证时发生异常，稍后重试）", StatusTone.Warning);
        }
        finally
        {
            _verifyCts = null;
        }
    }

    /// <summary>校验 Secret 格式，等价于 ^[0-9a-fA-F]{32,64}$（知乎为 40 位小写 hex）。</summary>
    private static bool IsValidSecret(string value)
    {
        if (value.Length is < 32 or > 64)
        {
            return false;
        }

        foreach (var ch in value)
        {
            if (!char.IsAsciiHexDigit(ch))
            {
                return false;
            }
        }

        return true;
    }

    private void OnSecretKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            OnSaveClick(sender, e);
        }
    }

    // ===================== 删除 =====================

    private async void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var confirm = MessageBox.Show(
            this,
            "删除已保存的知乎 Access Secret？删除后搜索结果与「问知乎」直答将不可用。",
            "知微设置",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        SetBusy(true);
        SetStatus("正在删除…", StatusTone.Info);
        try
        {
            try
            {
                await _secretStore.DeleteAsync(ZhihuApiOptions.SecretName, CancellationToken.None);
            }
            catch (OperationCanceledException) when (_closed)
            {
                return;
            }
            catch (Exception ex)
            {
                Trace.TraceWarning($"[settings] delete secret failed type={ex.GetType().Name}");
                SetStatus("删除失败：无法访问 Windows 凭据管理器。", StatusTone.Error);
                return;
            }

            Trace.WriteLine("[settings] secret deleted");
            SetStatus("已删除（知乎 Access Secret 未配置）", StatusTone.Info);
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"[settings] delete handler failed type={ex.GetType().Name}");
            SetStatus("操作失败，请稍后重试。", StatusTone.Error);
        }
        finally
        {
            SetBusy(false);
            await RefreshConfiguredStateAsync();
        }
    }

    private enum StatusTone
    {
        Info,
        Success,
        Warning,
        Error,
    }
}
