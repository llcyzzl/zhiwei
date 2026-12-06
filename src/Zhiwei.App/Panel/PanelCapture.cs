using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Zhiwei.App.Panel;

namespace Zhiwei.App;

/// <summary>
/// 开发验收：<c>--panel-capture=&lt;png&gt;</c> 把 <c>--panel-demo</c> 打开的结果面板渲染成 PNG。
/// 仅用于人工/脚本验收，不参与产品运行路径；渲染走 <see cref="RenderTargetBitmap"/>，与屏幕上是否可见无关。
/// </summary>
public partial class App
{
    /// <summary>等卡片内容出现前的最短稳定时间（毫秒）：覆盖面板入场动画（120 ms）与首次布局。</summary>
    private const int CaptureSettleMilliseconds = 700;

    /// <summary>内容就绪后再等一小段，让 SizeToContent 高度变化与最后一次布局落地（毫秒）。</summary>
    private const int CaptureFinalLayoutMilliseconds = 250;

    /// <summary>内容轮询间隔（毫秒）。</summary>
    private const int CapturePollMilliseconds = 80;

    partial void RunPanelCapture(string outputPath)
    {
        _ = RunPanelCaptureAsync(outputPath);
    }

    private async Task RunPanelCaptureAsync(string outputPath)
    {
        var exitCode = 0;

        try
        {
            var demo = GetArgumentValue(Environment.GetCommandLineArgs(), PanelDemoArgument) ?? string.Empty;
            var panel = _panel;
            if (panel is null)
            {
                Trace.TraceError("[panel-capture] 没有已打开的结果面板；请同时传 --panel-demo=<translate|dict|search|ask>。");
                exitCode = 2;
                return;
            }

            // 用户在截图进程存活期间可能切走焦点；截图时不要因失焦自动关闭面板。
            panel.SuppressDeactivateClose = true;

            var timeout = GetCaptureTimeout(demo);
            var stopwatch = Stopwatch.StartNew();
            while (stopwatch.Elapsed < timeout)
            {
                if (!panel.IsShowingPanel)
                {
                    throw new InvalidOperationException("面板在截图前被关闭。");
                }

                panel.UpdateLayout();
                if (stopwatch.ElapsedMilliseconds >= CaptureSettleMilliseconds && IsCaptureContentReady(panel, demo))
                {
                    break;
                }

                await Task.Delay(CapturePollMilliseconds);
            }

            // 内容就绪（或超时）后再等一次布局：面板高度是 SizeToContent，最后一段内容会让窗口变高。
            await Task.Delay(CaptureFinalLayoutMilliseconds);

            if (!panel.IsShowingPanel)
            {
                throw new InvalidOperationException("面板在截图前被关闭。");
            }

            panel.UpdateLayout();
            var result = SavePanelPng(panel, outputPath);
            Trace.WriteLine(
                $"[panel-capture] saved demo={demo} path={result.Path} bytes={result.Bytes} "
                + $"pixels={result.PixelWidth}x{result.PixelHeight} dpi={result.DpiX:0.##} waitMs={stopwatch.ElapsedMilliseconds}");
        }
        catch (Exception exception)
        {
            Trace.TraceError($"[panel-capture] 截图失败: {exception}");
            exitCode = 1;
        }
        finally
        {
            try
            {
                Application.Current.Shutdown(exitCode);
            }
            catch (Exception exception)
            {
                Trace.TraceError($"[panel-capture] 退出失败: {exception}");
            }
        }
    }

    private static TimeSpan GetCaptureTimeout(string demo) => demo.Trim().ToLowerInvariant() switch
    {
        // 问知乎：来源区 + 流式正文（或限流错误卡）都需要等网络。
        "ask" or "zhihu" => TimeSpan.FromSeconds(10),
        // 搜索：知乎接口可能在无凭据/限流时较快返回错误，留足网络时间。
        "search" => TimeSpan.FromSeconds(9),
        // 在线翻译：MyMemory 单请求可能较慢。
        "translate" or "translation" => TimeSpan.FromSeconds(9),
        _ => TimeSpan.FromSeconds(8),
    };

    /// <summary>判断当前模式的活动卡片是否已有可截图的最终/流式内容（不等网络超时）。</summary>
    private static bool IsCaptureContentReady(ResultPanelWindow panel, string demo)
    {
        if (panel.Content is not FrameworkElement root)
        {
            return false;
        }

        if (IsAskDemo(demo))
        {
            // 来源区还在骨架屏时不截；正文出现首个增量就截（保留流式态：停止按钮 + AI 标注）。
            if (FindVisibleElement(root, "SourceSkeleton") is not null)
            {
                return false;
            }

            if (FindVisibleElement(root, "ErrorPanel") is not null || FindVisibleElement(root, "StateText") is not null)
            {
                return true;
            }

            var answerBox = FindElement<RichTextBox>(root, "AnswerBox");
            return answerBox is not null && ReadRichText(answerBox).Trim().Length > 0;
        }

        // 词典/翻译/搜索：骨架屏消失且某个结果/空/错误视图已显示。
        if (FindVisibleElement(root, "LoadingPanel") is not null)
        {
            return false;
        }

        return FindVisibleElement(root, "DictionaryPanel") is not null
            || FindVisibleElement(root, "TranslationPanel") is not null
            || FindVisibleElement(root, "ResultsList") is not null
            || FindVisibleElement(root, "EmptyPanel") is not null
            || FindVisibleElement(root, "ErrorPanel") is not null;
    }

    private static bool IsAskDemo(string demo) =>
        demo.Trim().ToLowerInvariant() is "ask" or "zhihu";

    private static string ReadRichText(RichTextBox box) =>
        new TextRange(box.Document.ContentStart, box.Document.ContentEnd).Text;

    private static T? FindElement<T>(DependencyObject root, string name) where T : FrameworkElement
    {
        if (root is T element && string.Equals(element.Name, name, StringComparison.Ordinal))
        {
            return element;
        }

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < count; index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            // 折叠子树里的元素不可能被看到，直接剪枝（已折叠的卡片不参与匹配）。
            if (child is FrameworkElement childElement && childElement.Visibility != Visibility.Visible)
            {
                continue;
            }

            var found = FindElement<T>(child, name);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>找当前实际可见的具名元素（<see cref="UIElement.IsVisible"/> 会检查祖先可见性）。</summary>
    private static FrameworkElement? FindVisibleElement(DependencyObject root, string name)
    {
        var element = FindElement<FrameworkElement>(root, name);
        return element is not null && element.IsVisible ? element : null;
    }

    /// <summary>把面板内容按窗口实际 DPI 渲染成 PNG（自动创建目录）。</summary>
    private static CaptureFile SavePanelPng(ResultPanelWindow panel, string outputPath)
    {
        if (panel.Content is not FrameworkElement content)
        {
            throw new InvalidOperationException("面板内容为空，无法渲染。");
        }

        var dpi = VisualTreeHelper.GetDpi(content);
        var dpiScaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        var dpiScaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
        var layoutWidth = content.ActualWidth;
        var layoutHeight = content.ActualHeight;
        if (layoutWidth < 1 || layoutHeight < 1)
        {
            throw new InvalidOperationException($"面板布局尺寸异常：{layoutWidth}x{layoutHeight}。");
        }

        var pixelWidth = (int)Math.Ceiling(layoutWidth * dpiScaleX);
        var pixelHeight = (int)Math.Ceiling(layoutHeight * dpiScaleY);
        var bitmap = new RenderTargetBitmap(pixelWidth, pixelHeight, 96 * dpiScaleX, 96 * dpiScaleY, PixelFormats.Pbgra32);
        bitmap.Render(content);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));

        var fullPath = Path.GetFullPath(outputPath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        using (var stream = File.Create(fullPath))
        {
            encoder.Save(stream);
        }

        var bytes = new FileInfo(fullPath).Length;
        if (bytes == 0)
        {
            throw new InvalidOperationException($"PNG 写入为空：{fullPath}");
        }

        return new CaptureFile(fullPath, bytes, pixelWidth, pixelHeight, 96 * dpiScaleX);
    }

    private sealed record CaptureFile(string Path, long Bytes, int PixelWidth, int PixelHeight, double DpiX);
}
