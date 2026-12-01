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

    public static readonly DependencyProperty HoverBackgroundProperty = DependencyProperty.Register(
        nameof(HoverBackground), typeof(Brush), typeof(HoverCard),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush HoverBackground
    {
        get => (Brush)GetValue(HoverBackgroundProperty);
        set => SetValue(HoverBackgroundProperty, value);
    }

    public double GlowRadius { get; set; } = 28;

    private double Lift(double strength) => SystemParameters.ClientAreaAnimation ? 2 * strength : 0;

    private readonly HoverCardMotion motion = new();
    private readonly MatrixTransform contentTilt = new();
    private readonly DispatcherTimer resetTimer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };

    public HoverCard()
    {
        resetTimer.Tick += (_, _) =>
        {
            if (motion.Strength == 0) Reset();
            else UpdateProjection();
        };
        IsVisibleChanged += (_, _) => { if (!IsVisible) Reset(); };
        Unloaded += (_, _) => Reset();
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        if (!IsEnabled || !IsMouseOver || SystemParameters.HighContrast || !motion.Follow(e.GetPosition(this))) return;
        resetTimer.Stop();
        UpdateProjection();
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
        UpdateProjection();
    }

    private void UpdateProjection()
    {
        if (Child != null && ActualWidth > 4 && ActualHeight > 4)
        {
            if (!ReferenceEquals(Child.RenderTransform, contentTilt)) Child.RenderTransform = contentTilt;
            var content = new Rect((Point)VisualTreeHelper.GetOffset(Child), Child.RenderSize);
            double strength = motion.Strength;
            var transform = motion.ContentTransform(new Rect(RenderSize), content, strength);
            transform.OffsetY -= Lift(strength);
            contentTilt.Matrix = transform;
        }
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
        // 保留原卡片范围，让指针停在边缘时也能稳定命中。
        drawing.DrawRectangle(Brushes.Transparent, null, bounds);
        var outline = new StreamGeometry();
        // Leave room for the projected corners within the fixed hit area.
        bounds.Inflate(-Math.Min(6, bounds.Width * .025) * strength, -Math.Min(3, bounds.Height * .12) * strength);
        var points = motion.Outline(bounds, radius, strength);
        var lift = new Vector(0, Lift(strength));
        using (var context = outline.Open())
        {
            context.BeginFigure(points[0] - lift, true, true);
            for (int i = 1; i < points.Length; i++) context.LineTo(points[i] - lift, true, false);
        }
        outline.Freeze();

        Color color = GlowBrush?.Color ?? Colors.White;
        drawing.DrawGeometry(Background, null, outline);
        if (HoverBackground != null)
        {
            drawing.PushOpacity(strength);
            drawing.DrawGeometry(HoverBackground, null, outline);
            drawing.Pop();
        }
        if (BorderBrush != null && BorderThickness.Left > 0)
            drawing.DrawGeometry(null, new Pen(BorderBrush, BorderThickness.Left), outline);
        drawing.DrawGeometry(RadialGlow(color, 23, GlowRadius, strength), null, outline);
        drawing.DrawGeometry(null, new Pen(RadialGlow(color, 85, GlowRadius * .69, strength), 1), outline);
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
