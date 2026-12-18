using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MouseDock.Models;

namespace MouseDock.Views;

public partial class LayoutEditor
{
    private Button pressed;
    private Point origin, pointer, grab;
    private TranslateTransform offset;
    private readonly List<(Button Card, Rect Bounds)> slots = [];
    private int from, to;
    private DispatcherTimer edgeScroll;

    internal void BeginDrag(Button card, Point point)
    {
        selected = (HomeTile)card.Tag;
        card.Focus();
        UpdateSelection();
        Scroll.UpdateLayout();
        pressed = card;
        ToolTipService.SetIsEnabled(card, false);
        origin = pointer = point;
        grab = point - (Vector)card.TranslatePoint(new Point(), Scroll);
    }

    // 以按下时的格子为命中基准，避免相邻卡片让位后反复交换。抓取点始终跟随鼠标。
    internal void DragTo(Point point)
    {
        if (pressed == null) return;
        pointer = point;
        if (offset == null)
        {
            if (!DockWindow.CardDragMoved(point - origin)) return;
            foreach (Button card in Board.Children)
            {
                if (card == pressed) from = to = slots.Count;
                slots.Add((card, new Rect(card.TranslatePoint(new Point(), Board), card.RenderSize)));
            }
            pressed.RenderTransform = offset = new TranslateTransform();
            pressed.Background = BrushFor("Raised");
            pressed.Cursor = Cursors.SizeAll;
            Panel.SetZIndex(pressed, 2);
            Board.UpdateLayout();
            Scroll.ScrollChanged += Scrolled;
        }
        Track();
        if (EdgeStep() == 0) edgeScroll?.Stop();
        else
        {
            if (edgeScroll == null)
            {
                edgeScroll = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(30) };
                edgeScroll.Tick += ScrollEdge;
            }
            edgeScroll.Start();
        }
    }

    private int EdgeStep() => pointer.Y < 24 && Scroll.VerticalOffset > 0 ? -10 :
        pointer.Y > Scroll.ActualHeight - 24 && Scroll.VerticalOffset < Scroll.ScrollableHeight ? 10 : 0;

    private void ScrollEdge(object sender, EventArgs e)
    {
        int step = EdgeStep();
        if (pressed == null || step == 0) edgeScroll.Stop();
        else Scroll.ScrollToVerticalOffset(Scroll.VerticalOffset + step);
    }

    private void Scrolled(object sender, ScrollChangedEventArgs e)
    {
        if (offset != null && e.VerticalChange != 0) Track();
    }

    private void Track()
    {
        Point hit = Scroll.TranslatePoint(pointer, Board);
        int next = to;
        for (int i = 0; i < slots.Count; i++)
            if (slots[i].Bounds.Contains(hit)) { next = i; break; }
        if (next != to)
        {
            to = next;
            // 只重排现有控件，不移除正在捕获鼠标的按钮，也不逐帧重建预览。
            int row = -1;
            bool right = false;
            for (int i = 0; i < slots.Count; i++)
            {
                int index = i == to ? from : i >= from && i < to ? i + 1 : i > to && i <= from ? i - 1 : i;
                var card = slots[index].Card;
                bool wide = ((HomeTile)card.Tag).Large;
                if (wide) right = false;
                if (!right && ++row >= Board.RowDefinitions.Count)
                    Board.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetRow(card, row);
                Grid.SetColumn(card, right ? 2 : 0);
                right = !wide && !right;
            }
            Board.UpdateLayout();
        }
        // TranslatePoint 包含旧偏移。仅设置差量，滚动、跨列和不同高度的行均不会使抓取点跳动。
        var delta = pointer - pressed.TranslatePoint(grab, Scroll);
        offset.X += delta.X;
        offset.Y += delta.Y;
    }

    internal void CancelDrag() => FinishDrag(false);

    internal void FinishDrag(bool accept)
    {
        if (pressed == null) return;
        var card = pressed;
        pressed = null;
        card.ClearValue(ToolTipService.IsEnabledProperty);
        if (edgeScroll != null)
        {
            edgeScroll.Stop();
            edgeScroll.Tick -= ScrollEdge;
            edgeScroll = null;
        }
        Scroll.ScrollChanged -= Scrolled;
        if (card.IsMouseCaptured) card.ReleaseMouseCapture();
        if (offset == null)
        {
            RefreshReadings();
            return;
        }
        var destination = (HomeTile)slots[to].Card.Tag;
        slots.Clear();
        offset = null;
        card.ClearValue(RenderTransformProperty);
        card.ClearValue(CursorProperty);
        card.ClearValue(Panel.ZIndexProperty);
        card.Background = BrushFor("Card");
        if (to != from)
        {
            if (accept) MoveTo(destination);
            else Draw();
        }
        RefreshReadings();
    }
}
