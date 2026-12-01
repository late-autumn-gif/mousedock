using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using MouseDock.Services;

namespace MouseDock.Controls;

internal sealed class BatteryOrb : FrameworkElement
{
    public static readonly DependencyProperty LevelProperty = DependencyProperty.Register(
        nameof(Level), typeof(int), typeof(BatteryOrb),
        new FrameworkPropertyMetadata(-1, FrameworkPropertyMetadataOptions.AffectsRender,
            (sender, e) => ((BatteryOrb)sender).UpdateLevel((int)e.OldValue)));

    private static readonly DependencyProperty PhaseProperty = DependencyProperty.Register(
        "Phase", typeof(double), typeof(BatteryOrb), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
    private static readonly DependencyProperty FillLevelProperty = DependencyProperty.Register(
        "FillLevel", typeof(double), typeof(BatteryOrb), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public int Level { get => (int)GetValue(LevelProperty); set => SetValue(LevelProperty, value); }
    internal Color Accent { get; init; }
    internal Color Low { get; init; }
    internal int LowThreshold { get; init; }
    internal bool UseStatusColors { get; init; }
    private bool running;

    public BatteryOrb()
    {
        Loaded += (_, _) => UpdateMotion();
        Unloaded += (_, _) => StopMotion();
        IsVisibleChanged += (_, _) => UpdateMotion();
    }

    private void UpdateLevel(int oldLevel)
    {
        double next = Math.Clamp(Level, 0, 100);
        double current = (double)GetValue(FillLevelProperty);
        BeginAnimation(FillLevelProperty, null);
        SetValue(FillLevelProperty, next);
        if (oldLevel >= 0 && Level >= 0 && IsVisible && IsLoaded && SystemParameters.ClientAreaAnimation &&
            !SystemParameters.HighContrast && current != next)
        {
            var rise = new DoubleAnimation(current, next, TimeSpan.FromMilliseconds(460))
            {
                FillBehavior = FillBehavior.Stop,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Timeline.SetDesiredFrameRate(rise, 30);
            BeginAnimation(FillLevelProperty, rise);
        }
        UpdateMotion();
    }

    private void UpdateMotion()
    {
        if (IsLoaded && IsVisible && Level is > 0 and < 100 && SystemParameters.ClientAreaAnimation &&
            !SystemParameters.HighContrast)
        {
            if (running) return;
            running = true;
            var wave = new DoubleAnimation(0, 2 * Math.PI, TimeSpan.FromSeconds(2.8)) { RepeatBehavior = RepeatBehavior.Forever };
            Timeline.SetDesiredFrameRate(wave, 30);
            BeginAnimation(PhaseProperty, wave);
        }
        else StopMotion();
    }

    private void StopMotion()
    {
        if (!running) return;
        running = false;
        BeginAnimation(PhaseProperty, null);
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (ActualWidth < 4 || ActualHeight < 4) return;
        int level = Math.Clamp(Level, -1, 100);
        Color color = UseStatusColors && level >= 0 && level <= LowThreshold ? Low : Accent;
        var center = new Point(ActualWidth * .5, ActualHeight * .5);
        double radius = Math.Min(ActualWidth, ActualHeight) * .5 - 1.5;
        var glass = new RadialGradientBrush(Color.FromArgb(12, 207, 253, 255), Color.FromArgb(60, 104, 193, 218))
        {
            Center = new Point(.48, .40), GradientOrigin = new Point(.44, .30), RadiusX = .60, RadiusY = .65
        };
        drawing.DrawEllipse(glass, null, center, radius, radius);
        drawing.PushClip(new EllipseGeometry(center, radius - .7, radius - .7));
        double displayed = (double)GetValue(FillLevelProperty);
        if (level >= 0 && displayed > 0)
        {
            double phase = (double)GetValue(PhaseProperty);
            double fill = center.Y + radius - 2 * radius * displayed / 100d;
            double ripple = displayed >= 100 ? 0 : Math.Min(1.8, Math.Min(fill - center.Y + radius, center.Y + radius - fill) * .62);
            if (displayed >= 100) fill -= 1;
            var clear = Palette.Mix(color, Color.FromRgb(217, 255, 253), .47);
            DrawWave(drawing, center, radius, fill - .8, ripple, phase, .94, clear, color, false);
            DrawWave(drawing, center, radius, fill + .9, ripple, -phase + 1.6, 1.13, clear, color, displayed < 100);
        }
        var reflection = new RadialGradientBrush(Color.FromArgb(175, 248, 255, 255), Color.FromArgb(0, 248, 255, 255))
        {
            Center = new Point(.30, .19), GradientOrigin = new Point(.30, .19), RadiusX = .33, RadiusY = .16
        };
        drawing.DrawEllipse(reflection, null, center, radius, radius);
        drawing.Pop();
        var rim = new LinearGradientBrush(Color.FromArgb(222, 220, 255, 255), WithAlpha(168, color), 112);
        drawing.DrawEllipse(null, new Pen(rim, .95), center, radius, radius);
    }

    private static void DrawWave(DrawingContext drawing, Point center, double radius, double fill,
        double amplitude, double phase, double frequency, Color clear, Color color, bool showCrest)
    {
        var liquid = new StreamGeometry();
        double left = center.X - radius, bottom = center.Y + radius + 1;
        var wave = new Point[25];
        for (int i = 0; i < wave.Length; i++)
        {
            double position = i / (double)(wave.Length - 1);
            double height = fill + Math.Sin(position * Math.PI * 2 * frequency + phase) * amplitude;
            wave[i] = new Point(left + radius * 2 * position, height);
        }
        using (var geometry = liquid.Open())
        {
            geometry.BeginFigure(new Point(left, bottom), true, true);
            geometry.PolyLineTo(wave, true, false);
            geometry.LineTo(new Point(center.X + radius, bottom), true, false);
        }
        liquid.Freeze();
        var gradient = new LinearGradientBrush(WithAlpha(showCrest ? (byte)174 : (byte)112, clear),
            WithAlpha(showCrest ? (byte)206 : (byte)137, color), 90);
        drawing.DrawGeometry(gradient, null, liquid);
        if (!showCrest) return;
        var crest = new StreamGeometry();
        using (var geometry = crest.Open())
        {
            geometry.BeginFigure(wave[0], false, false);
            geometry.PolyLineTo(wave, true, false);
        }
        crest.Freeze();
        drawing.DrawGeometry(null, new Pen(new SolidColorBrush(WithAlpha(186, clear)), .78), crest);
    }

    private static Color WithAlpha(byte alpha, Color color) => Color.FromArgb(alpha, color.R, color.G, color.B);
}

internal sealed class OrbNumber : Decorator
{
    internal static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(OrbNumber), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }

    private readonly TextBlock metrics;
    private readonly Brush ink;
    private readonly Pen outline;

    internal OrbNumber(TextBlock metrics, Brush ink)
    {
        this.metrics = metrics;
        this.ink = ink;
        Child = metrics;
        metrics.Foreground = ink;
        metrics.Opacity = 0;
        metrics.SetBinding(TextBlock.TextProperty, new Binding(nameof(Text)) { Source = this });
        var color = (ink as SolidColorBrush)?.Color ?? Colors.White;
        var stroke = ColorContrast.Ratio(color, Colors.Black) >= ColorContrast.Ratio(color, Colors.White)
            ? Color.FromArgb(235, 11, 29, 38) : Color.FromArgb(235, 239, 251, 253);
        outline = new Pen(new SolidColorBrush(stroke), 1.5) { LineJoin = PenLineJoin.Round };
        outline.Freeze();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (string.IsNullOrEmpty(Text)) return;
        var text = new FormattedText(Text, CultureInfo.CurrentUICulture, FlowDirection,
            new Typeface(metrics.FontFamily, metrics.FontStyle, metrics.FontWeight, metrics.FontStretch),
            metrics.FontSize, ink, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var glyphs = text.BuildGeometry(new Point((ActualWidth - text.Width) / 2, (ActualHeight - text.Height) / 2));
        // 数字可能横跨水面，使用细描边保持字形在球体的亮部和暗部都清楚。
        drawing.DrawGeometry(ink, outline, glyphs);
        drawing.DrawGeometry(ink, null, glyphs);
    }
}
