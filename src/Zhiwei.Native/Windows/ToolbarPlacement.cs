namespace Zhiwei.Native.Windows;

/// <summary>
/// 纯函数：给定光标锚点、显示器工作区与 DPI，算出浮条的物理像素矩形。
/// 规则（docs/01 §8.2）：光标右下 +8px；右侧/下方放不下时翻到左侧/上方；最后夹紧到工作区。
/// 不依赖窗口句柄，便于单测与手工验证；浮条不跨显示器。
/// </summary>
public static class ToolbarPlacement
{
    /// <summary>计算浮条矩形（物理像素）。</summary>
    /// <param name="anchor">光标位置（物理像素）。</param>
    /// <param name="workArea">锚点所在显示器的工作区（物理像素，不含任务栏）。</param>
    /// <param name="widthDip">浮条宽度（DIP）。</param>
    /// <param name="heightDip">浮条高度（DIP）。</param>
    /// <param name="gapDip">光标与浮条间距（DIP）。</param>
    /// <param name="dpi">目标显示器 DPI（96 = 100%）。</param>
    public static PixelRect Calculate(
        PixelPoint anchor,
        PixelRect workArea,
        int widthDip,
        int heightDip,
        int gapDip,
        int dpi)
    {
        if (dpi <= 0)
        {
            dpi = 96;
        }

        var width = Math.Min(ScaleToPixels(widthDip, dpi), Math.Max(1, workArea.Width));
        var height = Math.Min(ScaleToPixels(heightDip, dpi), Math.Max(1, workArea.Height));
        var gap = ScaleToPixels(gapDip, dpi);

        var x = anchor.X + gap;
        var y = anchor.Y + gap;

        // 右侧放不下：翻到光标左侧；下方放不下：翻到光标上方。
        if (x + width > workArea.Right)
        {
            x = anchor.X - gap - width;
        }

        if (y + height > workArea.Bottom)
        {
            y = anchor.Y - gap - height;
        }

        x = Math.Clamp(x, workArea.X, workArea.Right - width);
        y = Math.Clamp(y, workArea.Y, workArea.Bottom - height);
        return new PixelRect(x, y, width, height);
    }

    private static int ScaleToPixels(int dip, int dpi) =>
        (int)Math.Round(dip * (dpi / 96.0), MidpointRounding.AwayFromZero);
}
