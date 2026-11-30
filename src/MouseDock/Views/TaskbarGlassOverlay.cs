using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using MouseDock.Services;

namespace MouseDock.Views;

internal sealed class TaskbarGlassOverlay : IDisposable
{
    private readonly Dictionary<IntPtr, GlassWindow> _windows = new();
    private readonly DispatcherTimer _timer;
    private readonly TaskbarChangeMonitor _monitor;

    internal TaskbarGlassOverlay(Dispatcher dispatcher)
    {
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background,
            (_, _) => Refresh(), dispatcher);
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
            window.Update(host, bounds, light);
        }
    }

    public void Dispose()
    {
        _timer.Stop();
        _monitor.Dispose();
        foreach (var window in _windows.Values)
            if (window.IsLoaded) window.Close();
        _windows.Clear();
    }

    private sealed class GlassWindow : Window
    {
        private readonly Border _glass = new();
        private (bool Light, bool Vertical)? _appearance;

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
        }

        internal void Update(IntPtr host, Rect bounds, bool light)
        {
            bool vertical = bounds.Height > bounds.Width;
            var appearance = (light, vertical);
            if (_appearance != appearance)
            {
                var tint = light ? Colors.White : Color.FromRgb(26, 41, 59);
                var wash = new LinearGradientBrush { StartPoint = new Point(0, 0),
                    EndPoint = vertical ? new Point(1, 0) : new Point(0, 1) };
                wash.GradientStops.Add(new GradientStop(Palette.WithAlpha(tint, 72), 0));
                wash.GradientStops.Add(new GradientStop(Palette.WithAlpha(tint, 38), .48));
                wash.GradientStops.Add(new GradientStop(Palette.WithAlpha(tint, 67), 1));
                wash.Freeze();
                _glass.Background = wash;
                var edge = new SolidColorBrush(Palette.WithAlpha(Colors.White, light ? (byte)99 : (byte)57));
                edge.Freeze();
                _glass.BorderBrush = edge;
                _glass.BorderThickness = vertical ? new Thickness(1, 0, 1, 0) : new Thickness(0, 1, 0, 1);
                _appearance = appearance;
            }

            TaskbarAnchor.Move(this, bounds);
            bool visible = !SystemParameters.HighContrast &&
                TaskbarAnchor.EnsureOrder(this, false, false, bounds, host);
            if (Opacity != (visible ? 1 : 0)) Opacity = visible ? 1 : 0;
        }
    }
}
