using System.Reflection;
using MouseDock.Models;
using Forms = System.Windows.Forms;

internal static class TrayInteractionChecks
{
    internal static void Hover()
    {
        var type = typeof(AppSettings).Assembly.GetType("MouseDock.Services.TrayHoverState");
        Require(type != null, "Tray hover ownership is missing.");
        object state = Activator.CreateInstance(type!, true)!;
        var tick = type!.GetMethod("Tick", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var pin = type.GetMethod("Pin", BindingFlags.Instance | BindingFlags.NonPublic)!;
        string Tick(long time, bool tray, bool window = false, bool busy = false, bool visible = false,
            bool enabled = true) => tick.Invoke(state, [time, enabled, tray, window, busy, visible])!.ToString()!;
        Require(Tick(0, true) == "None" && Tick(349, true) == "None" && Tick(350, true) == "Open",
            "Hover did not honor its delay.");
        Require(Tick(500, false, true, visible: true) == "None", "Entering the preview closed it.");
        Require(Tick(800, false, visible: true) == "None" &&
            Tick(1400, false, busy: true, visible: true) == "None", "An open menu failed to hold the preview.");
        Require(Tick(1500, false, visible: true) == "None" && Tick(2150, false, visible: true) == "Close",
            "Leaving the preview did not close only the temporary window.");
        Require(Tick(2300, true, visible: true) == "None" &&
            Tick(3000, false, visible: true) == "None", "A manual visible window was auto-hidden.");
        Tick(4000, true);
        Require(Tick(4350, true) == "Open" && (bool)pin.Invoke(state, null)!,
            "Clicking did not transfer preview ownership.");
        Require(Tick(6000, false, visible: true) == "None", "A pinned preview was auto-hidden.");
        Tick(7000, true);
        Tick(7350, true);
        Require(Tick(7400, false, enabled: false) == "Close", "Disabling hover left its temporary window.");
        Tick(8000, true);
        Require(Tick(8500, false) == "None" && Tick(9000, true) == "None",
            "A canceled hover reused an old enter deadline.");
    }

    internal static void Menu()
    {
        var type = typeof(AppSettings).Assembly.GetType("MouseDock.Services.TrayMenuRenderer");
        Require(type != null, "Themed tray renderer is missing.");
        using var menu = new Forms.ContextMenuStrip();
        int clicks = 0;
        var command = new MouseDock.Services.TraySubmenuItem("Device") { Checked = true };
        command.Click += (_, _) => clicks++;
        var child = new Forms.ToolStripMenuItem("Child") { Enabled = false };
        command.DropDownItems.Add(child);
        menu.Items.Add(command);
        var apply = type!.GetMethod("Apply", BindingFlags.Static | BindingFlags.NonPublic)!;
        foreach (var theme in new[] { ThemePreset.ById("cloud"), ThemePreset.ById("reference-mint"), MouseDock.Services.ReferenceThemes.Resolve("rose", "light") })
        {
            apply.Invoke(null, [menu, theme]);
            Require(menu.BackColor.R == theme.Surface.R && menu.ForeColor.G == theme.Text.G,
                "The tray menu did not follow the active palette.");
            Require(command.Checked && !child.Enabled && command.DropDown.Renderer.GetType() == type,
                "The theme replaced command state or skipped submenus.");
            Require(!menu.DropShadowEnabled && !command.DropDown.DropShadowEnabled,
                "The tray popup or its submenu retained the native outer shadow.");
            menu.Size = menu.GetPreferredSize(System.Drawing.Size.Empty);
            if (!System.Windows.SystemParameters.HighContrast)
            {
                command.DropDown.Size = command.DropDown.GetPreferredSize(System.Drawing.Size.Empty);
                foreach (var popup in new Forms.ToolStripDropDown[] { menu, command.DropDown })
                    Require(popup.Region is { } region && !region.IsVisible(0, 0) &&
                        region.IsVisible(popup.Width / 2, 2),
                        "The native popup retained square corners or clipped the middle edge.");
            }
            using var bitmap = new System.Drawing.Bitmap(menu.Width, menu.Height);
            menu.DrawToBitmap(bitmap, menu.ClientRectangle);
            Require(bitmap.GetPixel(2, 2).A != 0, "The tray menu rendered blank.");
            var topEdge = bitmap.GetPixel(bitmap.Width / 2, 0);
            var surface = menu.BackColor;
            Require(Math.Abs(topEdge.R - surface.R) + Math.Abs(topEdge.G - surface.G) + Math.Abs(topEdge.B - surface.B) < 48,
                "The popup exterior is painted with a different background from its surface.");
            int blueBoxPixels = 0;
            for (int y = 0; y < bitmap.Height; y++) for (int x = 0; x < System.Math.Min(30, bitmap.Width); x++)
            {
                var pixel = bitmap.GetPixel(x, y);
                if (pixel.B > 180 && pixel.G > 100 && pixel.R < 180 && pixel.B - pixel.R > 25) blueBoxPixels++;
            }
            Require(blueBoxPixels < 70, "Checked tray items still paint a large system-blue box.");
            System.IO.Directory.CreateDirectory("artifacts/tray-renderer");
            bitmap.Save("artifacts/tray-renderer/" + theme.Id + ".png");
        }
        command.PerformClick();
        Require(clicks == 1, "The renderer changed command invocation.");
        var settings = new AppSettings();
        typeof(AppSettings).GetProperty("TrayHover")!.SetValue(settings, true);
        Require((bool)typeof(AppSettings).GetProperty("TrayHover")!.GetValue(settings.Clone())!,
            "Hover was not retained in the settings draft.");
    }

    internal static void Controller()
    {
        var type = typeof(AppSettings).Assembly.GetType("MouseDock.Services.TrayHoverController")!;
        var window = new System.Windows.Window
        {
            Width = 180, Height = 90, Left = 180, Top = 180, ShowInTaskbar = false,
            WindowStyle = System.Windows.WindowStyle.None, ShowActivated = false
        };
        using var icon = new Forms.NotifyIcon
        {
            Icon = (System.Drawing.Icon)System.Drawing.SystemIcons.Application.Clone(), Visible = true
        };
        bool enabled = true;
        using var controller = (IDisposable)Activator.CreateInstance(type,
            BindingFlags.Instance | BindingFlags.NonPublic, null,
            [new Func<bool>(() => enabled), new Func<System.Windows.Window>(() => window), new Func<bool>(() => false)], null)!;
        object? Call(string method, params object[] args) => type.GetMethod(method,
            BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(controller, args);
        try
        {
            Call("Attach", icon);
            Call("Move", icon, new Forms.MouseEventArgs(Forms.MouseButtons.None, 0, 0, 0, 0));
            var state = type.GetField("state", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(controller)!;
            var tick = state.GetType().GetMethod("Tick", BindingFlags.Instance | BindingFlags.NonPublic)!;
            tick.Invoke(state, [Environment.TickCount64 - 400, true, true, false, false, false]);
            Call("Tick", controller, EventArgs.Empty);
            Require(window.IsVisible && (bool)Call("Owns", window)!, "Hover did not open a temporary native window.");
            Require((bool)Call("Pin")! && window.IsVisible && !(bool)Call("Owns", window)!,
                "Pinning failed to retain the manually owned window.");
            Call("Detach", icon);
            controller.Dispose();
            Require(window.IsVisible, "Controller disposal hid a manually pinned window.");
        }
        finally
        {
            window.Close();
            var image = icon.Icon;
            icon.Visible = false;
            icon.Icon = null;
            image?.Dispose();
        }
    }

    internal static void LocalMenuTilt() => LocalMenuTilt("dark");

    internal static void LightMenuTilt() => LocalMenuTilt("light");

    private static void LocalMenuTilt(string appearanceMode)
    {
        using var fixture = new AppearanceFixture();
        fixture.Settings.AppearanceMode = appearanceMode;
        fixture.Set("Theme", MouseDock.Services.Palette.ResolveTheme(fixture.Settings));
        var settings = new MouseDock.Views.SettingsWindow
        {
            Topmost = true, WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = 60, Top = 50
        };
        fixture.Set("SettingsView", settings);
        var originalPointer = Forms.Cursor.Position;
        var create = typeof(MouseDock.App).GetMethod("CreateTrayMenu", BindingFlags.Static | BindingFlags.NonPublic)!;
        using var menu = (Forms.ContextMenuStrip)create.Invoke(null, [null])!;
        string output = $"artifacts/tray-local-{appearanceMode}";
        System.IO.Directory.CreateDirectory(output);
        try
        {
            settings.Show();
            settings.SelectSection("appearance");
            TaskbarEmbeddingChecks.Pump(230);
            var origin = settings.PointToScreen(new System.Windows.Point(130, 15));
            var anchor = new System.Drawing.Point((int)origin.X, (int)origin.Y);
            Forms.Cursor.Position = new System.Drawing.Point(anchor.X - 18, anchor.Y - 12);
            menu.Show(anchor);
            TaskbarEmbeddingChecks.Pump(235);
            Require(menu.Visible, "The tray menu closed before desktop verification.");
            using var idle = Capture(menu);
            var scan = menu.Items.OfType<Forms.ToolStripMenuItem>().Single(item => item.Text == "刷新设备");
            Move(menu, scan.Bounds, 52);
            TaskbarEmbeddingChecks.Pump(260);
            menu.Update();
            using var hover = Capture(menu);
            Require(idle.Size == hover.Size, "The popup resized when hovering over a menu item.");
            int changed = 0;
            for (int y = 0; y < idle.Height; y++)
            for (int x = 0; x < idle.Width; x++)
            {
                if (idle.GetPixel(x, y) == hover.GetPixel(x, y)) continue;
                Require(y >= scan.Bounds.Top - 5 && y <= scan.Bounds.Bottom + 5,
                    "An unrelated row or the popup outline changed while hovering.");
                changed++;
            }
            Require(changed > 150, "The hovered menu row did not repaint.");
            if (!System.Windows.SystemParameters.HighContrast)
            {
                int nearEdge = (int)Math.Round(9 * menu.DeviceDpi / 96d);
                int rowCenter = scan.Bounds.Top + scan.Height / 2;
                int rightEdge = hover.Width - 1 - nearEdge;
                Require(hover.GetPixel(nearEdge, rowCenter) != idle.GetPixel(nearEdge, rowCenter) &&
                    hover.GetPixel(rightEdge, rowCenter) != idle.GetPixel(rightEdge, rowCenter) &&
                    hover.GetPixel(1, rowCenter) == idle.GetPixel(1, rowCenter) &&
                    hover.GetPixel(hover.Width - 2, rowCenter) == idle.GetPixel(hover.Width - 2, rowCenter),
                    "The row highlight must reach both gutters while keeping the popup rim intact.");
            }
            hover.Save(output + "/menu-hover.png");

            var surfaceMenu = menu.Items.OfType<MouseDock.Services.TraySurfaceMenu>().Single();
            Move(menu, surfaceMenu.Bounds, 52);
            surfaceMenu.PerformClick();
            TaskbarEmbeddingChecks.Pump(220);
            var popup = surfaceMenu.DropDown;
            Require(popup.Visible && popup.Left >= menu.Right - 4, "The display modes did not open at the right.");
            var rows = popup.Items.OfType<Forms.ToolStripMenuItem>().ToArray();
            Require(rows.Length == 6 && rows.Select(row => row.Bounds.Left).Distinct().Count() == 1 &&
                rows.Zip(rows.Skip(1)).All(pair => pair.First.Bounds.Bottom <= pair.Second.Bounds.Top),
                "The display modes did not form a single column.");
            var row = rows[0];
            Move(popup, row.Bounds, 15);
            TaskbarEmbeddingChecks.Pump(260);
            using var left = Capture(popup);
            Move(popup, row.Bounds, row.Width - 16);
            TaskbarEmbeddingChecks.Pump(200);
            using var right = Capture(popup);
            int changedRowPixels = 0;
            for (int y = 0; y < right.Height; y++)
            for (int x = 0; x < right.Width; x++)
            {
                if (left.GetPixel(x, y) == right.GetPixel(x, y)) continue;
                Require(y >= row.Bounds.Top - 5 && y <= row.Bounds.Bottom + 5,
                    "Pointer movement changed pixels outside the hovered display mode.");
                changedRowPixels++;
            }
            Require(changedRowPixels > 35, "Opposite sides of the display mode used the same hover pose.");
            right.Save(output + "/surface-menu-hover.png");
            popup.Close();

            var appearance = menu.Items.OfType<Forms.ToolStripMenuItem>().Single(item => item.Text == "外观模式");
            Move(menu, appearance.Bounds, 52);
            appearance.ShowDropDown();
            TaskbarEmbeddingChecks.Pump(200);
            Require(appearance.DropDown.Visible && !appearance.DropDown.DropShadowEnabled, "The submenu did not open with the same exterior treatment.");
            var child = appearance.DropDownItems.OfType<Forms.ToolStripMenuItem>().First();
            Move(appearance.DropDown, child.Bounds, 52);
            TaskbarEmbeddingChecks.Pump(250);
            appearance.DropDown.Update();
            var renderer = appearance.DropDown.Renderer;
            var field = renderer.GetType().GetField("tiltedItem", BindingFlags.NonPublic | BindingFlags.Instance)!;
            Require(System.Windows.SystemParameters.HighContrast || ReferenceEquals(field.GetValue(renderer), child),
                $"The native submenu did not track its locally hovered row. Visible={appearance.DropDown.Visible}, " +
                $"pointer={appearance.DropDown.PointToClient(Forms.Cursor.Position)}, row={child.Bounds}, " +
                $"hit={appearance.DropDown.GetItemAt(appearance.DropDown.PointToClient(Forms.Cursor.Position))?.Text}, " +
                $"tracked={(field.GetValue(renderer) as Forms.ToolStripMenuItem)?.Text}, " +
                $"owns={ReferenceEquals(renderer.GetType().GetField("menu", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(renderer), appearance.DropDown)}");
            using var submenu = Capture(appearance.DropDown);
            submenu.Save(output + "/submenu-hover.png");
            appearance.HideDropDown();
            var exit = menu.Items.OfType<Forms.ToolStripMenuItem>().Last();
            Move(menu, exit.Bounds, 52);
            TaskbarEmbeddingChecks.Pump(260);
            using var exitHover = Capture(menu);
            exitHover.Save(output + "/exit-hover.png");
        }
        finally
        {
            menu.Close();
            settings.Hide();
            Forms.Cursor.Position = originalPointer;
        }

        static void Move(Forms.Control control, System.Drawing.Rectangle bounds, int x)
        {
            Forms.Cursor.Position = control.PointToScreen(new System.Drawing.Point(bounds.Left + x, bounds.Top + bounds.Height / 2));
        }

        static System.Drawing.Bitmap Capture(Forms.Control control)
        {
            var area = control.RectangleToScreen(control.ClientRectangle);
            var image = new System.Drawing.Bitmap(area.Width, area.Height);
            using var graphics = System.Drawing.Graphics.FromImage(image);
            graphics.CopyFromScreen(area.Location, System.Drawing.Point.Empty, area.Size);
            return image;
        }
    }

    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
