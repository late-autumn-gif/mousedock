using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace MouseDock.Controls;

internal sealed class FluidSelectionGrid : UniformGrid
{
    private static readonly DependencyProperty HighlightProperty = DependencyProperty.Register(
        "Highlight", typeof(Rect), typeof(FluidSelectionGrid),
        new FrameworkPropertyMetadata(Rect.Empty, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(FluidSelectionGrid),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TileBrushProperty = DependencyProperty.Register(
        nameof(TileBrush), typeof(Brush), typeof(FluidSelectionGrid),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush TileBrush { get => (Brush)GetValue(TileBrushProperty); set => SetValue(TileBrushProperty, value); }
    public double SixColumnThreshold { get; set; }

    private FrameworkElement selection;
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
        UpdateHighlight();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (SixColumnThreshold > 0)
            SetCurrentValue(ColumnsProperty, availableSize.Width >= SixColumnThreshold ? 6 : 3);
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

    private void UpdateHighlight()
    {
        if (selection == null || !Children.Contains(selection) || selection.RenderSize.Width <= 2 || selection.RenderSize.Height <= 2) return;
        var target = new Rect(selection.TranslatePoint(new Point(), this), selection.RenderSize);
        target.Inflate(-1, -1);
        if (destination == target) return;

        var current = (Rect)GetValue(HighlightProperty);
        bool animate = !current.IsEmpty && IsVisible && SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast &&
            Math.Abs(destination.Width - target.Width) < 1.5 && Math.Abs(destination.Height - target.Height) < 1.5;
        destination = target;
        BeginAnimation(HighlightProperty, null);
        SetValue(HighlightProperty, target);
        if (!animate) return;
        var pull = current;
        pull.Union(target);
        // 选中底片先朝目标拉伸，再收回到新位置。快速切换时从当前画面继续。
        double dx = target.X - current.X, dy = target.Y - current.Y;
        pull = new Rect(current.X + Math.Min(0, dx) * .34, current.Y + Math.Min(0, dy) * .34,
            Math.Min(pull.Width, current.Width + 19), Math.Min(pull.Height, current.Height + 15));
        var animation = new RectAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(245), FillBehavior = FillBehavior.Stop };
        animation.KeyFrames.Add(new DiscreteRectKeyFrame(current, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        animation.KeyFrames.Add(new EasingRectKeyFrame(pull, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(65)),
            new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        animation.KeyFrames.Add(new EasingRectKeyFrame(target, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(245)),
            new BackEase { Amplitude = .24, EasingMode = EasingMode.EaseOut }));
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
        var selectionBounds = (Rect)GetValue(HighlightProperty);
        if (!selectionBounds.IsEmpty) drawing.DrawRoundedRectangle(Fill, null, selectionBounds, 10, 10);
    }
}
