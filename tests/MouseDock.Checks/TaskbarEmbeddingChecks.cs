using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Windows.Media;
using MouseDock.Controls;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Views;

internal static class TaskbarEmbeddingChecks
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string? title);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out NativeRect rect);
    [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(NativePoint point);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }

    internal static void GlassOverlay()
    {
        // A striped input lets the test distinguish displaced pixels from an edge tint.
        const int length = 16, depth = 12, lens = 8;
        foreach (bool verticalSource in new[] { false, true })
        foreach (bool leading in new[] { false, true })
        {
            var input = new byte[length * depth * 4];
            var output = new byte[length * lens * 4];
            for (int across = 0; across < depth; across++)
                for (int along = 0; along < length; along++)
                {
                    int offset = 4 * (verticalSource ? along * depth + across : across * length + along);
                    byte value = (byte)((leading ? depth - 1 - across : across) * 20);
                    input[offset] = input[offset + 1] = input[offset + 2] = value;
                }
            TaskbarGlassRefraction.BendPixels(input, output, length, depth, lens, verticalSource, leading);
            int Pixel(int row) => 4 * (verticalSource
                ? 5 * lens + (leading ? row : lens - 1 - row)
                : (leading ? row : lens - 1 - row) * length + 5);
            int edge = Pixel(0);
            Require(output[edge + 3] > 0 && output[edge + 1] > output[edge] && output[edge] > 0 &&
                output[Pixel(lens - 1) + 3] == 0, "Glass must displace and disperse sample pixels with a clear inner edge.");
            var body = new byte[4 * 3 * 4];
            TaskbarGlassRefraction.PaintBody(input, body, length, depth, 4, 3, verticalSource, leading, 1);
            Require(body[3] is >= 70 and <= 100 && body[0] > 0 && body[0] < body[3],
                "The base glass must transmit the sampled colors at partial opacity.");
        }

        var bars = TaskbarAnchor.VisibleTaskbars();
        Require(bars.Count > 0, "The glass check requires a visible native taskbar.");
        var bounds = bars[FindWindow("Shell_TrayWnd", null)];
        var point = new NativePoint { X = (int)(bounds.Left + bounds.Width * .15), Y = (int)(bounds.Top + bounds.Height * .5) };
        var target = WindowFromPoint(point);
        const string title = "MouseDock 玻璃任务栏";
        HwndSource? FixtureWindow() => PresentationSource.CurrentSources.OfType<HwndSource>()
            .FirstOrDefault(source => source.RootVisual is Window { Title: title } &&
                GetWindowRect(source.Handle, out var r) &&
                new Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top) == bounds);

        var pointer = (Pressed: false, Position: new Point(point.X, point.Y));
        using (var overlay = new TaskbarGlassOverlay(Dispatcher.CurrentDispatcher, () => pointer))
        {
            Require(FixtureWindow()?.RootVisual is Window { Opacity: 0 },
                "The overlay must wait for its first frame before becoming visible.");
            Pump(1050);
            Require(FixtureWindow()?.RootVisual is Window { Opacity: 1 },
                "The overlay must reveal the first complete frame.");
            var handle = FixtureWindow()?.Handle ?? IntPtr.Zero;
            Require(handle != IntPtr.Zero && GetWindowRect(handle, out var rect) &&
                new Rect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top) == bounds,
                "Glass must cover the full native taskbar bounds.");
            Require((GetWindowLong(handle, -20) & 0x08080020) == 0x08080020,
                "The glass window must be layered, non-activating and click-through.");
            Require(WindowFromPoint(point) == target && target != handle,
                "Native hit testing must still reach the same taskbar target.");
            var visual = HwndSource.FromHwnd(handle)!.RootVisual!;
            var dpi = VisualTreeHelper.GetDpi(visual);
            int width = (int)bounds.Width, height = (int)bounds.Height;
            System.Windows.Media.Imaging.RenderTargetBitmap Render()
            {
                var image = new System.Windows.Media.Imaging.RenderTargetBitmap(
                    width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
                image.Render(visual);
                return image;
            }
            var pixels = Render();
            bool vertical = height > width;
            byte Alpha(int length, int cross)
            {
                var sample = new byte[4];
                pixels.CopyPixels(vertical ? new Int32Rect(cross, length, 1, 1)
                    : new Int32Rect(length, cross, 1, 1), sample, 4, 0);
                return sample[3];
            }
            int center = (int)((vertical ? height : width) * .15);
            var iconBoxes = TaskbarLayoutReader.GlassIconBounds(FindWindow("Shell_TrayWnd", null), bounds, dpi.DpiScaleX);
            int DrawnIcons() => iconBoxes.Count(box =>
            {
                int x = (int)(box.X - bounds.X), y = (int)(box.Y - bounds.Y);
                for (int dy = 0; dy < (int)box.Height; dy++)
                for (int dx = 0; dx < (int)box.Width; dx++)
                {
                    int cross = vertical ? x + dx : y + dy;
                    int thickness = vertical ? width : height;
                    if (cross < thickness * .34 || cross > thickness * .66) continue;
                    if ((vertical ? Alpha(y + dy, cross) : Alpha(x + dx, cross)) >= 225) return true;
                }
                return false;
            });
            int drawn = DrawnIcons();
            Console.WriteLine($"Glass icon silhouettes: {drawn}/{iconBoxes.Length} candidates.");
            Require(iconBoxes.Length > 0 && drawn > 0,
                "Native app and tray icon silhouettes must appear in the material overlay.");
            int span = vertical ? width : height;
            byte bodyAlpha = Alpha(center, span / 2);
            Require(bodyAlpha is >= 70 and <= 130 &&
                Alpha(center, 1) > bodyAlpha && Alpha(center, span - 2) > bodyAlpha,
                "Glass must fill the bar with a translucent body and retain brighter bevels.");
            var monitor = System.Windows.Forms.Screen.FromHandle(FindWindow("Shell_TrayWnd", null)).Bounds;
            bool leadingEdge = vertical ? bounds.Left + bounds.Width / 2 > monitor.Left + monitor.Width / 2
                : bounds.Top + bounds.Height / 2 > monitor.Top + monitor.Height / 2;
            int insideBevel = (int)Math.Ceiling(7 * (vertical ? dpi.DpiScaleX : dpi.DpiScaleY));
            if (insideBevel < span / 3 - 1)
                Require(Alpha(center, leadingEdge ? insideBevel : span - 1 - insideBevel) > bodyAlpha,
                    "The real desktop sample must extend into the lens beyond the painted highlights.");
            if (Environment.GetEnvironmentVariable("MOUSEDOCK_FULL_GLASS_PREVIEW") is { Length: > 0 } path)
            {
                using var bitmap = new System.Drawing.Bitmap((int)bounds.Width, (int)bounds.Height);
                using var graphics = System.Drawing.Graphics.FromImage(bitmap);
                graphics.CopyFromScreen((int)bounds.Left, (int)bounds.Top, 0, 0, bitmap.Size);
                bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            }
            pointer.Pressed = true;
            Pump(65);
            pixels = Render();
            Require(DrawnIcons() > 0, "A stationary press must not clear the glass icons.");
            pointer.Pressed = false;
            Pump(125);
            pixels = Render();
            Require(DrawnIcons() > 0, "An ordinary click must keep the glass icons visible.");
            pointer.Pressed = true;
            Pump(65);
            pointer.Position = new Point(bounds.Left - 30, bounds.Top - 30);
            Pump(65);
            pixels = Render();
            Require(DrawnIcons() == 0 && Alpha(center, span / 2) >= 70,
                "Crossing the drag threshold must clear old icons while keeping the glass background.");
            Pump(580);
            pixels = Render();
            Require(DrawnIcons() == 0, "Dragging off the bar must not restore old icon silhouettes.");
            pointer.Pressed = false;
            Pump(125);
            pixels = Render();
            Require(DrawnIcons() == 0, "Released icons must stay native while Explorer settles.");
            Pump(950);
            pixels = Render();
            Require(DrawnIcons() > 0, "Stable taskbar icons must get their glass material back.");
        }
        Require(FixtureWindow() == null, "Disabling glass must remove the coverage window.");
    }

    internal static void AttachedToTaskbar()
    {
        using var fixture = new Fixture();
        fixture.Window.Show();
        fixture.Window.UpdateAnchor();
        Pump(100);
        IntPtr handle = new WindowInteropHelper(fixture.Window).Handle;
        IntPtr taskbar = FindWindow("Shell_TrayWnd", null);
        Require(taskbar != IntPtr.Zero, "A Windows taskbar is required.");
        var parent = GetParent(handle);
        bool attached = parent == taskbar;
        if (!attached)
            Require(Environment.OSVersion.Version.Build >= 22000 && parent == IntPtr.Zero,
                "The taskbar strip needs a native parent or the Windows 11 overlay.");
        Require(fixture.Window.Opacity == 1 && fixture.Window.IsHitTestVisible,
            "The available taskbar surface must be visible and interactive.");
        Require(((GetWindowLong(handle, -16) & 0x40000000) != 0) == attached, "WS_CHILD must match the selected taskbar host.");
        Require(!attached || (GetWindowLong(handle, -16) & unchecked((int)0x80000000)) == 0, "A native taskbar child cannot also be a popup.");
        Require(!attached || (GetWindowLong(handle, -20) & 8) == 0, "The embedded strip must not compete for topmost order.");
        GetWindowRect(handle, out var stripRect);
        GetWindowRect(taskbar, out var barRect);
        Require(stripRect.Left >= barRect.Left && stripRect.Right <= barRect.Right &&
            stripRect.Top >= barRect.Top && stripRect.Bottom <= barRect.Bottom,
            "Parent-relative coordinates put the strip outside the taskbar.");
        fixture.Window.Hide();
        Require(!IsWindowVisible(handle), "Hiding the selected surface left its native child visible.");
        fixture.Window.Show();
        fixture.Window.UpdateAnchor();
        Require(GetParent(handle) == parent && IsWindowVisible(handle), "The taskbar surface did not return after Show.");
    }

    internal static void FollowsParentWithoutRefresh()
    {
        var parent = new Window { Width = 500, Height = 100, Left = -1800, Top = 100,
            WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false };
        var strip = new Window { Width = 80, Height = 40, ShowInTaskbar = false, ShowActivated = false };
        try
        {
            parent.Show();
            strip.Show();
            var type = typeof(AppSettings).Assembly.GetType("MouseDock.Services.TaskbarAnchor")!;
            var attach = type.GetMethod("Attach", BindingFlags.Public | BindingFlags.Static);
            Require(attach != null, "Missing native taskbar child attachment.");
            IntPtr parentHandle = new WindowInteropHelper(parent).Handle;
            IntPtr stripHandle = new WindowInteropHelper(strip).Handle;
            Require((bool)attach!.Invoke(null, [strip, parentHandle])!, "Native child attachment failed.");
            GetWindowRect(parentHandle, out var parentRect);
            type.GetMethod("Move")!.Invoke(null, [strip, new Rect(parentRect.Left + 25, parentRect.Top + 10, 80, 40)]);
            GetWindowRect(stripHandle, out var before);
            Require(before.Left == parentRect.Left + 25 && before.Top == parentRect.Top + 10,
                "Screen placement was not translated to the parent's client coordinates.");
            SetWindowPos(parentHandle, IntPtr.Zero, parentRect.Left + 130, parentRect.Top + 30, 0, 0, 0x0015);
            GetWindowRect(stripHandle, out var after);
            Require(after.Left - before.Left == 130 && after.Top - before.Top == 30,
                "The strip requires a timer or event repair to follow its parent.");
            parent.Hide();
            Require(!IsWindowVisible(stripHandle), "The child did not follow its hidden parent.");
            parent.Show();
            Require(IsWindowVisible(stripHandle), "The child did not follow its shown parent.");
        }
        finally { strip.Close(); parent.Close(); }
    }

    internal static void NativeComposition()
    {
        var previous = SetThreadDpiAwarenessContext(new IntPtr(-4)); // Per-monitor V2
        Require(previous != IntPtr.Zero, "Could not match the taskbar's DPI awareness.");
        try
        {
            CheckComposition(requireNative: true);
            CheckTopmostPreference(requireNative: true);
        }
        finally { SetThreadDpiAwarenessContext(previous); }
    }

    internal static void TransparentComposition() => CheckComposition(requireNative: false);

    private static void CheckComposition(bool requireNative)
    {
        // Capture actual desktop pixels from the native child or the top-level overlay.
        IntPtr taskbar = FindWindow("Shell_TrayWnd", null);
        Require(taskbar != IntPtr.Zero, "A Windows taskbar is required.");
        Require(TaskbarAnchor.TryGet(out var bounds, out _, out double dpi), "The native taskbar bounds must be available.");
        bool vertical = bounds.Height > bounds.Width;
        double thickness = vertical ? bounds.Width : bounds.Height;
        double span = Math.Floor(Math.Min(120 * dpi, vertical ? bounds.Height : bounds.Width));
        double side = Math.Min(40, thickness / dpi);
        var foreground = GetForegroundWindow();
        var target = new[] { .15, .3, .5, .7, .85 }
            .Select(position => Math.Floor(((vertical ? bounds.Height : bounds.Width) - span) * position))
            .Select(offset => vertical ? new Rect(bounds.Left, bounds.Top + offset, thickness, span)
                : new Rect(bounds.Left + offset, bounds.Top, span, thickness))
            .FirstOrDefault(rect => !TaskbarAnchor.ForegroundCoversPlacement(foreground, IntPtr.Zero, taskbar, rect));
        Require(target != default, "The foreground window covers all test regions of the native taskbar.");
        Pump(150);
        using var before = Capture(target);
        var strip = new Window { Width = target.Width / dpi, Height = target.Height / dpi, WindowStyle = WindowStyle.None,
            AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false,
            ShowActivated = false, Content = new DeviceBatteryRing { Width = side, Height = side,
                BatteryBrush = Brushes.Lime, Kind = DeviceKind.Keyboard, Level = 66 } };
        try
        {
            strip.Show();
            var type = typeof(AppSettings).Assembly.GetType("MouseDock.Services.TaskbarAnchor")!;
            bool attached = requireNative ? TaskbarAnchor.Attach(strip, taskbar) : TaskbarAnchor.AttachToExplorer(strip, taskbar);
            if (!requireNative && Environment.OSVersion.Version.Build == 26300)
                Require(!attached, "Build 26300 must keep the visible compositor fallback.");
            Require(attached || (!requireNative && Environment.OSVersion.Version.Build >= 22000),
                "The taskbar strip did not become an Explorer child window.");
            type.GetMethod("Move")!.Invoke(null, [strip, target]);
            strip.UpdateLayout();
            int ink = 0, clear = 0;
            NativePoint painted = default;
            long deadline = Environment.TickCount64 + 3000;
            do
            {
                bool ordered = TaskbarAnchor.EnsureOrder(strip, attached, false, target);
                Pump(150);
                if (!ordered) continue;
                using var after = Capture(target);
                ink = clear = 0;
                for (int y = 0; y < after.Height; y++)
                    for (int x = 0; x < after.Width; x++)
                    {
                        var a = after.GetPixel(x, y);
                        var b = before.GetPixel(x, y);
                        int delta = Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);
                        int along = vertical ? y : x;
                        if (along >= span * .25 && along < span * .75 &&
                            a.G > a.R + 60 && a.G > a.B + 25 && delta > 45)
                        {
                            ink++;
                            painted = new NativePoint { X = (int)target.X + x, Y = (int)target.Y + y };
                        }
                        if (delta < 36 && (along < span / 6 || along >= span * 5 / 6)) clear++;
                    }
            } while ((ink <= 30 || clear <= 100) && Environment.TickCount64 < deadline);
            Console.WriteLine($"Taskbar composition: native child={attached}, painted pixels={ink}, transparent pixels={clear}.");
            Require(ink > 30, "The layered window is blank: the ring and glyph never reached the compositor.");
            Require(clear > 100, "The unpainted strip background obscured the native taskbar pixels.");
            if (requireNative)
                Require(WindowFromPoint(painted) == new WindowInteropHelper(strip).Handle,
                    "A painted battery pixel does not receive mouse input.");
        }
        finally { strip.Close(); }
    }

    internal static void TopmostPreference() => CheckTopmostPreference(requireNative: false);

    private static void CheckTopmostPreference(bool requireNative)
    {
        using var fixture = new Fixture();
        var window = fixture.Window;
        var settings = MouseDock.App.Settings;
        Require(!settings.AlwaysOnTop && !window.Topmost, "A new profile requested persistent topmost.");
        window.Show();
        var handle = new WindowInteropHelper(window).Handle;
        var parent = GetParent(handle);
        Require(!requireNative || parent == FindWindow("Shell_TrayWnd", null),
            "The production taskbar window did not enter native mode.");
        settings.AlwaysOnTop = true;
        window.ApplyTopmostPreference();
        if (parent != IntPtr.Zero)
            Require(GetParent(handle) == parent && !window.Topmost && (GetWindowLong(handle, -20) & 8) == 0,
                "The global topmost preference pulled the battery strip out of its Explorer parent.");
        else
            Require(window.Topmost && GetParent(handle) == IntPtr.Zero && (GetWindowLong(handle, -20) & 8) != 0,
                "The floating fallback did not honor the global topmost preference.");
        settings.AlwaysOnTop = false;
        window.ApplyTopmostPreference();
        Require(!window.Topmost, "Disabling topmost retained the WPF override.");

        var overlay = new Window { Width = 180, Height = 100, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            overlay.Show();
            var foreground = new WindowInteropHelper(overlay).Handle;
            GetWindowRect(foreground, out var rect);
            var inside = new Rect(rect.Left + 35, rect.Top + 35, 20, 20);
            var outside = new Rect(rect.Right + 5, rect.Bottom + 5, 20, 20);
            Require(TaskbarAnchor.ForegroundCoversPlacement(foreground, handle, IntPtr.Zero, inside) &&
                !TaskbarAnchor.ForegroundCoversPlacement(foreground, handle, IntPtr.Zero, outside) &&
                !TaskbarAnchor.ForegroundCoversPlacement(foreground, handle, foreground, inside),
                "Foreground coverage did not distinguish the battery area from the shell.");
        }
        finally { overlay.Close(); }
    }

    internal static void ForegroundLayer()
    {
        var taskbar = new Window { Width = 180, Height = 100, Left = -1800, Top = 100,
            ShowActivated = false, ShowInTaskbar = false };
        var foreground = new Window { Width = 180, Height = 100, Left = -1800, Top = 100,
            ShowActivated = false, ShowInTaskbar = false };
        try
        {
            foreground.Show();
            taskbar.Show();
            var bar = new WindowInteropHelper(taskbar).Handle;
            var front = new WindowInteropHelper(foreground).Handle;
            GetWindowRect(front, out var rect);
            var placement = new Rect(rect.Left + 35, rect.Top + 35, 20, 20);
            const uint orderOnly = 0x0013; // SWP_NOACTIVATE | SWP_NOSIZE | SWP_NOMOVE
            Require(SetWindowPos(front, bar, 0, 0, 0, 0, orderOnly), "Could not place the foreground fixture behind the taskbar.");
            Require(!TaskbarAnchor.ForegroundCoversPlacement(front, IntPtr.Zero, bar, placement),
                "A foreground rectangle behind the taskbar must not hide its battery strip.");
            Require(SetWindowPos(bar, front, 0, 0, 0, 0, orderOnly), "Could not lower the taskbar fixture.");
            Require(TaskbarAnchor.ForegroundCoversPlacement(front, IntPtr.Zero, bar, placement),
                "A foreground window above the taskbar still covers the intersecting battery placement.");
        }
        finally { taskbar.Close(); foreground.Close(); }
    }

    internal static void RestoreTopmostOrder()
    {
        var window = new Window { Topmost = true, ShowActivated = false, ShowInTaskbar = false,
            Width = 80, Height = 40, Left = -2000, Top = 80 };
        window.Show();
        var handle = new WindowInteropHelper(window).Handle;
        var shell = new Window { Topmost = true, ShowActivated = false, ShowInTaskbar = false,
            Width = 100, Height = 40, Left = -2000, Top = 0 };
        try
        {
            shell.Show();
            var taskbar = new WindowInteropHelper(shell).Handle;

            bool TaskbarIsAbove()
            {
                for (var above = GetWindow(handle, 3); above != IntPtr.Zero; above = GetWindow(above, 3))
                    if (above == taskbar) return true;
                return false;
            }

            Require(SetWindowPos(handle, taskbar, 0, 0, 0, 0, 0x0213) && TaskbarIsAbove() &&
                (GetWindowLong(handle, -20) & 8) != 0,
                "The fixture did not put the still-topmost battery strip beneath the taskbar.");
            Require(TaskbarAnchor.EnsureOrder(window, false, true, new Rect(0, 0, 80, 40), taskbar) &&
                !TaskbarIsAbove() && (GetWindowLong(handle, -20) & 8) != 0,
                "The battery strip disappeared beneath the taskbar despite remaining topmost.");
        }
        finally { shell.Close(); window.Close(); }
    }

    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll", SetLastError = true)] private static extern bool BitBlt(IntPtr dest, int x, int y, int width, int height, IntPtr src, int sx, int sy, uint operation);

    private static System.Drawing.Bitmap Capture(Rect rect)
    {
        var bitmap = new System.Drawing.Bitmap(Math.Max(1, (int)rect.Width), Math.Max(1, (int)rect.Height));
        using var graphics = System.Drawing.Graphics.FromImage(bitmap);
        var desktop = GetDC(IntPtr.Zero);
        var dest = graphics.GetHdc();
        try
        {
            if (!BitBlt(dest, 0, 0, bitmap.Width, bitmap.Height, desktop, (int)rect.X, (int)rect.Y, 0x40CC0020))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }
        finally { graphics.ReleaseHdc(dest); ReleaseDC(IntPtr.Zero, desktop); }
        return bitmap;
    }

    internal static void HostLossRecovery()
    {
        using var fixture = new Fixture();
        var savedTaskbar = MouseDock.App.Taskbar;
        var create = typeof(MouseDock.App).GetMethod("CreateTaskbarWindow", BindingFlags.NonPublic | BindingFlags.Static);
        Require(create != null, "There is no taskbar host recovery factory.");
        var parent = new Window { Width = 300, Height = 70, Left = -1800, Top = 100,
            ShowInTaskbar = false, ShowActivated = false };
        TaskbarWindow? initial = null;
        try
        {
            parent.Show();
            initial = (TaskbarWindow)create!.Invoke(null, null)!;
            typeof(MouseDock.App).GetProperty("Taskbar")!.SetValue(null, initial);
            initial.Show();
            var timer = (DispatcherTimer)typeof(TaskbarWindow).GetField("_anchorTimer",
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(initial)!;
            timer.Stop();
            var anchor = typeof(AppSettings).Assembly.GetType("MouseDock.Services.TaskbarAnchor")!;
            Require((bool)anchor.GetMethod("Attach")!.Invoke(null,
                [initial, new WindowInteropHelper(parent).Handle])!, "Could not attach the fixture host.");
            parent.Close();
            Pump(300);
            Require(MouseDock.App.Taskbar != initial, "Losing the native parent permanently closed the battery surface.");
            var replacement = MouseDock.App.Taskbar;
            Require(replacement != null && replacement.IsVisible, "The replacement surface was not shown.");
            RequireTaskbarHost(replacement!);
            replacement!.Close();
            Pump(100);
            Require(MouseDock.App.Taskbar == replacement, "An ordinary close incorrectly recreated the surface.");
        }
        finally
        {
            initial?.Close();
            MouseDock.App.Taskbar?.Close();
            parent.Close();
            typeof(MouseDock.App).GetProperty("Taskbar")!.SetValue(null, savedTaskbar);
        }
    }

    internal static int RunHostFixture()
    {
        var app = new Application();
        var window = new Window { Width = 300, Height = 80, Left = -1800, Top = 80,
            ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
        window.Show();
        Console.WriteLine(new WindowInteropHelper(window).Handle.ToInt64());
        Console.Out.Flush();
        return app.Run();
    }

    internal static void CrossProcessHostLoss()
    {
        using var fixture = new Fixture();
        var savedTaskbar = MouseDock.App.Taskbar;
        var start = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden
        };
        if (System.IO.Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet")
            start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        start.ArgumentList.Add("--taskbar-host-fixture");
        using var host = System.Diagnostics.Process.Start(start)!;
        TaskbarWindow? initial = null;
        try
        {
            var ready = host.StandardOutput.ReadLineAsync();
            Require(ready.Wait(10000) && long.TryParse(ready.Result, out _), "The isolated native host did not start.");
            var parent = new IntPtr(long.Parse(ready.Result!));
            initial = (TaskbarWindow)typeof(MouseDock.App).GetMethod("CreateTaskbarWindow",
                BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null)!;
            typeof(MouseDock.App).GetProperty("Taskbar")!.SetValue(null, initial);
            initial.Show();
            var anchor = typeof(AppSettings).Assembly.GetType("MouseDock.Services.TaskbarAnchor")!;
            Require((bool)anchor.GetMethod("Attach")!.Invoke(null, [initial, parent])!, "Cross-process attachment failed.");
            host.Kill();
            Require(host.WaitForExit(5000), "The isolated host did not exit.");
            Pump(1200);
            var replacement = MouseDock.App.Taskbar;
            Require(replacement != null && replacement.IsVisible, "The taskbar surface was lost after host termination.");
            RequireTaskbarHost(replacement!);
            var refreshed = (Delegate?)typeof(BatteryService).GetField("Refreshed",
                BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(MouseDock.App.Battery);
            Require(refreshed == null || refreshed.GetInvocationList().All(handler => handler.Target != initial),
                "The lost child is still subscribed to battery refreshes.");
        }
        finally
        {
            if (!host.HasExited) { host.Kill(); host.WaitForExit(5000); }
            initial?.Close();
            MouseDock.App.Taskbar?.Close();
            typeof(MouseDock.App).GetProperty("Taskbar")!.SetValue(null, savedTaskbar);
        }
    }

    private static void RequireTaskbarHost(TaskbarWindow replacement)
    {
        var parent = GetParent(new WindowInteropHelper(replacement).Handle);
        Require(parent == FindWindow("Shell_TrayWnd", null) ||
            (Environment.OSVersion.Version.Build >= 22000 && parent == IntPtr.Zero),
            "The recovered surface did not reconnect to the available taskbar.");
        Require(replacement.Opacity == 1 && replacement.IsHitTestVisible,
            "The recovered taskbar surface must be visible and interactive.");
    }

    internal static void ShellFullscreen()
    {
        var monitor = new Rect(0, 0, 2560, 1440);
        bool Evaluate(string windowClass, string process) =>
            TaskbarPlacement.IsFullscreen(monitor, monitor, false, windowClass, process);
        Require(!Evaluate("Windows.UI.Core.CoreWindow", "StartMenuExperienceHost"), "Start was treated as a game.");
        Require(!Evaluate("Windows.UI.Core.CoreWindow", "SearchHost"), "Search was treated as a game.");
        Require(!Evaluate("XamlExplorerHostIslandWindow", "explorer"), "A shell overlay was treated as a game.");
        Require(!Evaluate("Windows.UI.Core.CoreWindow", "ShellExperienceHost") &&
            !Evaluate("Windows.UI.Core.CoreWindow", "ShellHost"), "Quick Settings was treated as a game.");
        Require(Evaluate("Windows.UI.Core.CoreWindow", "FullscreenGame"), "A fullscreen UWP app was excluded.");
        Require(Evaluate("CabinetWClass", "explorer"), "A fullscreen file browser is not a shell overlay.");
    }

    internal static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => frame.Continue = false;
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly AppSettings _settings = MouseDock.App.Settings;
        private readonly BatteryService? _battery = MouseDock.App.Battery;
        private readonly BatteryService _testBattery;
        internal TaskbarWindow Window { get; }
        internal Fixture()
        {
            var settings = new AppSettings { Provider = "json", JsonPath = "missing-embedded-fixture.json",
                TaskbarFollowIcons = false };
            _testBattery = new BatteryService(settings);
            typeof(MouseDock.App).GetProperty("Settings")!.SetValue(null, settings);
            typeof(MouseDock.App).GetProperty("Battery")!.SetValue(null, _testBattery);
            var device = new DeviceInfo { Id = "embedded", Name = "Embedded mouse", Level = 66 };
            _testBattery.Devices.Add(device);
            _testBattery.VisibleDevices.Add(device);
            Window = new TaskbarWindow();
        }
        public void Dispose()
        {
            Window.Close();
            _testBattery.Dispose();
            typeof(MouseDock.App).GetProperty("Settings")!.SetValue(null, _settings);
            typeof(MouseDock.App).GetProperty("Battery")!.SetValue(null, _battery);
        }
    }
}

