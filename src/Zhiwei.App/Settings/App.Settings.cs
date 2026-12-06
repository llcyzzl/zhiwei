using System.Diagnostics;
using System.Windows;
using Zhiwei.App.Settings;

namespace Zhiwei.App;

/// <summary>
/// 应用编排的设置窗口部分（可选文件，实现 App.xaml.cs 中声明的 <c>partial void ShowSettingsWindow()</c>）。
/// 入口：<c>zhiwei.exe --show-settings</c>（OnStartup 在 ApplicationIdle 优先级调用）。
/// </summary>
public partial class App
{
    private SettingsWindow? _settingsWindow;

    /// <summary>
    /// 打开设置窗口；已在显示时复用同一实例（最小化则还原并置前），关闭后引用置空以便再次打开。
    /// 窗口创建失败不崩溃常驻进程，仅记录脱敏日志并提示。
    /// </summary>
    partial void ShowSettingsWindow()
    {
        if (_settingsWindow is not null)
        {
            if (_settingsWindow.WindowState == WindowState.Minimized)
            {
                _settingsWindow.WindowState = WindowState.Normal;
            }

            _settingsWindow.Show();
            _settingsWindow.Activate();
            Trace.WriteLine("[settings] reuse existing window");
            return;
        }

        SettingsWindow? window = null;
        try
        {
            window = new SettingsWindow(_services.SecretStore, _services.ZhihuSearch);
            window.Closed += (_, _) =>
            {
                if (ReferenceEquals(_settingsWindow, window))
                {
                    _settingsWindow = null;
                }

                Trace.WriteLine("[settings] window closed");
            };

            _settingsWindow = window;
            window.Show();
            window.Activate();
            Trace.WriteLine("[settings] window opened");
        }
        catch (Exception ex)
        {
            if (window is not null)
            {
                window.Close();
            }

            _settingsWindow = null;
            // 只记录异常类型，避免任何敏感信息进入日志。
            Trace.TraceError($"[settings] open failed type={ex.GetType().Name}");
            MessageBox.Show(
                "设置窗口打开失败，请查看日志后重试。",
                "知微设置",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }
}
