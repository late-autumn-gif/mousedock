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
    private WriteableBitmap _image, _body;
    private byte[] _input, _output, _bodyPixels;
    private long _retryAfter;

    internal (WriteableBitmap Body, WriteableBitmap Lens) Update(Rect bar, Rect screen, double dpi, out bool leading)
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
        int depth = Math.Min(Math.Min(88, (int)Math.Round(46 * dpi)), available);
        int lens = Math.Min(Math.Min(depth, (int)Math.Round(18 * dpi)), cross / 3);
        if (length < 1 || length > 16384 || lens < 3 || Environment.TickCount64 < _retryAfter)
            return default;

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
            int columns = Math.Max(1, (int)Math.Ceiling(length / (6 * dpi)));
            const int rows = 7;
            int bodyWidth = vertical ? rows : columns;
            int bodyHeight = vertical ? columns : rows;
            if (_body == null || _body.PixelWidth != bodyWidth || _body.PixelHeight != bodyHeight)
            {
                _body = new WriteableBitmap(bodyWidth, bodyHeight, 96, 96, PixelFormats.Pbgra32, null);
                _bodyPixels = new byte[bodyWidth * bodyHeight * 4];
            }
            PaintBody(_input, _bodyPixels, length, depth, columns, rows, vertical, leading, dpi);
            _body.WritePixels(new Int32Rect(0, 0, bodyWidth, bodyHeight), _bodyPixels, bodyWidth * 4, 0);
            return (_body, _image);
        }
        catch (Exception error) when (error is ExternalException or ArgumentException)
        {
            Dispose();
            _retryAfter = Environment.TickCount64 + 2000;
            return default;
        }
    }

    // Averaging a neighborhood per cell softens texture while retaining large color shapes.
    internal static void PaintBody(byte[] input, byte[] output, int length, int depth,
        int columns, int rows, bool vertical, bool leading, double dpi)
    {
        int radius = Math.Max(2, (int)Math.Round(13 * dpi));
        int depthRadius = Math.Max(2, depth / 4);
        for (int row = 0; row < rows; row++)
        {
            double position = row / (double)(rows - 1);
            int sourceRow = (int)Math.Round((depth - 1) * (.16 + .69 * position));
            int alpha = (int)Math.Round(73 + 25 * (1 - position) * (1 - position));
            int targetRow = leading ? row : rows - 1 - row;
            for (int col = 0; col < columns; col++)
            {
                int center = (int)((col + .5) * length / columns);
                int red = 0, green = 0, blue = 0, count = 0;
                for (int y = Math.Max(0, sourceRow - depthRadius); y <= Math.Min(depth - 1, sourceRow + depthRadius); y += 3)
                {
                    int sourceY = leading ? depth - 1 - y : y;
                    for (int x = Math.Max(0, center - radius); x <= Math.Min(length - 1, center + radius); x += 3)
                    {
                        int source = 4 * (vertical ? x * depth + sourceY : sourceY * length + x);
                        blue += input[source];
                        green += input[source + 1];
                        red += input[source + 2];
                        count++;
                    }
                }

                int luminance = (54 * red + 183 * green + 19 * blue) / (256 * count);
                int destination = 4 * (vertical ? col * rows + targetRow : targetRow * columns + col);
                output[destination] = Transmit(blue / count, luminance, alpha);
                output[destination + 1] = Transmit(green / count, luminance, alpha);
                output[destination + 2] = Transmit(red / count, luminance, alpha);
                output[destination + 3] = (byte)alpha;
            }
        }

        static byte Transmit(int channel, int luminance, int alpha)
        {
            int saturated = Math.Clamp(luminance + (channel - luminance) * 17 / 10, 0, 255);
            return (byte)((saturated * 9 + 255) * alpha / 2550);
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
            int source = (int)Math.Round((Math.Min(depth, lens + 2) - 1) * curvature * curvature);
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
        _image = _body = null;
        _input = _output = _bodyPixels = null;
    }
}
