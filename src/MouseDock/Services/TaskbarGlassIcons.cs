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
            current = _captureRevision == _revision && _captureBounds == bounds &&
                _capture.IsCompletedSuccessfully ? _capture.Result : null;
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

        for (int y = top; y < bottom; y++)
        for (int x = left; x < right; x++)
        {
            int pixel = 4 * (y * stride + x);
            int ink = Ink(pixel);
            if (ink < 27) continue;
            double mask = Math.Min(1, (ink - 26) / 49d);
            double falloff = (y - top) / (double)(bottom - top - 1);
            double bevel = Math.Clamp((ink - Ink(pixel - 4 * stride) + ink - Ink(pixel - 4)) / 230d, 0, 1);
            double shade = Math.Clamp((ink - Ink(pixel + 4 * stride)) / 160d, 0, 1);
            double reflection = Math.Clamp(.52 - .28 * falloff + .52 * bevel - .17 * shade, .12, .93);
            int alpha = (int)(mask * (204 + 46 * bevel));
            output[pixel] = Channel(245, source[pixel], reflection, alpha);
            output[pixel + 1] = Channel(235, source[pixel + 1], reflection, alpha);
            output[pixel + 2] = Channel(215, source[pixel + 2], reflection, alpha);
            output[pixel + 3] = (byte)alpha;
        }

        static byte Channel(int light, int original, double reflection, int alpha) =>
            (byte)((original * (1 - reflection) + light * reflection) * alpha / 255);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out NativeRect bounds);
}
