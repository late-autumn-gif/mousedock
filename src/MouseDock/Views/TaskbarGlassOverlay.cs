using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MouseDock.Services;

namespace MouseDock.Views;

internal sealed class TaskbarGlassOverlay : IDisposable
{
    private readonly Dictionary<IntPtr, GlassWindow> _windows = new();
    private readonly DispatcherTimer _timer, _frames, _pointer;
    private readonly TaskbarChangeMonitor _monitor;
    private bool _pointerDragging;
    private Point? _pressOrigin;
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);
    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }

    internal TaskbarGlassOverlay(Dispatcher dispatcher, Func<(bool Pressed, Point Position)> readPointer = null)
    {
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background,
            (_, _) => Refresh(), dispatcher);
        _frames = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(100)
        };
        _frames.Tick += (_, _) =>
        {
            foreach (var window in _windows.Values) window.RefreshRefraction(_pointerDragging);
        };
        _pointer = new DispatcherTimer(DispatcherPriority.Input, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        _pointer.Tick += (_, _) => UpdatePointer((readPointer ?? ReadPointer)());
        _monitor = new TaskbarChangeMonitor(dispatcher, Refresh);
        Refresh();
    }

    internal void Refresh()
    {
        var bars = TaskbarAnchor.VisibleTaskbars();
        foreach (var stale in _windows.Keys.Except(bars.Keys).ToArray())
        {
            _windows[stale].Close();
            _windows.Remove(stale);
        }

        bool light = TaskbarWindow.SystemForeground() == Colors.Black;
        foreach (var (host, bounds) in bars)
        {
            if (!_windows.TryGetValue(host, out var window))
            {
                window = new GlassWindow();
                _windows.Add(host, window);
                window.Show();
            }
            window.Update(host, bounds, light, _pointerDragging);
        }
        bool visible = _windows.Values.Any(window => window.CanShow);
        _frames.IsEnabled = visible;
        _pointer.IsEnabled = visible || _pointerDragging;
    }

    private static (bool Pressed, Point Position) ReadPointer()
    {
        bool pressed = GetAsyncKeyState(1) < 0 || GetAsyncKeyState(2) < 0;
        return GetCursorPos(out var pointer) ? (pressed, new Point(pointer.X, pointer.Y))
            : (pressed, new Point(double.NaN, double.NaN));
    }

    private void UpdatePointer((bool Pressed, Point Position) pointer)
    {
        bool wasDragging = _pointerDragging;
        if (!pointer.Pressed)
        {
            _pressOrigin = null;
            _pointerDragging = false;
        }
        else
        {
            if (_pressOrigin == null && _windows.Values.Any(window => window.ContainsPointer(pointer.Position)))
                _pressOrigin = pointer.Position;
            if (_pressOrigin is Point origin)
                _pointerDragging |= Math.Abs(pointer.Position.X - origin.X) >= SystemParameters.MinimumHorizontalDragDistance ||
                    Math.Abs(pointer.Position.Y - origin.Y) >= SystemParameters.MinimumVerticalDragDistance;
        }
        if (wasDragging != _pointerDragging) InvalidateIcons();
    }

    private void InvalidateIcons()
    {
        foreach (var window in _windows.Values) window.InvalidateIcons();
    }

    public void Dispose()
    {
        _timer.Stop();
        _frames.Stop();
        _pointer.Stop();
        _monitor.Dispose();
        foreach (var window in _windows.Values)
            if (window.IsLoaded) window.Close();
        _windows.Clear();
    }

    private sealed class GlassWindow : Window
    {
        private readonly GlassRim _glass = new();
        private readonly TaskbarGlassRefraction _refraction = new();
        private readonly TaskbarGlassIcons _icons = new();
        private IntPtr _host;
        private BitmapSource _iconFrame;
        private Rect _bounds, _screen;
        private (bool Light, bool Vertical)? _appearance;
        private long _showDeadline;
        internal bool CanShow { get; private set; }

        internal GlassWindow()
        {
            Title = "MouseDock 玻璃任务栏";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ShowActivated = false;
            Focusable = false;
            IsHitTestVisible = false;
            Width = Height = 1;
            UseLayoutRounding = true;
            Opacity = 0;
            Content = _glass;
            SourceInitialized += (_, _) => TaskbarAnchor.Configure(this, clickThrough: true);
            Closed += (_, _) => _refraction.Dispose();
        }

        internal void Update(IntPtr host, Rect bounds, bool light, bool pointerDragging)
        {
            bool vertical = bounds.Height > bounds.Width;
            var appearance = (light, vertical);
            if (_appearance != appearance)
            {
                _glass.SetAppearance(light, vertical);
                _appearance = appearance;
            }

            if (_host != IntPtr.Zero && (_bounds != bounds || _host != host)) InvalidateIcons();
            _host = host;
            _bounds = bounds;
            var screen = System.Windows.Forms.Screen.FromHandle(host).Bounds;
            _screen = new Rect(screen.X, screen.Y, screen.Width, screen.Height);
            TaskbarAnchor.Move(this, bounds);
            bool visible = !SystemParameters.HighContrast &&
                TaskbarAnchor.EnsureOrder(this, false, false, bounds, host);
            if (CanShow == visible) return;
            CanShow = visible;
            if (visible)
            {
                // Keep the native taskbar visible until the complete first frame is ready.
                // Some Explorer layouts do not support icon capture, so bound the wait.
                _showDeadline = Environment.TickCount64 + 1200;
                RefreshRefraction(pointerDragging);
                return;
            }
            Opacity = 0;
            _refraction.Dispose();
            InvalidateIcons();
            _glass.SetMaterial(null, null, false, null);
        }

        internal bool ContainsPointer(Point point) => CanShow && _bounds.Contains(point);

        internal void InvalidateIcons()
        {
            _icons.Invalidate();
            _iconFrame = null;
            _glass.ClearIcons();
        }

        internal void RefreshRefraction(bool pointerDragging)
        {
            if (!CanShow) return;
            double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
            var (body, lens) = _refraction.Update(_bounds, _screen, dpi, out bool leading);
            if (!pointerDragging) _iconFrame = _icons.Refresh(_host, _bounds, dpi, _iconFrame);
            _glass.SetMaterial(body, lens, leading, _iconFrame);
            if (Opacity == 0 && (_iconFrame != null || pointerDragging || Environment.TickCount64 >= _showDeadline))
                Opacity = 1;
        }
    }

    private sealed class GlassRim : FrameworkElement
    {
        private const double RimThickness = 7;
        private LinearGradientBrush _near;
        private LinearGradientBrush _far;
        private LinearGradientBrush _reflection;
        private BitmapSource _body, _image, _icons;
        private bool _leading;

        internal void ClearIcons()
        {
            if (_icons == null) return;
            _icons = null;
            InvalidateVisual();
        }

        internal void SetMaterial(BitmapSource body, BitmapSource image, bool leading, BitmapSource icons)
        {
            if (ReferenceEquals(_body, body) && ReferenceEquals(_image, image) && _leading == leading && ReferenceEquals(_icons, icons)) return;
            _body = body;
            _image = image;
            _leading = leading;
            _icons = icons;
            InvalidateVisual();
        }

        internal void SetAppearance(bool light, bool vertical)
        {
            var axis = vertical ? new Point(1, 0) : new Point(0, 1);
            var white = Colors.White;
            var blue = Color.FromRgb(165, 218, 249);
            var shadow = Color.FromRgb(16, 30, 44);
            var pearl = Color.FromRgb(231, 243, 252);
            _reflection = CreateBrush(axis,
                new GradientStop(Palette.WithAlpha(white, light ? (byte)85 : (byte)65), 0),
                new GradientStop(Palette.WithAlpha(pearl, light ? (byte)48 : (byte)34), .17),
                new GradientStop(Palette.WithAlpha(pearl, 9), .37),
                new GradientStop(Palette.WithAlpha(shadow, light ? (byte)8 : (byte)27), .69),
                new GradientStop(Palette.WithAlpha(blue, 31), .91),
                new GradientStop(Palette.WithAlpha(pearl, 46), 1));
            _near = CreateBrush(axis,
                new GradientStop(Palette.WithAlpha(shadow, 63), 0),
                new GradientStop(Palette.WithAlpha(white, 171), .15),
                new GradientStop(Palette.WithAlpha(pearl, 101), .3),
                new GradientStop(Palette.WithAlpha(blue, 32), .56),
                new GradientStop(Palette.WithAlpha(pearl, 0), 1));
            _far = CreateBrush(axis,
                new GradientStop(Palette.WithAlpha(shadow, 0), 0),
                new GradientStop(Palette.WithAlpha(shadow, 48), .35),
                new GradientStop(Palette.WithAlpha(blue, 94), .62),
                new GradientStop(Palette.WithAlpha(pearl, 143), .79),
                new GradientStop(Palette.WithAlpha(shadow, 86), 1));
            InvalidateVisual();
        }

        private static LinearGradientBrush CreateBrush(Point axis, params GradientStop[] stops)
        {
            var brush = new LinearGradientBrush(new GradientStopCollection(stops), new Point(0, 0), axis);
            brush.Freeze();
            return brush;
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            var size = RenderSize;
            bool vertical = size.Height > size.Width;
            double rim = Math.Min(RimThickness, (vertical ? size.Width : size.Height) / 2);
            if (_near == null || rim <= 0) return;

            var surface = new Rect(size);
            if (_body != null) drawingContext.DrawImage(_body, surface);
            if (_image != null)
            {
                // Source and target are already aligned in physical monitor pixels.
                var dpi = VisualTreeHelper.GetDpi(this);
                double width = _image.PixelWidth / dpi.DpiScaleX;
                double height = _image.PixelHeight / dpi.DpiScaleY;
                var lens = vertical
                    ? new Rect(_leading ? 0 : size.Width - width, 0, width, size.Height)
                    : new Rect(0, _leading ? 0 : size.Height - height, size.Width, height);
                drawingContext.DrawImage(_image, lens);
            }

            drawingContext.DrawRectangle(_reflection, null, surface);

            // Draw the upper shoulder and lower glass lip over the transmitted color.
            var near = vertical ? new Rect(0, 0, rim, size.Height) : new Rect(0, 0, size.Width, rim);
            var far = vertical ? new Rect(size.Width - rim, 0, rim, size.Height)
                : new Rect(0, size.Height - rim, size.Width, rim);
            drawingContext.DrawRectangle(_near, null, near);
            drawingContext.DrawRectangle(_far, null, far);
            if (_icons != null) drawingContext.DrawImage(_icons, surface);
        }
    }
}
