namespace Zhiwei.Native.Windows;

/// <summary>屏幕坐标（物理像素，左上角原点，多屏可为负）。</summary>
public readonly record struct PixelPoint(int X, int Y);

/// <summary>屏幕矩形（物理像素）。</summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;

    public int Bottom => Y + Height;

    public bool Contains(PixelPoint point) =>
        point.X >= X && point.X < Right && point.Y >= Y && point.Y < Bottom;
}
