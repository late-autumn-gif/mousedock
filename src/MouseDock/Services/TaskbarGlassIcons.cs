using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;
using Imaging = System.Drawing.Imaging;

namespace MouseDock.Services;

/// <summary>Renders a glass finish from the native shell's icon silhouettes without repainting the shell itself.</summary>
internal sealed class TaskbarGlassIcons
{
    private static readonly ConcurrentDictionary<IntPtr, byte> ActiveCaptures = new();
    private Rect _layoutBounds;
    private Rect[] _icons = [];
    private long _layoutExpires;
    private Task<BitmapSource> _capture;
    private Rect _captureBounds;
    private long _nextFrame;
    private int _layoutRevision = -1, _revision, _captureRevision;

    internal void Invalidate()
    {
        _revision++;
        _nextFrame = Environment.TickCount64 + 320;
    }

    internal BitmapSource Refresh(IntPtr host, Rect bounds, double dpi, BitmapSource current)
    {
        if (_capture is { IsCompleted: true })
        {
            if (_captureRevision == _revision && _captureBounds == bounds &&
                _capture.IsCompletedSuccessfully && _capture.Result is { } frame)
                current = frame;
            if (_capture.IsFaulted) _ = _capture.Exception;
            _capture = null;
        }
        if (_capture == null && Environment.TickCount64 >= _nextFrame)
        {
            _nextFrame = Environment.TickCount64 + 500;
            _captureBounds = bounds;
            int revision = _captureRevision = _revision;
            if (ActiveCaptures.TryAdd(host, 0))
                _capture = Task.Run(() =>
                {
                    try { return Render(host, bounds, dpi, revision); }
                    finally { ActiveCaptures.TryRemove(host, out _); }
                });
        }
        return current;
    }

    private BitmapSource Render(IntPtr host, Rect bounds, double dpi, int revision)
    {
        int width = (int)bounds.Width, height = (int)bounds.Height;
        if (width <= 0 || height <= 0 || (long)width * height > 2_000_000 ||
            !GetWindowRect(host, out var native) || native.Left != (int)bounds.Left ||
            native.Top != (int)bounds.Top || native.Right - native.Left != width || native.Bottom - native.Top != height)
            return null;

        if (_layoutRevision != revision || _layoutBounds != bounds || Environment.TickCount64 >= _layoutExpires)
        {
            _icons = TaskbarLayoutReader.GlassIconBounds(host, bounds, dpi);
            _layoutBounds = bounds;
            _layoutRevision = revision;
            _layoutExpires = Environment.TickCount64 + 1000;
        }
        if (_icons.Length == 0) return null;

        using var bitmap = new Drawing.Bitmap(width, height, Imaging.PixelFormat.Format32bppRgb);
        using (var graphics = Drawing.Graphics.FromImage(bitmap))
        {
            var dc = graphics.GetHdc();
            try { if (!PrintWindow(host, dc, 2)) return null; }
            finally { graphics.ReleaseHdc(dc); }
        }
        var source = new byte[width * height * 4];
        var bits = bitmap.LockBits(new Drawing.Rectangle(0, 0, width, height),
            Imaging.ImageLockMode.ReadOnly, Imaging.PixelFormat.Format32bppRgb);
        try { Marshal.Copy(bits.Scan0, source, 0, source.Length); }
        finally { bitmap.UnlockBits(bits); }

        var output = new byte[source.Length];
        foreach (var icon in _icons)
            Shade(source, output, width, height, new Int32Rect((int)(icon.X - bounds.X),
                (int)(icon.Y - bounds.Y), (int)icon.Width, (int)icon.Height));

        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, output, width * 4);
        image.Freeze();
        return image;
    }

    internal static void Shade(byte[] source, byte[] output, int stride, int height, Int32Rect icon)
    {
        int left = Math.Max(1, icon.X), top = Math.Max(1, icon.Y);
        int right = Math.Min(stride - 1, icon.X + icon.Width);
        int bottom = Math.Min(height - 1, icon.Y + icon.Height);
        if (right - left < 4 || bottom - top < 4) return;

        // Explorer renders the clear background as black and hover fills as a low-contrast color.
        // Estimate the local fill from the corners so those fills stay outside the icon mask.
        int first = 4 * (top * stride + left);
        int last = 4 * ((bottom - 1) * stride + right - 1);
        int topRight = 4 * (top * stride + right - 1);
        int bottomLeft = 4 * ((bottom - 1) * stride + left);
        int Background(int c) => (source[first + c] + source[last + c] + source[topRight + c] + source[bottomLeft + c]) / 4;
        int blue = Background(0), green = Background(1), red = Background(2);
        int Ink(int p) => Math.Max(Math.Abs(source[p] - blue),
            Math.Max(Math.Abs(source[p + 1] - green), Math.Abs(source[p + 2] - red)));

        bool hasGlyph = false;
        int count = 0, tintBlue = 0, tintGreen = 0, tintRed = 0;
        for (int y = top; y < bottom; y++)
        for (int x = left; x < right; x++)
        {
            int pixel = 4 * (y * stride + x);
            int maximum = Math.Max(source[pixel], Math.Max(source[pixel + 1], source[pixel + 2]));
            int minimum = Math.Min(source[pixel], Math.Min(source[pixel + 1], source[pixel + 2]));
            if (Ink(pixel) < 65) continue;
            hasGlyph = true;
            if (maximum - minimum < 35) continue;
            tintBlue += source[pixel];
            tintGreen += source[pixel + 1];
            tintRed += source[pixel + 2];
            count++;
        }
        // Pull color from the logo, with a neutral blue-gray for system glyphs.
        int faceBlue = count == 0 ? 168 : tintBlue / count;
        int faceGreen = count == 0 ? 146 : tintGreen / count;
        int faceRed = count == 0 ? 130 : tintRed / count;

        if (!hasGlyph) return;

        double halfWidth = (right - left) / 2d, halfHeight = (bottom - top) / 2d;
        double radius = Math.Min(halfWidth, halfHeight) * .55;
        double bevelWidth = Math.Max(1.5, radius * .53);
        for (int y = top; y < bottom; y++)
        for (int x = left; x < right; x++)
        {
            int pixel = 4 * (y * stride + x);
            double nx = (x - left + .5) / (2 * halfWidth);
            double ny = (y - top + .5) / (2 * halfHeight);
            double dx = Math.Abs((nx - .5) * 2 * halfWidth) - halfWidth + radius + .7;
            double dy = Math.Abs((ny - .5) * 2 * halfHeight) - halfHeight + radius + .7;
            double distance = Math.Sqrt(Math.Max(dx, 0) * Math.Max(dx, 0) + Math.Max(dy, 0) * Math.Max(dy, 0))
                + Math.Min(Math.Max(dx, dy), 0) - radius;
            double coverage = Math.Clamp(.5 - distance, 0, 1);
            int ink = Ink(pixel);
            if (coverage == 0 && ink < 27) continue;

            // A curved shoulder carries a broad upper reflection and a bright lower lip.
            double bevel = Math.Clamp(1 + distance / bevelWidth, 0, 1);
            double highlight = .56 * Math.Exp(-Math.Pow((ny - .16 - .08 * nx) / .14, 2)) * (1 - .58 * nx);
            double lip = Math.Clamp((ny - .67) * 3.8, 0, 1);
            double shine = Math.Clamp(highlight + bevel * (.13 + .68 * lip), 0, .94);
            double logo = Math.Clamp((ink - 26) / 62d, 0, 1);
            int alpha = (int)Math.Max(coverage * (174 + 65 * bevel), logo * 244);

            output[pixel] = Channel(faceBlue, source[pixel], 248);
            output[pixel + 1] = Channel(faceGreen, source[pixel + 1], 244 + 9 * lip);
            output[pixel + 2] = Channel(faceRed, source[pixel + 2], 240 + 15 * nx * lip);
            output[pixel + 3] = (byte)alpha;

            byte Channel(int tint, int original, double reflection)
            {
                double face = 28 + tint * (.43 + .23 * lip);
                double mark = 25 + original * .78;
                double material = face + (mark - face) * logo * .84;
                return (byte)((material + (reflection - material) * shine) * alpha / 255);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out NativeRect bounds);
}
