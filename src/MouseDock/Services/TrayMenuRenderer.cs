using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

using MouseDock.Controls;
using MouseDock.Models;
using Forms = System.Windows.Forms;
using Wpf = System.Windows;

namespace MouseDock.Services;

internal sealed class TrayMenuRenderer : Forms.ToolStripProfessionalRenderer
{
    private sealed class ThemeTable(ThemePreset theme) : Forms.ProfessionalColorTable
    {
        internal static Color C(System.Windows.Media.Color color) => Color.FromArgb(255, color.R, color.G, color.B);
        public override Color ToolStripDropDownBackground => C(theme.Surface);
        public override Color ImageMarginGradientBegin => C(theme.Surface);
        public override Color ImageMarginGradientMiddle => C(theme.Surface);
        public override Color ImageMarginGradientEnd => C(theme.Surface);
        public override Color MenuItemSelected => C(theme.Hover.A == 0 ? Palette.Mix(theme.Surface, theme.Text, 0.07) : theme.Hover);
        public override Color MenuItemBorder => MenuItemSelected;
        public override Color MenuBorder => C(theme.Border.A == 0 ? Palette.Mix(theme.Surface, theme.Text, 0.25) : theme.Border);
        public override Color SeparatorDark => MenuBorder;
        public override Color SeparatorLight => C(theme.Surface);
        public override Color CheckBackground => MenuItemSelected;
        public override Color CheckSelectedBackground => MenuItemSelected;
    }
    private readonly ThemePreset theme;
    private readonly Color checkColor;
    private readonly Forms.ToolStripDropDown menu;
    private readonly HoverCardMotion motion = new();
    private readonly Forms.Timer pointerTimer = new() { Interval = 16 };
    private Point lastPointer;
    private bool returning;
    private RectangleF highlightFrom, highlightTo;
    private long highlightStarted;
    private Forms.ToolStripLabel header;
    private Font headerFont;

    private TrayMenuRenderer(Forms.ToolStripDropDown menu, ThemePreset theme) : base(new ThemeTable(theme))
    {
        this.menu = menu;
        this.theme = theme;
        checkColor = ThemeTable.C(ColorContrast.Legible(theme.Accent, new[] { theme.Surface }, 3));
        RoundedEdges = false;
        menu.VisibleChanged += ResetWhenHidden;
        menu.Disposed += Detach;
        pointerTimer.Tick += TrackPointer;
    }

    internal static void Apply(Forms.ContextMenuStrip menu, ThemePreset theme)
    {
        SetRenderer(menu, theme);
        menu.BackColor = ThemeTable.C(theme.Surface);
        menu.ForeColor = ThemeTable.C(theme.Text);
        menu.ShowImageMargin = false;
        menu.ShowCheckMargin = true;
        menu.Padding = new Forms.Padding(10, 6, 10, 7);
        foreach (Forms.ToolStripItem item in menu.Items)
        {
            item.ForeColor = ThemeTable.C(item.Enabled ? theme.Text : theme.TextDim);
            if (item is Forms.ToolStripMenuItem) item.Padding = new Forms.Padding(10, 3, 12, 3);
            if (item is Forms.ToolStripLabel label)
            {
                label.Padding = new Forms.Padding(9, 4, 9, 4);
                label.ForeColor = ThemeTable.C(theme.TextDim);
                if (ReferenceEquals(menu.Items[0], label))
                {
                    var renderer = (TrayMenuRenderer)menu.Renderer;
                    renderer.header = label;
                    renderer.headerFont = new Font(label.Font, FontStyle.Bold);
                    label.Font = renderer.headerFont;
                }
            }
            if (item is Forms.ToolStripMenuItem parent && parent.HasDropDownItems)
            {
                SetRenderer(parent.DropDown, theme);
                parent.DropDown.BackColor = ThemeTable.C(theme.Surface);
                parent.DropDown.ForeColor = ThemeTable.C(theme.Text);
                foreach (Forms.ToolStripItem child in parent.DropDownItems)
                    child.ForeColor = ThemeTable.C(child.Enabled ? theme.Text : theme.TextDim);
            }
        }
    }

    private static void SetRenderer(Forms.ToolStripDropDown menu, ThemePreset theme)
    {
        if (menu.Renderer is TrayMenuRenderer previous) previous.Detach(menu, EventArgs.Empty);
        menu.Renderer = new TrayMenuRenderer(menu, theme);
    }

    private void TrackPointer(object sender, EventArgs e)
    {
        if (!menu.Visible)
        {
            ResetWhenHidden(sender, e);
            return;
        }

        // 原生菜单项、子菜单和六宫格按钮各有鼠标消息路径。只在菜单打开时采样，
        // 令整张卡片使用同一个坐标系，并在指针静止时跳过绘制。
        var screen = Forms.Control.MousePosition;
        bool changed = false;
        if (screen != lastPointer)
        {
            lastPointer = screen;
            var point = menu.PointToClient(screen);
            if (menu.ClientRectangle.Contains(point))
            {
                changed = motion.Follow(new Wpf.Point(point.X, point.Y));
                returning = false;
            }
            else if (motion.Leave())
            {
                returning = Wpf.SystemParameters.ClientAreaAnimation;
                if (!returning) motion.Reset();
                changed = true;
            }
        }

        var selected = menu.Items.OfType<Forms.ToolStripMenuItem>().FirstOrDefault(item => item.Enabled && (item.Selected || item.Pressed));
        var target = selected == null ? RectangleF.Empty : ItemPlate(selected);
        if (target != highlightTo)
        {
            highlightFrom = HighlightAt();
            highlightTo = target;
            highlightStarted = Wpf.SystemParameters.ClientAreaAnimation ? Stopwatch.GetTimestamp() : 0;
            changed = true;
        }
        if (changed || returning || highlightStarted != 0) menu.Invalidate(changed || returning);
        if (returning && motion.Strength == 0)
        {
            motion.Reset();
            returning = false;
        }
    }

    private void ResetWhenHidden(object sender, EventArgs e)
    {
        if (menu.Visible) return;
        pointerTimer.Stop();
        motion.Reset();
        returning = false;
        highlightFrom = highlightTo = RectangleF.Empty;
        highlightStarted = 0;
    }

    private void Detach(object sender, EventArgs e)
    {
        menu.VisibleChanged -= ResetWhenHidden;
        menu.Disposed -= Detach;
        pointerTimer.Dispose();
        if (header is { IsDisposed: false }) header.ResetFont();
        headerFont?.Dispose();
    }

    protected override void OnRenderToolStripBackground(Forms.ToolStripRenderEventArgs e)
    {
        var bounds = menu.ClientRectangle;
        float dpi = menu.DeviceDpi / 96f;
        double inset = 7 * dpi;
        if (Wpf.SystemParameters.HighContrast || bounds.Width <= 2 * inset || bounds.Height <= 2 * inset)
        {
            base.OnRenderToolStripBackground(e);
            return;
        }

        if (menu.Visible && !pointerTimer.Enabled)
        {
            lastPointer = Forms.Control.MousePosition;
            pointerTimer.Start();
        }

        var graphics = e.Graphics;
        var state = graphics.Save();
        try
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var backdrop = new SolidBrush(ThemeTable.C(Palette.Mix(theme.Surface, theme.BgBottom, .55)));
            graphics.FillRectangle(backdrop, bounds);
            var card = new Wpf.Rect(inset, inset, bounds.Width - 2 * inset, bounds.Height - 2 * inset);
            double radius = 13 * dpi;
            double strength = motion.Strength;
            var corners = motion.Outline(card, radius, strength);
            using var outline = new GraphicsPath();
            outline.AddPolygon(Array.ConvertAll(corners, point => new PointF((float)point.X, (float)point.Y)));
            using var surface = new LinearGradientBrush(bounds,
                ThemeTable.C(Palette.Mix(theme.Surface, theme.Accent, .055)), ThemeTable.C(theme.Surface),
                LinearGradientMode.Vertical);
            using var border = new Pen(ColorTable.MenuBorder, dpi);
            graphics.FillPath(surface, outline);
            graphics.DrawPath(border, outline);
            if (strength > 0)
            {
                var color = ThemeTable.C(ColorContrast.Legible(theme.Accent, new[] { theme.Surface }, 1.6));
                using var light = Glow(color, 36, 128 * dpi, strength);
                graphics.FillPath(light, outline);
                using var edgeLight = Glow(color, 160, 84 * dpi, strength);
                using var edge = new Pen(edgeLight, 1.5f * dpi);
                graphics.DrawPath(edge, outline);
            }
            var highlight = HighlightAt();
            if (!highlight.IsEmpty && highlight.Width > 10 && highlight.Height > 8)
            {
                using var plate = Rounded(Rectangle.Round(highlight), Math.Min((int)(8 * dpi), (int)(highlight.Height / 2)));
                using var ink = new SolidBrush(ThemeTable.C(Palette.Mix(theme.Surface,
                    ColorContrast.Legible(theme.Accent, new[] { theme.Surface }, 2), .19)));
                graphics.FillPath(ink, plate);
            }
        }
        finally { graphics.Restore(state); }
    }

    private RectangleF ItemPlate(Forms.ToolStripItem item)
    {
        float inset = 12f * menu.DeviceDpi / 96f;
        return new RectangleF(inset, item.Bounds.Top + 1, Math.Max(1, menu.Width - inset * 2), Math.Max(1, item.Height - 2));
    }

    private RectangleF HighlightAt()
    {
        if (highlightStarted == 0) return highlightTo;
        var progress = Math.Min(1, Stopwatch.GetElapsedTime(highlightStarted).TotalMilliseconds / 192d);
        if (progress >= 1) { highlightStarted = 0; return highlightTo; }
        var from = highlightFrom.IsEmpty
            ? new RectangleF(highlightTo.X, highlightTo.Y + highlightTo.Height / 2, highlightTo.Width, 0)
            : highlightFrom;
        var to = highlightTo.IsEmpty
            ? new RectangleF(from.X, from.Y + from.Height / 2, from.Width, 0)
            : highlightTo;
        float t = (float)(1 - Math.Pow(1 - progress, 3));
        float stretch = (float)Math.Sin(progress * Math.PI) * Math.Min(Math.Abs(to.Y - from.Y) * .18f, 9f);
        return new RectangleF(from.X, from.Y + (to.Y - from.Y) * t - stretch / 2,
            from.Width + (to.Width - from.Width) * t, from.Height + (to.Height - from.Height) * t + stretch);
    }

    private PathGradientBrush Glow(Color color, int alpha, float radius, double strength)
    {
        using var ellipse = new GraphicsPath();
        float x = (float)motion.Pointer.X;
        float y = (float)motion.Pointer.Y;
        ellipse.AddEllipse(x - radius, y - radius, 2 * radius, 2 * radius);
        return new PathGradientBrush(ellipse)
        {
            CenterPoint = new PointF(x, y),
            CenterColor = Color.FromArgb((int)(alpha * strength), color),
            SurroundColors = [Color.FromArgb(0, color)]
        };
    }

    protected override void OnRenderToolStripBorder(Forms.ToolStripRenderEventArgs e)
    {
        if (Wpf.SystemParameters.HighContrast) base.OnRenderToolStripBorder(e);
    }
    private static GraphicsPath Rounded(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        int d = radius * 2;
        path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Top, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure(); return path;
    }
    protected override void OnRenderImageMargin(Forms.ToolStripRenderEventArgs e) { }
    protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Enabled || (!e.Item.Pressed && !(e.Item.Selected && Wpf.SystemParameters.HighContrast))) return;
        int inset = (int)Math.Round(12 * menu.DeviceDpi / 96d);
        int left = Math.Max(0, inset - e.Item.Bounds.Left);
        int right = Math.Min(e.Item.Width, menu.ClientSize.Width - inset - e.Item.Bounds.Left);
        int height = e.Item.Height - 2;
        if (right - left < 12 || height < 12) return;
        using var path = Rounded(new Rectangle(left, 1, right - left, height), 6);
        var previous = e.Graphics.SmoothingMode;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var fill = new SolidBrush(Color.FromArgb(e.Item.Pressed ? 38 : 23, ThemeTable.C(theme.Text)));
        e.Graphics.FillPath(fill, path);
        e.Graphics.SmoothingMode = previous;
    }
    protected override void OnRenderItemCheck(Forms.ToolStripItemImageRenderEventArgs e)
    {
        // Draw only a small check. Do not invoke the OS blue check-box renderer.
        using var pen = new Pen(e.Item.Enabled ? checkColor : ThemeTable.C(theme.TextDim), 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        float x = e.ImageRectangle.Left + e.ImageRectangle.Width / 2f;
        float y = e.Item.Height / 2f;
        using var disk = new SolidBrush(Color.FromArgb(36, checkColor));
        e.Graphics.FillEllipse(disk, x - 8, y - 8, 16, 16);
        var previous = e.Graphics.SmoothingMode;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.DrawLines(pen, new[] { new PointF(x - 4, y), new PointF(x - 1, y + 3), new PointF(x + 5, y - 4) });
        e.Graphics.SmoothingMode = previous;
    }
    protected override void OnRenderSeparator(Forms.ToolStripSeparatorRenderEventArgs e)
    {
        using var pen = new Pen(ThemeTable.C(Palette.Mix(theme.Surface, theme.Text, .10)));
        float y = e.Item.Height / 2f;
        float inset = 15f * menu.DeviceDpi / 96f;
        e.Graphics.DrawLine(pen, inset, y, Math.Max(inset, e.Item.Width - inset), y);
    }
    protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
    {
        bool header = e.Item is Forms.ToolStripLabel && ReferenceEquals(menu.Items[0], e.Item);
        e.TextColor = ThemeTable.C(!header && (e.Item is Forms.ToolStripLabel || !e.Item.Enabled) ? theme.TextDim : theme.Text);
        base.OnRenderItemText(e);
    }
    protected override void OnRenderArrow(Forms.ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = ThemeTable.C(e.Item.Enabled ? theme.Text : theme.TextDim);
        base.OnRenderArrow(e);
    }
}
