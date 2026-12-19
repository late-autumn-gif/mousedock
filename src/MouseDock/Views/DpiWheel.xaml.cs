using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace MouseDock.Views;

internal partial class DpiWheel : UserControl
{
    internal static readonly DependencyProperty PositionProperty = DependencyProperty.Register(
        nameof(Position), typeof(double), typeof(DpiWheel), new PropertyMetadata(0d));
    public double Position
    {
        get => (double)GetValue(PositionProperty);
        private set => SetValue(PositionProperty, value);
    }

    private readonly DispatcherTimer settle = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(320) };
    private bool syncing, dragging;
    private int delta, target;
    private double grabOffset;
    internal int PreviewIndex => target;
    internal event Action<int> PreviewChanged;

    public DpiWheel()
    {
        InitializeComponent();
        settle.Tick += (_, _) => Commit();
        PreviewMouseWheel += OnWheel;
        PreviewKeyDown += OnKey;
        Rail.PreviewMouseLeftButtonDown += StartDrag;
        Rail.PreviewMouseMove += MoveDrag;
        Rail.PreviewMouseLeftButtonUp += EndDrag;
        Rail.LostMouseCapture += (_, _) => { if (dragging) Reset(); };
        Rail.ValueChanged += (_, _) =>
        {
            if (syncing || !CanChoose) return;
            Preview(Rail.Value, dragging);
        };
        Stages.SelectionChanged += (_, _) => Reset();
        Stages.PreviewMouseLeftButtonDown += (_, e) =>
        {
            // 滚动尚未停稳时点回当前档位也应撤销预选，ListBox 对同一项不会发 SelectionChanged。
            if (e.OriginalSource is DependencyObject source &&
                ItemsControl.ContainerFromElement(Stages, source) is ListBoxItem { IsSelected: true }) Reset();
        };
        IsVisibleChanged += (_, _) => { if (!IsVisible) Reset(); };
        Unloaded += (_, _) => Reset();
    }

    private bool CanChoose => IsVisible && Stages.IsEnabled && Stages.SelectedIndex >= 0 && Stages.Items.Count > 1;
    internal void Reset()
    {
        settle.Stop();
        dragging = false;
        delta = 0;
        if (Rail.IsMouseCaptured) Rail.ReleaseMouseCapture();
        int count = Stages.Items.Count;
        target = Math.Max(0, Stages.SelectedIndex);
        syncing = true;
        Rail.Maximum = Math.Max(0, count - 1);
        Rail.Value = target;
        Rail.Visibility = count > 1 ? Visibility.Visible : Visibility.Hidden;
        Height = count switch { 0 => 0, 1 => 34, <= 3 => 90, _ => 132 };
        syncing = false;
        MoveTo(target, false);
        PreviewChanged?.Invoke(target);
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (!CanChoose) return;
        e.Handled = true;
        if (dragging) return;
        // 高精度滚轮的小增量累计到一格才预选，滚动到边界后不循环跳转。
        delta += e.Delta;
        int steps = delta / Mouse.MouseWheelDeltaForOneLine;
        delta %= Mouse.MouseWheelDeltaForOneLine;
        if (steps != 0) Preview(target - steps, false);
        else if (settle.IsEnabled) { settle.Stop(); settle.Start(); }
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (!CanChoose) return;
        if (e.Key == Key.Escape) { Reset(); e.Handled = true; return; }
        if (dragging) return;
        int? next = e.Key switch
        {
            Key.Up or Key.Left => target - 1,
            Key.Down or Key.Right => target + 1,
            Key.Home => 0,
            Key.End => Stages.Items.Count - 1,
            Key.Enter or Key.Space => target,
            _ => null
        };
        if (next == null) return;
        e.Handled = true;
        Preview(next.Value, false);
        if (e.Key is Key.Enter or Key.Space) Commit();
    }

    private double Travel => Math.Max(1, Rail.ActualHeight - 22);

    private void StartDrag(object sender, MouseButtonEventArgs e)
    {
        if (!CanChoose) return;
        if (!Rail.CaptureMouse()) { e.Handled = true; return; }
        e.Handled = true;
        Rail.Focus();
        BeginSlide(e.GetPosition(Rail).Y);
    }

    internal void BeginSlide(double y)
    {
        if (!CanChoose) return;
        double distance = y - 11 - Travel * Rail.Value / Rail.Maximum;
        grabOffset = Math.Abs(distance) <= 11 ? distance : 0;
        dragging = true;
        DragTo(y);
    }

    private void MoveDrag(object sender, MouseEventArgs e)
    {
        if (!dragging) return;
        e.Handled = true;
        DragTo(e.GetPosition(Rail).Y);
    }

    private void EndDrag(object sender, MouseButtonEventArgs e)
    {
        if (!dragging) return;
        e.Handled = true;
        FinishSlide(e.GetPosition(Rail).Y);
    }

    internal void FinishSlide(double y)
    {
        if (!dragging) return;
        DragTo(y);
        dragging = false;
        if (Rail.IsMouseCaptured) Rail.ReleaseMouseCapture();
        Commit();
    }

    internal void DragTo(double y)
    {
        if (dragging && CanChoose) Preview((y - 11 - grabOffset) / Travel * Rail.Maximum, true);
    }

    private void Preview(double value, bool continuous)
    {
        settle.Stop();
        value = Math.Clamp(value, 0, Rail.Maximum);
        target = (int)Math.Round(value, MidpointRounding.AwayFromZero);
        syncing = true;
        Rail.Value = continuous ? value : target;
        syncing = false;
        MoveTo(Rail.Value, !continuous);
        PreviewChanged?.Invoke(target);
        if (!continuous) settle.Start();
    }

    private void MoveTo(double position, bool animate)
    {
        double from = Position;
        BeginAnimation(PositionProperty, null);
        Position = position;
        if (Window.GetWindow(this) is DockWindow dock) dock.InvalidateWheelInk();
        if (animate && from != position && SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast)
            BeginAnimation(PositionProperty, new DoubleAnimation(from, position, TimeSpan.FromMilliseconds(145))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
            });
    }

    private void Commit()
    {
        settle.Stop();
        if (!CanChoose || dragging || target == Stages.SelectedIndex) { Reset(); return; }
        // 只有最终档位才进入既有的写入与回读流程。滚动过程不能改动卡片上的设备读数。
        Stages.SelectedIndex = target;
    }
}

// 在圆柱面上按角度投影，保持数字正常字形。左右弧度、字号和间距共同表现纵深。
internal sealed class DpiWheelPanel : Panel
{
    public static readonly DependencyProperty PositionProperty = DependencyProperty.Register(nameof(Position),
        typeof(double), typeof(DpiWheelPanel), new FrameworkPropertyMetadata(0d,
            FrameworkPropertyMetadataOptions.AffectsArrange | FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty InkProperty = DependencyProperty.Register(nameof(Ink),
        typeof(Brush), typeof(DpiWheelPanel), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(nameof(Accent),
        typeof(Brush), typeof(DpiWheelPanel), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));
    public double Position { get => (double)GetValue(PositionProperty); set => SetValue(PositionProperty, value); }
    public Brush Ink { get => (Brush)GetValue(InkProperty); set => SetValue(InkProperty, value); }
    public Brush Accent { get => (Brush)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }

    internal const double CenterInset = 47;
    private bool HighContrast => SystemParameters.HighContrast ||
        Window.GetWindow(this) is DockWindow { Readability.Wallpaper: true };
    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (UIElement item in InternalChildren) item.Measure(new Size(80, 28));
        return new Size(100, 0);
    }

    protected override Size ArrangeOverride(Size size)
    {
        bool clearText = HighContrast;
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            var item = (ListBoxItem)InternalChildren[i];
            double offset = i - Position;
            double angle = Math.Clamp(offset * .50, -1.48, 1.48);
            double depth = Math.Cos(angle);
            double opacity = Math.Clamp((2.65 - Math.Abs(offset)) * 1.6, 0, 1);
            item.IsHitTestVisible = opacity > .2;
            item.Opacity = opacity * (clearText ? 1 : .36 + .64 * depth * depth);
            double x = size.Width - CenterInset - (1 - depth) * 16;
            double y = size.Height / 2 + 61 * Math.Sin(angle);
            double scale = .58 + .42 * depth * depth;
            item.RenderTransformOrigin = new Point(.5, .5);
            if (item.RenderTransform is not ScaleTransform transform || transform.IsFrozen)
                item.RenderTransform = transform = new ScaleTransform();
            transform.ScaleX = transform.ScaleY = scale;
            item.Foreground = i == Math.Round(Position, MidpointRounding.AwayFromZero) ? Accent : Ink;
            item.Arrange(new Rect(Math.Round(x - 40), Math.Round(y - 14), 80, 28));
        }
        return size;
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (InternalChildren.Count < 2) return;
        var pen = new Pen(Ink, 1) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        double middle = ActualHeight / 2;
        int origin = (int)(Position * 4);
        for (int i = origin - 10; i <= origin + 10; i++)
        {
            double a = (i - Position * 4) * .125;
            if (Math.Abs(a) > 1.18) continue;
            double y = middle + Math.Sin(a) * 61;
            double x = 3 + 15 * (1 - Math.Cos(a));
            dc.PushOpacity((i % 4 == 0 ? .55 : .23) * Math.Cos(a));
            dc.DrawLine(pen, new Point(x, y), new Point(x + (i % 4 == 0 ? 7 : 3), y));
            dc.Pop();
        }
        dc.DrawRoundedRectangle(Accent, null, new Rect(2, middle - 1, 10, 2), 1, 1);
    }
}
