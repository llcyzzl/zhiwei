using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Zhiwei.Core;

namespace Zhiwei.App;

/// <summary>
/// 主窗口：启动默认不显示（--show-main 用于人工验证），提供“手动测试”按钮/F5，
/// 在光标处显示取词浮条。正式产品的主窗口/设置页在后续版本实现。
/// </summary>
public partial class MainWindow : System.Windows.Window
{
    public MainWindow()
    {
        InitializeComponent();
        VersionText.Text = $"v{AppInfo.Version} · .NET {Environment.Version} · {(Environment.Is64BitProcess ? "x64" : "x86")}";
    }

    /// <summary>点击“手动测试”按钮或按 F5。</summary>
    public event EventHandler? ManualTestRequested;

    /// <summary>更新状态栏文字（App 在取词/显示浮条后调用）。</summary>
    public void SetStatus(string message, bool isError = false)
    {
        StatusText.Text = message;
        StatusText.Foreground = new SolidColorBrush(
            isError ? Color.FromRgb(0xFF, 0x8B, 0x8B) : Color.FromRgb(0x7C, 0x87, 0x98));
    }

    private void OnManualTestClick(object sender, RoutedEventArgs e)
    {
        ManualTestRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F5)
        {
            ManualTestRequested?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        }
    }
}
