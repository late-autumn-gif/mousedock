using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MouseDock.Services;

// 仅持有一张小尺寸亮度图。场景用原始像素检查重复帧，不依赖复用的位图对象或时间戳。
internal sealed class WallpaperSample
{
    internal const int Width = 64, Height = 36;
    private readonly int[] pixels = new int[Width * Height];
    private RenderTargetBitmap thumbnail;
    private readonly DrawingVisual visual = new();
    internal long ChangedAt { get; private set; }
    internal bool Ready { get; private set; }

    internal void Read(IntPtr data, int pitch, int width, int height, long now)
    {
        if (data == IntPtr.Zero || width <= 0 || height <= 0 || pitch < width * 4L || (long)pitch * height > int.MaxValue)
            throw new ArgumentException("Invalid wallpaper pixel buffer.");
        bool changed = !Ready;
        for (int y = 0; y < Height; y++)
        {
            int row = ((2 * y + 1) * height / (2 * Height)) * pitch;
            for (int x = 0; x < Width; x++)
            {
                int offset = row + ((2 * x + 1) * width / (2 * Width)) * 4;
                int value = Marshal.ReadInt32(data, offset) & 0xFFFFFF;
                int index = y * Width + x;
                changed |= value != pixels[index];
                pixels[index] = value;
            }
        }
        if (changed) ChangedAt = now;
        Ready = true;
    }

    internal void Read(Brush background)
    {
        thumbnail ??= new RenderTargetBitmap(Width, Height, 96, 96, PixelFormats.Pbgra32);
        thumbnail.Clear();
        using (var dc = visual.RenderOpen())
            dc.DrawRectangle(background, null, new Rect(0, 0, Width, Height));
        try
        {
            thumbnail.Render(visual);
            thumbnail.CopyPixels(pixels, Width * 4, 0);
        }
        finally { using (visual.RenderOpen()) { } } // 解除对媒体播放器和上一幅图片的引用。
        Ready = true;
    }

    internal Color Average(Rect bounds, Size size)
    {
        int left = Math.Clamp((int)(bounds.Left * Width / size.Width), 0, Width - 1);
        int right = Math.Clamp((int)Math.Ceiling(bounds.Right * Width / size.Width), left + 1, Width);
        int top = Math.Clamp((int)(bounds.Top * Height / size.Height), 0, Height - 1);
        int bottom = Math.Clamp((int)Math.Ceiling(bounds.Bottom * Height / size.Height), top + 1, Height);
        int r = 0, g = 0, b = 0, count = (bottom - top) * (right - left);
        for (int y = top; y < bottom; ++y)
            for (int x = left; x < right; ++x)
            {
                int rgb = pixels[y * Width + x];
                r += (rgb >> 16) & 255;
                g += (rgb >> 8) & 255;
                b += rgb & 255;
            }
        return Color.FromRgb((byte)(r / count), (byte)(g / count), (byte)(b / count));
    }
}
