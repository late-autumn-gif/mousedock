using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace MouseDock.Controls;

internal sealed class HoverCard : Border
{
    public static readonly DependencyProperty GlowBrushProperty = DependencyProperty.Register(
        nameof(GlowBrush), typeof(SolidColorBrush), typeof(HoverCard), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public SolidColorBrush GlowBrush
    {
        get => (SolidColorBrush)GetValue(GlowBrushProperty);
        set => SetValue(GlowBrushProperty, value);
    }

    private readonly HoverCardMotion motion = new();
    private readonly DispatcherTimer resetTimer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };

    public HoverCard()
    {
        resetTimer.Tick += (_, _) =>
        {
            if (motion.Strength == 0) Reset();
            else InvalidateVisual();
        };
        IsVisibleChanged += (_, _) => { if (!IsVisible) Reset(); };
        Unloaded += (_, _) => Reset();
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        if (!IsMouseOver || SystemParameters.HighContrast || !motion.Follow(e.GetPosition(this))) return;
        resetTimer.Stop();
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (!motion.Leave()) return;
        if (SystemParameters.ClientAreaAnimation) resetTimer.Start();
        else Reset();
    }

    private void Reset()
    {
        resetTimer.Stop();
        motion.Reset();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        double strength = SystemParameters.HighContrast ? 0 : motion.Strength;
        if (strength == 0 || ActualWidth <= 4 || ActualHeight <= 4)
        {
            base.OnRender(drawing);
            return;
        }

        var bounds = new Rect(RenderSize);
        double radius = CornerRadius.TopLeft;
        // 保留原卡片范围供输入命中，动效只绘制在控件内容后方。
        drawing.DrawRoundedRectangle(Brushes.Transparent, null, bounds, radius, radius);
        var outline = new StreamGeometry();
        var points = motion.Outline(bounds, radius, strength);
        using (var context = outline.Open())
        {
            context.BeginFigure(points[0], true, true);
            for (int i = 1; i < points.Length; i++) context.LineTo(points[i], true, false);
        }
        outline.Freeze();

        Color color = GlowBrush?.Color ?? Colors.White;
        drawing.DrawGeometry(Background, null, outline);
        drawing.DrawGeometry(RadialGlow(color, 34, 128, strength), null, outline);
        drawing.DrawGeometry(null, new Pen(RadialGlow(color, 115, 88, strength), 1.35), outline);
    }

    private RadialGradientBrush RadialGlow(Color color, byte alpha, double radius, double strength)
    {
        var brush = new RadialGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            Center = motion.Pointer,
            GradientOrigin = motion.Pointer,
            RadiusX = radius,
            RadiusY = radius,
            GradientStops =
            [
                new(Color.FromArgb((byte)(alpha * strength), color.R, color.G, color.B), 0),
                new(Color.FromArgb((byte)(alpha * strength * .4), color.R, color.G, color.B), .5),
                new(Color.FromArgb(0, color.R, color.G, color.B), 1)
            ]
        };
        brush.Freeze();
        return brush;
    }
}
