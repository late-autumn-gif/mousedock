using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using MouseDock.Controls;
using MouseDock.Models;
using Forms = System.Windows.Forms;

namespace MouseDock.Services;

/// <summary>Native tray quick choices: one shared mode, keyboard-focusable buttons.</summary>
internal sealed class TraySurfacePicker : Forms.ToolStripControlHost
{
    private readonly Dictionary<string, SurfaceButton> buttons = new();
    internal static readonly (string Mode, string Label)[] Choices =
    [ ("dock", "卡片窗"), ("mini", "迷你窗"), ("icon", "悬浮图标"),
      ("taskbar", "任务栏"), ("edge", "屏幕右侧"), ("pet", "桌宠") ];

    internal TraySurfacePicker(Action<string> select) : base(new PickerPanel
    {
        ColumnCount = 3, RowCount = 2, Size = new Size(292, 78),
        Margin = Forms.Padding.Empty, Padding = new Forms.Padding(4), TabStop = false,
        AccessibleName = "显示方式"
    })
    {
        AutoSize = false;
        Size = new Size(292, 78);
        Margin = new Forms.Padding(7, 3, 7, 6);
        var panel = (Forms.TableLayoutPanel)Control;
        for (int i = 0; i < 3; i++) panel.ColumnStyles.Add(new(Forms.SizeType.Percent, 100f / 3));
        for (int i = 0; i < 2; i++) panel.RowStyles.Add(new(Forms.SizeType.Percent, 50));
        foreach (var (mode, label) in Choices)
        {
            string target = mode;
            var button = new SurfaceButton(mode, label)
            {
                Text = label, Tag = mode, Dock = Forms.DockStyle.Fill,
                FlatStyle = Forms.FlatStyle.Flat, Margin = new Forms.Padding(1),
                AccessibleName = label, TabStop = true, UseVisualStyleBackColor = false
            };
            button.FlatAppearance.BorderSize = 0;
            button.Click += (_, _) =>
            {
                (Owner as Forms.ToolStripDropDown)?.Close(Forms.ToolStripDropDownCloseReason.ItemClicked);
                select(target);
            };
            panel.Controls.Add(button);
            buttons.Add(mode, button);
        }
    }

    internal void Refresh(ThemePreset theme, string mode)
    {
        var panel = (PickerPanel)Control;
        panel.Theme = theme;
        panel.BackColor = Color.Transparent;
        panel.Invalidate();
        foreach (var (key, button) in buttons)
        {
            bool selected = key == mode;
            button.Text = (selected ? "✓ " : "") + Array.Find(Choices, c => c.Mode == key).Label;
            button.AccessibleDescription = selected ? "当前显示方式" : "";
            button.RefreshTheme(theme, selected);
        }
    }

    private sealed class PickerPanel : Forms.TableLayoutPanel
    {
        internal ThemePreset Theme;

        protected override void OnPaintBackground(Forms.PaintEventArgs e)
        {
            base.OnPaintBackground(e);
            if (Theme == null || System.Windows.SystemParameters.HighContrast || Width < 4 || Height < 4) return;
            var graphics = e.Graphics;
            var state = graphics.Save();
            try
            {
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using var path = TrayMenuRenderer.Rounded(Rectangle.Inflate(ClientRectangle, -1, -1), 10 * DeviceDpi / 96);
                var tone = Palette.Mix(Theme.Surface, Theme.Text, .046);
                using var fill = new SolidBrush(Color.FromArgb(tone.R, tone.G, tone.B));
                graphics.FillPath(fill, path);
            }
            finally { graphics.Restore(state); }
        }
    }

    private sealed class SurfaceButton(string mode, string label) : Forms.Button
    {
        private ThemePreset theme;
        private bool selected;
        private bool hover;
        private readonly HoverCardMotion motion = new();
        private readonly Forms.Timer settle = new() { Interval = 16 };

        internal void RefreshTheme(ThemePreset value, bool active)
        {
            theme = value;
            selected = active;
            BackColor = Color.Transparent;
            motion.Reset();
            settle.Stop();
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseMove(Forms.MouseEventArgs e)
        {
            base.OnMouseMove(e);
            settle.Stop();
            if (motion.Follow(new System.Windows.Point(e.X, e.Y))) Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hover = false;
            if (motion.Leave() && System.Windows.SystemParameters.ClientAreaAnimation)
            {
                settle.Tick -= SettleFrame;
                settle.Tick += SettleFrame;
                settle.Start();
            }
            else motion.Reset();
            Invalidate();
        }

        private void SettleFrame(object sender, EventArgs e)
        {
            if (motion.Strength == 0 || !Visible) settle.Stop();
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) settle.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnPaint(Forms.PaintEventArgs e)
        {
            if (theme == null || System.Windows.SystemParameters.HighContrast) { base.OnPaint(e); return; }
            OnPaintBackground(e);
            var g = e.Graphics;
            static Color C(System.Windows.Media.Color c) => Color.FromArgb(c.R, c.G, c.B);
            float d = DeviceDpi / 96f;
            float radius = Math.Min(8 * d, Height / 3f);
            float right = Width - 1, bottom = Height - 1;
            if (right < 2 || bottom < 2) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var bounds = new RectangleF(2, 2, right - 3, bottom - 3);
            if (bounds.Width < 2 || bounds.Height < 2) return;
            double strength = motion.Strength;
            using var tile = TrayMenuRenderer.ProjectedPlate(motion, bounds, radius, strength);
            var accent = ColorContrast.Legible(Palette.InterfaceAccent(theme, App.Settings.AppearanceMode), new[] { theme.Surface }, 3);
            using var fill = new SolidBrush(Color.FromArgb(selected ? 52 : hover ? 24 : 0, C(selected ? accent : theme.Text)));
            using var border = new Pen(Color.FromArgb(Focused ? 150 : 0, C(accent)));
            g.FillPath(fill, tile);
            g.DrawPath(border, tile);
            if (strength > 0)
            {
                using var light = TrayMenuRenderer.Glow(motion.Pointer, C(accent), 29, 22 * d, strength);
                using var rim = TrayMenuRenderer.Glow(motion.Pointer, C(accent), 70, 16 * d, strength);
                using var edge = new Pen(rim, 1);
                g.FillPath(light, tile);
                g.DrawPath(edge, tile);
            }
            // 底板、图标和文字共用按钮自己的指针坐标。原生按钮的命中区保持稳定。
            var pose = motion.ContentTransform(new System.Windows.Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height),
                new System.Windows.Rect(0, 0, Width, Height), strength);
            using var projection = new Matrix((float)pose.M11, (float)pose.M12, (float)pose.M21, (float)pose.M22,
                (float)pose.OffsetX, (float)pose.OffsetY);
            g.MultiplyTransform(projection);
            float glyphScale = Math.Min(.82f * d, Height / 25f);
            float glyphWidth = 16 * glyphScale;
            float gap = 3 * d;
            using var alignment = new StringFormat(StringFormat.GenericTypographic)
            {
                LineAlignment = StringAlignment.Center,
                FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip
            };
            using var preferredFont = new Font(Font.FontFamily, 11.5f * d, Font.Style, GraphicsUnit.Pixel);
            float preferredWidth = g.MeasureString(label, preferredFont, PointF.Empty, alignment).Width;
            float available = Math.Max(1, Width - glyphWidth - gap - 8 * d);
            using var labelFont = new Font(preferredFont.FontFamily,
                preferredFont.Size * Math.Min(1, available / Math.Max(1, preferredWidth)), preferredFont.Style, GraphicsUnit.Pixel);
            float textWidth = g.MeasureString(label, labelFont, PointF.Empty, alignment).Width;
            float start = Math.Max(4 * d, (Width - glyphWidth - gap - textWidth) / 2);
            var glyphState = g.Save();
            g.TranslateTransform(start, (Height - glyphWidth) / 2);
            g.ScaleTransform(glyphScale, glyphScale);
            using var pen = new Pen(C(selected ? accent : theme.Text), 1.25f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
            switch (mode)
            {
                case "dock": g.DrawRectangle(pen, 1, 2, 14, 11); g.DrawLine(pen, 1, 5, 15, 5); break;
                case "mini": g.DrawRectangle(pen, 2, 5, 12, 7); g.DrawLine(pen, 5, 8, 11, 8); break;
                case "icon": g.DrawEllipse(pen, 2, 2, 12, 12); g.DrawArc(pen, 5, 5, 6, 6, 0, 255); break;
                case "taskbar": g.DrawRectangle(pen, 1, 3, 14, 10); g.DrawLine(pen, 2, 10, 14, 10); break;
                case "edge": g.DrawRectangle(pen, 1, 3, 14, 10); g.DrawLine(pen, 12, 4, 12, 12); break;
                case "pet":
                    g.DrawPolygon(pen, [new Point(2, 3), new Point(6, 6), new Point(10, 6), new Point(14, 3),
                        new Point(14, 11), new Point(11, 14), new Point(5, 14), new Point(2, 11)]);
                    g.DrawLine(pen, 6, 10, 6, 11); g.DrawLine(pen, 10, 10, 10, 11);
                    break;
            }
            g.Restore(glyphState);
            float textStart = start + glyphWidth + gap;
            var textBounds = new RectangleF(textStart, 0, Math.Max(1, Width - textStart - 3 * d), Height);
            using var textInk = new SolidBrush(C(theme.Text));
            g.DrawString(label, labelFont, textInk, textBounds, alignment);
        }
    }
}
