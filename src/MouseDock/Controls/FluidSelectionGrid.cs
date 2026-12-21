using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using MouseDock.Services;

namespace MouseDock.Controls;

internal sealed class FluidSelectionGrid : UniformGrid
{
    private static readonly DependencyProperty HighlightProperty = DependencyProperty.Register(
        "Highlight", typeof(Rect), typeof(FluidSelectionGrid),
        new FrameworkPropertyMetadata(Rect.Empty, FrameworkPropertyMetadataOptions.AffectsRender,
            (owner, _) => ((FluidSelectionGrid)owner).NotifyThumbPosition()));

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(FluidSelectionGrid),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TileBrushProperty = DependencyProperty.Register(
        nameof(TileBrush), typeof(Brush), typeof(FluidSelectionGrid),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush TileBrush { get => (Brush)GetValue(TileBrushProperty); set => SetValue(TileBrushProperty, value); }
    public double SixColumnThreshold { get; set; }
    public double FiveColumnThreshold { get; set; }

    private static readonly DependencyProperty GlassAccentProperty = DependencyProperty.Register(
        "GlassAccent", typeof(Color), typeof(FluidSelectionGrid),
        new FrameworkPropertyMetadata(Colors.Transparent, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty GlassGlyphProgressProperty = DependencyProperty.Register(
        "GlassGlyphProgress", typeof(double), typeof(FluidSelectionGrid),
        new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty GlassThemeTintProperty = DependencyProperty.Register(
        nameof(GlassThemeTint), typeof(SolidColorBrush), typeof(FluidSelectionGrid),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public SolidColorBrush GlassThemeTint
    {
        get => (SolidColorBrush)GetValue(GlassThemeTintProperty);
        set => SetValue(GlassThemeTintProperty, value);
    }

    public bool GlassHighlight { get; set; }
    public bool DragThumb { get; set; }
    public bool DragFromTrack { get; set; }
    public bool ClickSelectedStop { get; set; }

    private Point? dragStart;
    private Rect dragOrigin;
    private Rect draggedThumb = Rect.Empty;
    private bool dragMoved;
    private ButtonBase pressedStop;
    internal Rect DisplayedThumb => dragMoved ? draggedThumb : (Rect)GetValue(HighlightProperty);
    internal event Action ThumbPositionChanged;

    internal double ThumbStop
    {
        get
        {
            var thumb = DisplayedThumb;
            if (thumb.IsEmpty || ActualWidth <= 0) return double.NaN;
            return Math.Clamp((thumb.X + thumb.Width / 2) / (ActualWidth / Columns) - .5, 0, Columns - 1);
        }
    }

    private void NotifyThumbPosition() => ThumbPositionChanged?.Invoke();

    private RadioButton glassChoice;
    private RadioButton previousGlassChoice;

    private FrameworkElement selection;
    internal FrameworkElement SelectedStop => selection;
    private Rect destination = Rect.Empty;

    public FluidSelectionGrid()
    {
        AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler((_, e) =>
        {
            if (e.Source is ToggleButton button && Children.Contains(button)) Select(button);
        }));
        AddHandler(Selector.SelectedEvent, new RoutedEventHandler((_, e) =>
        {
            if (e.Source is ListBoxItem item && Children.Contains(item)) Select(item);
        }));
    }

    internal void Select(FrameworkElement element)
    {
        selection = element;
        if (element == null)
        {
            destination = Rect.Empty;
            BeginAnimation(HighlightProperty, null);
            SetValue(HighlightProperty, Rect.Empty);
            return;
        }
        UpdateHighlight();
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        if (!BeginThumbDrag(e.GetPosition(this))) return;
        if (CaptureMouse())
        {
            // 鼠标拖动期间让轨道接收 Esc，避免焦点轮廓留在原档位。
            Focus();
            e.Handled = true;
        }
        else CancelThumbDrag();
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        if (dragStart == null || !IsMouseCaptured) return;
        MoveThumbDrag(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonUp(e);
        if (dragStart == null || !IsMouseCaptured) return;
        EndThumbDrag(e.GetPosition(this));
        if (IsMouseCaptured) ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (!IsMouseCaptured) CancelThumbDrag();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (dragStart == null || e.Key != Key.Escape) return;
        CancelThumbDrag();
        if (IsMouseCaptured) ReleaseMouseCapture();
        e.Handled = true;
    }

    private bool BeginThumbDrag(Point pointer)
    {
        if (!DragThumb || !IsEnabled) return false;
        var visibleThumb = (Rect)GetValue(HighlightProperty);
        bool hitsThumb = selection is ButtonBase && visibleThumb.Contains(pointer);
        if (!hitsThumb && !DragFromTrack) return false;

        // 系统当前的输入和输出未能配对时也允许从按下的档位开始拖动。
        var stop = DragFromTrack ? StopAt(pointer) : null;
        if (!hitsThumb)
        {
            if (stop == null) return false;
            visibleThumb = StopBounds(stop);
            visibleThumb.Inflate(-1, -1);
        }
        pressedStop = stop;
        dragStart = pointer;
        dragOrigin = visibleThumb;
        draggedThumb = visibleThumb;
        dragMoved = false;
        return true;
    }

    private void MoveThumbDrag(Point pointer)
    {
        if (dragStart is not Point start) return;
        double dx = pointer.X - start.X;
        if (!dragMoved && Math.Abs(dx) < SystemParameters.MinimumHorizontalDragDistance) return;
        dragMoved = true;
        draggedThumb = dragOrigin;
        draggedThumb.X = Math.Clamp(dragOrigin.X + dx, 1, Math.Max(1, ActualWidth - dragOrigin.Width - 1));
        InvalidateVisual();
        NotifyThumbPosition();
    }

    private void EndThumbDrag(Point pointer)
    {
        MoveThumbDrag(pointer);
        var position = draggedThumb;
        bool moved = dragMoved;
        var clicked = pressedStop;
        CancelThumbDrag(notify: false);
        if (!moved)
        {
            if (clicked != null && (ClickSelectedStop || !ReferenceEquals(clicked, selection)) && ReferenceEquals(clicked, StopAt(pointer)))
                clicked.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, clicked));
            return;
        }
        var center = new Point(position.X + position.Width / 2, position.Y + position.Height / 2);
        var closest = Children.OfType<ButtonBase>().Where(button => button.IsEnabled && button.IsVisible)
            .MinBy(button => Math.Abs(button.TranslatePoint(new Point(button.ActualWidth / 2, 0), this).X - center.X));
        if (closest == null || ReferenceEquals(closest, selection))
        {
            if (selection is RadioButton) UpdateHighlight(position);
            else NotifyThumbPosition();
            return;
        }

        if (closest is RadioButton radio)
        {
            // 从松手位置继续完成剩余短距离的吸附。
            BeginAnimation(HighlightProperty, null);
            SetValue(HighlightProperty, position);
            radio.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
        }
        else
        {
            // 普通按钮由点击处理程序更新选中位置。
            closest.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, closest));
        }
    }

    private ButtonBase StopAt(Point pointer) => Children.OfType<ButtonBase>()
        .FirstOrDefault(button => button.IsEnabled && button.IsVisible && StopBounds(button).Contains(pointer));

    private Rect StopBounds(FrameworkElement item) => new(item.TranslatePoint(new Point(), this), item.RenderSize);

    private void CancelThumbDrag(bool notify = true)
    {
        if (dragStart == null) return;
        dragStart = null;
        draggedThumb = Rect.Empty;
        dragMoved = false;
        pressedStop = null;
        InvalidateVisual();
        if (notify) NotifyThumbPosition();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (SixColumnThreshold > 0)
            SetCurrentValue(ColumnsProperty, availableSize.Width >= SixColumnThreshold ? 6 : 3);
        else if (FiveColumnThreshold > 0)
            SetCurrentValue(ColumnsProperty, availableSize.Width >= FiveColumnThreshold ? 5 : 2);
        return base.MeasureOverride(availableSize);
    }

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        var size = base.ArrangeOverride(arrangeSize);
        if (selection == null || !Children.Contains(selection))
            selection = Children.OfType<FrameworkElement>().FirstOrDefault(child =>
                child is ToggleButton { IsChecked: true } or ListBoxItem { IsSelected: true });
        UpdateHighlight();
        return size;
    }

    private void UpdateHighlight(Rect? start = null)
    {
        if (selection == null || !Children.Contains(selection) || selection.RenderSize.Width <= 2 || selection.RenderSize.Height <= 2) return;
        var target = StopBounds(selection);
        target.Inflate(-1, -1);
        if (destination == target && start == null) return;

        var current = start ?? (Rect)GetValue(HighlightProperty);
        bool animate = !current.IsEmpty && IsVisible && SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast &&
            Math.Abs(destination.Width - target.Width) < 1.5 && Math.Abs(destination.Height - target.Height) < 1.5;
        destination = target;
        BeginAnimation(HighlightProperty, null);
        SetValue(HighlightProperty, target);
        if (GlassHighlight)
        {
            if (glassChoice != selection && selection is RadioButton choice)
            {
                previousGlassChoice = glassChoice;
                glassChoice = choice;
                BeginAnimation(GlassGlyphProgressProperty, null);
                if (animate && previousGlassChoice != null)
                    BeginAnimation(GlassGlyphProgressProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(245))
                    {
                        FillBehavior = FillBehavior.Stop
                    });
            }
            Color from = (Color)GetValue(GlassAccentProperty);
            Color to = selection.Tag switch
            {
                "light" => Color.FromRgb(255, 174, 54),
                "dark" => Color.FromRgb(131, 149, 255),
                "mixed" => Color.FromRgb(111, 208, 194),
                "theme" or "single" when GlassThemeTint != null => GlassThemeTint.Color,
                _ => Color.FromRgb(172, 187, 199)
            };
            BeginAnimation(GlassAccentProperty, null);
            SetValue(GlassAccentProperty, to);
            if (animate)
                BeginAnimation(GlassAccentProperty, new ColorAnimation(from, to, TimeSpan.FromMilliseconds(245))
                {
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
                    FillBehavior = FillBehavior.Stop
                });
        }
        if (!animate) return;
        var pull = current;
        pull.Union(target);
        // 选中底片先朝目标拉伸，再收回到新位置。快速切换时从当前画面继续。
        double dx = target.X - current.X, dy = target.Y - current.Y;
        pull = new Rect(current.X + Math.Min(0, dx) * .34, current.Y + Math.Min(0, dy) * .34,
            Math.Min(pull.Width, current.Width + 19), Math.Min(pull.Height, current.Height + 15));
        if (GlassHighlight)
            pull.X = current.X + current.Width / 2 + dx * .4 - pull.Width / 2;
        var animation = new RectAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(245), FillBehavior = FillBehavior.Stop };
        animation.KeyFrames.Add(new DiscreteRectKeyFrame(current, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        animation.KeyFrames.Add(new EasingRectKeyFrame(pull, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(65)),
            new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        animation.KeyFrames.Add(new EasingRectKeyFrame(target, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(245)),
            GlassHighlight ? new CubicEase { EasingMode = EasingMode.EaseOut }
                : new BackEase { Amplitude = .24, EasingMode = EasingMode.EaseOut }));
        BeginAnimation(HighlightProperty, animation);
    }

    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        if (TileBrush != null)
        {
            foreach (var child in Children.OfType<FrameworkElement>())
            {
                if (child.RenderSize.Width <= 2 || child.RenderSize.Height <= 2) continue;
                var tile = new Rect(child.TranslatePoint(new Point(), this), child.RenderSize);
                tile.Inflate(-1, -1);
                drawing.DrawRoundedRectangle(TileBrush, null, tile, 10, 10);
            }
        }
        var selectionBounds = DisplayedThumb;
        if (selectionBounds.IsEmpty) return;
        if (GlassHighlight && !SystemParameters.HighContrast && Fill is SolidColorBrush fill)
        {
            double progress = (double)GetValue(GlassGlyphProgressProperty);
            var accent = (Color)GetValue(GlassAccentProperty);
            if (glassChoice?.Tag is "theme" or "single" && GlassThemeTint != null)
                accent = Palette.Mix(accent, GlassThemeTint.Color, progress);
            var rim = RimOrigin(glassChoice);
            if (progress < 1 && previousGlassChoice != null)
            {
                var last = RimOrigin(previousGlassChoice);
                rim = last + (rim - last) * progress;
            }
            DrawGlassHighlight(drawing, selectionBounds, fill.Color, accent, rim,
                ModeWeight("light", glassChoice, previousGlassChoice, progress),
                ModeWeight("dark", glassChoice, previousGlassChoice, progress),
                ModeWeight("single", glassChoice, previousGlassChoice, progress),
                ModeWeight("mixed", glassChoice, previousGlassChoice, progress));
            var center = new Point(selectionBounds.X + selectionBounds.Width / 2, selectionBounds.Y + selectionBounds.Height / 2);
            if (progress < 1) DrawGlassGlyph(drawing, previousGlassChoice, center, fill.Color, 1 - progress);
            DrawGlassGlyph(drawing, glassChoice, center, fill.Color, progress);
        }
        else if (DragFromTrack && Window.GetWindow(this) is MouseDock.Views.DockWindow { Readability.Wallpaper: true })
        {
            double width = Math.Min(30, selectionBounds.Width * .55);
            drawing.DrawRoundedRectangle(Children.OfType<Button>().FirstOrDefault()?.Foreground ?? Fill, null,
                new Rect(selectionBounds.X + (selectionBounds.Width - width) / 2, selectionBounds.Bottom - 2, width, 2), 1, 1);
        }
        else
            drawing.DrawRoundedRectangle(Fill, null, selectionBounds, 10, 10);
    }

    private static void DrawGlassGlyph(DrawingContext drawing, RadioButton choice, Point center, Color surface, double opacity)
    {
        if (choice == null || opacity <= 0) return;
        drawing.PushOpacity(opacity);
        Brush ink = choice.Foreground;
        if (ink is SolidColorBrush solid)
            ink = new SolidColorBrush(ColorContrast.Legible(solid.Color, [surface], 3));
        if (choice.TryFindResource("AppearanceGlyph") is Geometry glyph && !glyph.Bounds.IsEmpty)
        {
            bool pixelGlyph = choice.Tag is "dark" or "light";
            double scale = (pixelGlyph ? 15 : 12) / Math.Max(glyph.Bounds.Width, glyph.Bounds.Height);
            double x = center.X - (glyph.Bounds.X + glyph.Bounds.Width / 2) * scale;
            double y = center.Y - (glyph.Bounds.Y + glyph.Bounds.Height / 2) * scale;
            drawing.PushTransform(new MatrixTransform(scale, 0, 0, scale, x, y));
            var pen = pixelGlyph ? null : new Pen(ink, 1.55 / scale)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            drawing.DrawGeometry(pixelGlyph ? ink : null, pen, glyph);
            drawing.Pop();
        }
        drawing.Pop();
    }

    private static Point RimOrigin(RadioButton choice) => choice?.Tag switch
    {
        "light" => new Point(.08, .12),
        "dark" => new Point(.50, .99),
        _ => new Point(.72, .74)
    };

    private static double ModeWeight(string mode, RadioButton current, RadioButton previous, double progress) =>
        (Equals(current?.Tag, mode) ? progress : 0) + (Equals(previous?.Tag, mode) ? 1 - progress : 0);

    private static void DrawGlassHighlight(DrawingContext drawing, Rect bounds, Color surface, Color accent, Point rim,
        double daylight, double night, double single, double mixed)
    {
        bool light = ColorContrast.Ratio(Colors.Black, surface) >= ColorContrast.Ratio(Colors.White, surface);
        double corner = Math.Min(13, bounds.Height / 3);
        if (!light)
        {
            // 深色轨道保留滑动和图标过渡，去掉越过控件边界的光晕。
            var tint = Palette.Mix(surface, accent, .12 + mixed * .12);
            drawing.DrawRoundedRectangle(new SolidColorBrush(tint),
                new Pen(new SolidColorBrush(Palette.WithAlpha(accent, 90)), 1), bounds, corner, corner);
            return;
        }
        var baseTint = Palette.Mix(surface, accent, .10 + single * .45);
        var face = new LinearGradientBrush(Palette.Mix(baseTint, Colors.White, .46),
            Palette.Mix(baseTint, Colors.Black, .025), new Point(.22, 0), new Point(.76, 1));

        // 暗边略向下偏移，色晕从细线附近散入轨道。
        var shadow = bounds;
        shadow.Offset(0, 2.5);
        drawing.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb((byte)40, 0, 0, 0)),
            null, shadow, corner + 1, corner + 1);
        var spill = bounds;
        spill.Inflate(17, 16);
        var bloomCenter = new Point((bounds.X + bounds.Width * rim.X - spill.X) / spill.Width,
            (bounds.Y + bounds.Height * rim.Y - spill.Y) / spill.Height);
        drawing.DrawRectangle(Glow(accent, (byte)138, bloomCenter, .26, .26), null, spill);
        drawing.DrawRoundedRectangle(face, null, bounds, corner, corner);
        if (mixed > 0)
        {
            double tint = .50;
            var colors = new LinearGradientBrush
            {
                StartPoint = new Point(0, .08),
                EndPoint = new Point(1, .92),
                GradientStops =
                [
                    new GradientStop(Palette.Mix(surface, Color.FromRgb(255, 184, 135), tint), 0),
                    new GradientStop(Palette.Mix(surface, Color.FromRgb(110, 227, 197), tint), .48),
                    new GradientStop(Palette.Mix(surface, Color.FromRgb(164, 149, 253), tint), 1)
                ]
            };
            drawing.PushOpacity(mixed);
            drawing.DrawRoundedRectangle(colors, null, bounds, corner, corner);
            drawing.DrawRoundedRectangle(new LinearGradientBrush(Palette.WithAlpha(Colors.White, (byte)65),
                Palette.WithAlpha(Colors.White, 0), 90), null, bounds, corner, corner);
            drawing.Pop();
        }
        drawing.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Palette.WithAlpha(Colors.White, light ? (byte)110 : (byte)45)), .85),
            bounds, corner, corner);
        drawing.DrawRoundedRectangle(Glow(accent, (byte)102, rim, .65, .65),
            null, bounds, corner, corner);

        if (daylight + night < 1)
        {
            var edge = new LinearGradientBrush(Palette.WithAlpha(accent, 0), Palette.WithAlpha(accent, 170), 45);
            drawing.PushOpacity(1 - daylight - night);
            drawing.DrawRoundedRectangle(null, new Pen(edge, .9), bounds, corner, corner);
            drawing.Pop();
        }

        if (daylight > 0) DrawLightLine(drawing, bounds, corner, accent, daylight, night: false);
        if (night > 0) DrawLightLine(drawing, bounds, corner, accent, night, night: true);
    }

    private static void DrawLightLine(DrawingContext drawing, Rect bounds, double corner, Color accent, double opacity, bool night)
    {
        bounds.Inflate(1.5, 1.5);
        corner += 1.5;
        var radius = new Size(corner, corner);
        var line = new StreamGeometry();
        using (var path = line.Open())
        {
            if (night)
            {
                path.BeginFigure(new Point(bounds.Left, bounds.Top + bounds.Height * .48), false, false);
                path.LineTo(new Point(bounds.Left, bounds.Bottom - corner), true, false);
                path.ArcTo(new Point(bounds.Left + corner, bounds.Bottom), radius, 0, false, SweepDirection.Counterclockwise, true, true);
                path.LineTo(new Point(bounds.Right - corner, bounds.Bottom), true, true);
                path.ArcTo(new Point(bounds.Right, bounds.Bottom - corner), radius, 0, false, SweepDirection.Counterclockwise, true, true);
                path.LineTo(new Point(bounds.Right, bounds.Top + bounds.Height * .48), true, false);
            }
            else
            {
                path.BeginFigure(new Point(bounds.X + bounds.Width * .52, bounds.Top), false, false);
                path.LineTo(new Point(bounds.Left + corner, bounds.Top), true, false);
                path.ArcTo(new Point(bounds.Left, bounds.Top + corner), radius, 0, false, SweepDirection.Counterclockwise, true, true);
                path.LineTo(new Point(bounds.Left, bounds.Top + bounds.Height * .68), true, false);
            }
        }

        // 光芯和光晕分开画。月夜亮度从底边中心沿两侧对称衰减。
        var core = Palette.Mix(accent, Colors.White, night ? .94 : .72);
        Brush ink = night
            ? new RadialGradientBrush
            {
                MappingMode = BrushMappingMode.Absolute,
                Center = new Point(bounds.X + bounds.Width / 2, bounds.Bottom),
                GradientOrigin = new Point(bounds.X + bounds.Width / 2, bounds.Bottom),
                RadiusX = bounds.Width * .64,
                RadiusY = bounds.Height * .74,
                GradientStops =
                [
                    new GradientStop(core, 0),
                    new GradientStop(Palette.Mix(accent, Colors.White, .67), .42),
                    new GradientStop(Palette.WithAlpha(accent, 112), .83),
                    new GradientStop(Palette.WithAlpha(accent, 0), 1)
                ]
            }
            : new SolidColorBrush(core);
        var glow = new Pen(new SolidColorBrush(Palette.WithAlpha(accent, night ? (byte)44 : (byte)66)), 3.6)
            { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        var filament = new Pen(ink, 1.05) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        drawing.PushOpacity(opacity);
        drawing.DrawGeometry(null, glow, line);
        drawing.DrawGeometry(null, filament, line);
        drawing.Pop();
    }

    private static RadialGradientBrush Glow(Color accent, byte opacity, Point center, double radiusX, double radiusY) => new()
    {
        Center = center,
        GradientOrigin = center,
        RadiusX = radiusX,
        RadiusY = radiusY,
        GradientStops =
        [
            new GradientStop(Palette.WithAlpha(accent, opacity), 0),
            new GradientStop(Palette.WithAlpha(accent, (byte)(opacity * .38)), .46),
            new GradientStop(Palette.WithAlpha(accent, 0), 1)
        ]
    };
}
