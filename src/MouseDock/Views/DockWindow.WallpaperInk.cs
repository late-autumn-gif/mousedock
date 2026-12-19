using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using MouseDock.Controls;
using MouseDock.Models;
using MouseDock.Services;

namespace MouseDock.Views;

public partial class DockWindow
{
    private static readonly Brush WallpaperRim = Rim();
    private static Brush Rim()
    {
        var rim = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(.8, 1) };
        rim.GradientStops.Add(new(Color.FromArgb(184, 255, 255, 255), 0));
        rim.GradientStops.Add(new(Color.FromArgb(48, 255, 255, 255), .46));
        rim.GradientStops.Add(new(Color.FromArgb(76, 255, 255, 255), 1));
        rim.Freeze();
        return rim;
    }

    private static DropShadowEffect Halo(Color color)
    {
        var shadow = new DropShadowEffect { Color = color, BlurRadius = 3.5, ShadowDepth = .45,
            Direction = 270, Opacity = .94, RenderingBias = RenderingBias.Quality };
        shadow.Freeze();
        return shadow;
    }
    private static readonly Effect LightHalo = Halo(Colors.White), DarkHalo = Halo(Colors.Black);
    private static readonly Brush DarkInk = Solid(Color.FromRgb(10, 16, 24));
    private static readonly Brush LightInk = Solid(Colors.White);
    private readonly WallpaperSample _wallpaperSample = new();
    private readonly DispatcherTimer _wallpaperInkTimer = new(DispatcherPriority.Background)
        { Interval = TimeSpan.FromMilliseconds(300) };
    private bool _inkDirty = true;
    private readonly Dictionary<FrameworkElement, (Brush Ink, Effect Effect)> _originalInk = new();

    private void InitializeWallpaperInk()
    {
        _wallpaperInkTimer.Tick += (_, _) => RefreshWallpaperInk();
        Dashboard.SizeChanged += (_, _) => _inkDirty = true;
        Dashboard.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => _inkDirty = true));
        Closed += (_, _) => { _wallpaperInkTimer.Stop(); _originalInk.Clear(); };
    }

    private void ApplyWallpaperInk(ThemePreset theme)
    {
        _inkDirty = true;
        var ink = theme.IsLight ? DarkInk : LightInk;
        Foreground = GlyphBrush = ink;
        TextElement.SetForeground(Root, ink);
        FooterText.Foreground = ThemeNameText.Foreground = SourceText.Foreground = ink;
        TrackBrush = WellBrush = WellEdgeBrush = Brushes.Transparent;
        SetValue(ReadabilityProperty, new ReadabilityBrushes(null, Brushes.Transparent, ink, ink,
            Brushes.Transparent, ink, ink, ink, ink, true));
    }

    private void ResetWallpaperInk()
    {
        foreach (var (element, original) in _originalInk)
        {
            element.SetCurrentValue(InkProperty(element), original.Ink);
            element.SetCurrentValue(EffectProperty, original.Effect);
        }
        _originalInk.Clear();
    }

    private static DependencyProperty InkProperty(FrameworkElement element) =>
        element is DeviceGlyph ? DeviceGlyph.GlyphBrushProperty : TextElement.ForegroundProperty;

    internal void InvalidateWheelInk() => _inkDirty = true;

    private void RefreshWallpaperInk()
    {
        if (!WallpaperVisible || Root.ActualWidth < 1 || Root.ActualHeight < 1 || !Dashboard.IsVisible) return;
        if (!_inkDirty && _wallpaperSceneDrawing == null && _wallpaperVideo == null) return;
        _inkDirty = false;
        var sample = _wallpaperSceneDrawing == null ? null : _sceneCapture?.Sample;
        if (sample == null || !sample.Ready)
        {
            sample = _wallpaperSample;
            if (Root.Background == null) return;
            try { sample.Read(Root.Background); }
            catch (Exception error) when (error is InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException)
            {
                // 媒体源切换或图形设备重置期间保持上一次字色。
                _inkDirty = true;
                return;
            }
        }
        // 虚拟列表和小组件可能重建，不能通过字典长期持有已经离开的元素。
        foreach (var element in _originalInk.Keys)
            if (!element.IsLoaded || !Dashboard.IsAncestorOf(element)) _originalInk.Remove(element);
        Visit(Dashboard);

        void Visit(DependencyObject node)
        {
            if (node is UIElement { IsVisible: false }) return;
            if (node is DpiStageDetails details && details.Overview.IsVisible)
            {
                var marks = details.Marks;
                var bounds = new Rect(marks.TranslatePoint(new Point(), Root), marks.RenderSize);
                var bg = sample.Average(bounds, Root.RenderSize);
                var ink = ColorContrast.Ratio(bg, Colors.Black) >= 4.6 ? DarkInk : LightInk;
                foreach (System.Windows.Shapes.Rectangle bar in marks.Children)
                {
                    Brush fill = bar.Opacity == 1 && ColorContrast.Ratio(bg, AccentColor) >= 4.5
                        ? (Brush)details.FindResource("DpiAccent") : ink;
                    if (bar.Fill != fill) bar.SetCurrentValue(System.Windows.Shapes.Shape.FillProperty, fill);
                }
            }
            if (node is DpiWheel wheel)
            {
                var bounds = new Rect(wheel.TranslatePoint(new Point(), Root), wheel.RenderSize);
                var background = sample.Average(bounds, Root.RenderSize);
                var ink = ColorContrast.Ratio(background, Colors.Black) >= 4.6 ? DarkInk : LightInk;
                var accent = ColorContrast.Ratio(background, AccentColor) >= 4.5 ? (Brush)wheel.FindResource("DpiAccent") : ink;
                wheel.Rail.SetCurrentValue(ForegroundProperty, accent);
                wheel.Rail.SetCurrentValue(BackgroundProperty, ink);
                if (FindVisualElement<DpiWheelPanel>(wheel, "Drum") is { } drum)
                {
                    drum.SetCurrentValue(DpiWheelPanel.InkProperty, ink);
                    drum.SetCurrentValue(DpiWheelPanel.AccentProperty, accent);
                }
            }
            if (node is TextBlock or DeviceGlyph or Button or TextBox)
            {
                var element = (FrameworkElement)node;
                if (element.ActualWidth > 0 && element.ActualHeight > 0)
                {
                    var bounds = new Rect(element.TranslatePoint(new Point(), Root), element.RenderSize);
                    var color = sample.Average(bounds, Root.RenderSize);
                    var property = InkProperty(element);
                    var existing = (Brush)element.GetValue(property);
                    if (!_originalInk.TryGetValue(element, out var original))
                        _originalInk.Add(element, original = (existing, element.Effect));
                    // 亮度接近临界点时沿用当前方向，避免慢速渐变引起黑白来回切换。
                    bool dark = ColorContrast.Ratio(color, Colors.Black) >= (existing == DarkInk ? 4.3 : 4.9);
                    Brush chosen = dark ? DarkInk : LightInk;
                    if (element is TextBlock { Name: "Number", TemplatedParent: ListBoxItem { IsSelected: true } } &&
                        ColorContrast.Ratio(color, AccentColor) >= 4.5)
                        chosen = (Brush)element.FindResource("DpiAccent");
                    if (element is TextBlock { Name: "Pct", DataContext: DeviceInfo device } &&
                        (device.IsChargingActive || AppearanceColors.IsLowBattery(device.Level, LowBatteryThreshold)))
                    {
                        var tint = device.IsChargingActive
                            ? (dark ? Color.FromRgb(0, 73, 52) : Color.FromRgb(142, 255, 215))
                            : (dark ? Color.FromRgb(121, 17, 27) : Color.FromRgb(255, 184, 166));
                        if (ColorContrast.Ratio(color, tint) >= 4.5)
                            chosen = existing is SolidColorBrush old && old.Color == tint ? old : Solid(tint);
                    }
                    if (existing != chosen) element.SetCurrentValue(property, chosen);
                    if (element is not (Button or TextBox) || element is Button { Content: Viewbox or Grid, DataContext: not DeviceInfo })
                    {
                        Effect effect = dark ? LightHalo : DarkHalo;
                        if (element.Effect != effect) element.SetCurrentValue(EffectProperty, effect);
                    }
                }
            }
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) Visit(VisualTreeHelper.GetChild(node, i));
        }
    }
}
