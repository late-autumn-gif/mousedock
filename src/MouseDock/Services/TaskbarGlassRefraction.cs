using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;
using Imaging = System.Drawing.Imaging;

namespace MouseDock.Services;

/// <summary>Samples the narrow desktop strip immediately beside the taskbar and bends it into the glass.</summary>
internal sealed class TaskbarGlassRefraction : IDisposable
{
    private Drawing.Bitmap _sample;
    private Drawing.Graphics _graphics;
    private WriteableBitmap _image;
    private byte[] _input, _output;
    private long _retryAfter;

    internal WriteableBitmap Update(Rect bar, Rect screen, double dpi, out bool leading)
    {
        bool vertical = bar.Height > bar.Width;
        // Sample the desktop-facing edge. The opposite edge is usually flush with the monitor.
        leading = vertical ? bar.Left + bar.Width / 2 > screen.Left + screen.Width / 2
            : bar.Top + bar.Height / 2 > screen.Top + screen.Height / 2;
        int length = (int)(vertical ? bar.Height : bar.Width);
        int cross = (int)(vertical ? bar.Width : bar.Height);
        int edge = (int)(vertical ? (leading ? bar.Left : bar.Right) : (leading ? bar.Top : bar.Bottom));
        int available = (int)(vertical ? (leading ? edge - screen.Left : screen.Right - edge)
            : (leading ? edge - screen.Top : screen.Bottom - edge));
        int depth = Math.Min(Math.Min(30, (int)Math.Round(18 * dpi)), available);
        int lens = Math.Min(depth, cross / 3);
        if (length < 1 || length > 16384 || lens < 3 || Environment.TickCount64 < _retryAfter)
            return null;

        int width = vertical ? depth : length;
        int height = vertical ? length : depth;
        int imageWidth = vertical ? lens : length;
        int imageHeight = vertical ? length : lens;
        try
        {
            if (_sample == null || _sample.Width != width || _sample.Height != height)
            {
                Dispose();
                _sample = new Drawing.Bitmap(width, height, Imaging.PixelFormat.Format32bppRgb);
                _graphics = Drawing.Graphics.FromImage(_sample);
                _input = new byte[width * height * 4];
            }
            if (_image == null || _image.PixelWidth != imageWidth || _image.PixelHeight != imageHeight)
            {
                _image = new WriteableBitmap(imageWidth, imageHeight, 96, 96, PixelFormats.Pbgra32, null);
                _output = new byte[imageWidth * imageHeight * 4];
            }

            int across = leading ? edge - depth : edge;
            _graphics.CopyFromScreen(vertical ? across : (int)bar.Left,
                vertical ? (int)bar.Top : across, 0, 0, _sample.Size);
            var pixels = _sample.LockBits(new Drawing.Rectangle(0, 0, width, height),
                Imaging.ImageLockMode.ReadOnly, Imaging.PixelFormat.Format32bppRgb);
            try { Marshal.Copy(pixels.Scan0, _input, 0, _input.Length); }
            finally { _sample.UnlockBits(pixels); }

            BendPixels(_input, _output, length, depth, lens, vertical, leading);
            _image.WritePixels(new Int32Rect(0, 0, imageWidth, imageHeight), _output, imageWidth * 4, 0);
            return _image;
        }
        catch (Exception error) when (error is ExternalException or ArgumentException)
        {
            Dispose();
            _retryAfter = Environment.TickCount64 + 2000;
            return null;
        }
    }

    internal static void BendPixels(byte[] input, byte[] output, int length, int depth, int lens,
        bool vertical, bool leading)
    {
        for (int row = 0; row < lens; row++)
        {
            double position = row / (double)(lens - 1);
            double curvature = 1 - position;
            int alpha = (int)Math.Round(246 * curvature * Math.Min(1, (position + .18) * 4));
            // The lip pulls in more distant pixels, then converges toward the nearest desktop edge.
            int source = (int)Math.Round((depth - 1) * curvature * curvature);
            int fringe = Math.Min(2, (int)Math.Round(curvature * 2));
            int blue = Math.Max(0, source - fringe);
            int red = Math.Min(depth - 1, source + fringe);
            if (leading)
            {
                source = depth - 1 - source;
                blue = depth - 1 - blue;
                red = depth - 1 - red;
            }
            int target = leading ? row : lens - 1 - row;
            for (int along = 0; along < length; along++)
            {
                int destination = 4 * (vertical ? along * lens + target : target * length + along);
                int b = 4 * (vertical ? along * depth + blue : blue * length + along);
                int g = 4 * (vertical ? along * depth + source : source * length + along);
                int r = 4 * (vertical ? along * depth + red : red * length + along);
                output[destination] = (byte)(input[b] * alpha / 255);
                output[destination + 1] = (byte)(input[g + 1] * alpha / 255);
                output[destination + 2] = (byte)(input[r + 2] * alpha / 255);
                output[destination + 3] = (byte)alpha;
            }
        }
    }

    public void Dispose()
    {
        _graphics?.Dispose();
        _sample?.Dispose();
        _graphics = null;
        _sample = null;
        _image = null;
        _input = _output = null;
    }
}
