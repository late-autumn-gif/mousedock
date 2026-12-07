using System.Reflection;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MouseDock.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Views;

internal static class VisualAuditChecks
{
    internal static void BackgroundRecovery(string surface)
    {
        using var fixture = new Fixture();
        string valid = FindAsset("src/MouseDock/Assets/app.png");
        string corrupt = Path.GetTempFileName();
        File.WriteAllText(corrupt, "not an image");
        Window? window = null;
        try
        {
            fixture.Settings.DockBackground = corrupt;
            fixture.Settings.MiniBackground = corrupt;
            window = surface == "dock" ? new DockWindow() : new MiniWindow();
            var apply = window.GetType().GetMethod("ApplyBackground")!;
            var root = (Border)window.FindName("Root");
            bool HasImage() => root.Background is ImageBrush { ImageSource: BitmapSource };
            apply.Invoke(window, [corrupt]);
            Require(root.Background is LinearGradientBrush, "A corrupt saved background must fall back to the theme.");
            apply.Invoke(window, [valid]);
            Require(HasImage(), "A valid image must still load.");
            apply.Invoke(window, [corrupt]);
            Require(root.Background is LinearGradientBrush, "A corrupt replacement must clear the old image.");
            window.GetType().GetMethod("ApplyTheme")!.Invoke(window, [ThemePreset.Presets[1], false]);
            Require(((LinearGradientBrush)root.Background).GradientStops[0].Color == ThemePreset.Presets[1].BgTop,
                "The fallback background must still follow theme changes.");
            apply.Invoke(window, [valid]);
            Require(HasImage(), "The window must recover when a valid background is chosen.");
            apply.Invoke(window, [""]);
            Require(root.Background is LinearGradientBrush, "Clearing a recovered image must restore the theme.");
        }
        finally
        {
            window?.Close();
            File.Delete(corrupt);
        }
    }

    internal static void PhotoRecovery()
    {
        using var fixture = new Fixture();
        string valid = FindAsset("src/MouseDock/Assets/app.png");
        string corrupt = Path.GetTempFileName();
        File.WriteAllText(corrupt, "not an image");
        SetApp("DefaultPhotoAsset", null);
        var icon = new IconWindow();
        try
        {
            var brush = (ImageBrush)icon.FindName("PhotoBrush");
            fixture.Settings.IconBackground = corrupt;
            icon.LoadPhoto();
            Require(brush.ImageSource == null, "A corrupt saved photo must leave an empty photo surface.");
            fixture.Settings.IconBackground = valid;
            icon.LoadPhoto();
            Require(brush.ImageSource is BitmapSource, "A valid photo must load after a corrupt saved photo.");
            fixture.Settings.IconBackground = corrupt;
            icon.LoadPhoto();
            Require(brush.ImageSource == null, "A corrupt replacement must not retain the previous photo.");
            fixture.Settings.IconBackground = valid;
            icon.LoadPhoto();
            Require(brush.ImageSource is BitmapSource, "Photo loading must recover after a failed replacement.");
            fixture.Settings.IconBackground = "";
            icon.LoadPhoto();
            Require(brush.ImageSource == null, "Clearing the photo must remove the image.");
        }
        finally
        {
            icon.Close();
            File.Delete(corrupt);
        }
    }

    internal static void IconOpacity()
    {
        using var fixture = new Fixture();
        fixture.Settings.IconMode = "tile";
        fixture.Settings.Opacity = 0.93;
        var icon = new IconWindow { Left = -2000, Top = -2000, ShowActivated = false };
        SetApp("Icon", icon);
        try
        {
            MouseDock.App.ApplyOpacity();
            icon.Show();
            Pump(TimeSpan.FromMilliseconds(350));
            Require(Math.Abs(icon.Opacity - 0.93) < 0.001,
                $"The loaded icon ignored the configured opacity: {icon.Opacity}.");
            fixture.Settings.Opacity = 0.9;
            MouseDock.App.ApplyOpacity();
            Pump(TimeSpan.FromMilliseconds(50));
            Require(Math.Abs(icon.Opacity - 0.9) < 0.001, "A live opacity change was masked by the entrance animation.");
            fixture.Settings.Opacity = 0.4;
            MouseDock.App.ApplyOpacity();
            Require(Math.Abs(icon.Opacity - 0.85) < 0.001, "The icon's existing minimum opacity must be preserved.");
        }
        finally { icon.Close(); }
    }

    internal static void DockLiveWarning()
    {
        using var fixture = new Fixture();
        var device = new DeviceInfo { Name = "Visual audit", Level = 50 };
        fixture.Battery.Devices.Add(device);
        RefreshVisible(fixture.Battery);
        var dock = OpenDock();
        try
        {
            dock.ApplyTheme(ThemePreset.Presets[1], false);
            Require(PercentColors(dock).Single() == ((SolidColorBrush)dock.Foreground).Color, "Normal values must use the selected theme.");
            device.Level = 20;
            dock.UpdateLayout();
            Require(PercentColors(dock).Single() == ((SolidColorBrush)dock.Readability.LowBattery).Color,
                "The percentage must turn red immediately when a live reading reaches the warning threshold.");
            device.Level = 21;
            dock.UpdateLayout();
            Require(PercentColors(dock).Single() == ((SolidColorBrush)dock.Foreground).Color, "A recovered reading must restore the theme text color.");
            device.Level = -1;
            dock.UpdateLayout();
            Require(PercentColors(dock).Single() == ((SolidColorBrush)dock.Foreground).Color, "Unknown readings must not appear as low battery.");
            fixture.Battery.Devices.Add(new DeviceInfo { Name = "New device", Level = 10 });
            RefreshVisible(fixture.Battery);
            dock.RefreshDevices();
            dock.UpdateLayout();
            Require(PercentColors(dock).Last() == ((SolidColorBrush)dock.Readability.LowBattery).Color, "Newly discovered low battery rows must receive warning color.");
        }
        finally { dock.Close(); }
    }

    internal static void DockWarningThreshold()
    {
        using var fixture = new Fixture();
        fixture.Settings.LowBatteryWarn = 30;
        fixture.Battery.Devices.Add(new DeviceInfo { Name = "Threshold audit", Level = 25 });
        RefreshVisible(fixture.Battery);
        var dock = OpenDock();
        try
        {
            dock.ApplyTheme(ThemePreset.Presets[0], false);
            Require(PercentColors(dock).Single() == ((SolidColorBrush)dock.Readability.LowBattery).Color, "The dock ignored the configured 30% threshold.");
            fixture.Settings.LowBatteryWarn = 10;
            dock.ApplyTheme(ThemePreset.Presets[0], false);
            Require(PercentColors(dock).Single() == ((SolidColorBrush)dock.Foreground).Color, "Changing the threshold must restore normal text color.");
            fixture.Settings.LowBatteryWarn = 25;
            dock.ApplyTheme(ThemePreset.Presets[1], false);
            Require(PercentColors(dock).Single() == ((SolidColorBrush)dock.Readability.LowBattery).Color, "The warning boundary must be inclusive and survive theme changes.");
        }
        finally { dock.Close(); }
    }

    internal static void DockContrast()
    {
        using var fixture = new Fixture();
        fixture.Settings.LowBatteryColor = "#FFEEEE";
        fixture.Settings.ChargingColor = "#EEEEFF";
        var headset = new DeviceInfo { Kind = DeviceKind.Headset, Name = "Air Plus Pro3", Level = 65 };
        var mouse = new DeviceInfo { Kind = DeviceKind.Mouse, Name = "无线鼠标", Level = 12 };
        var standby = new DeviceInfo { Kind = DeviceKind.Keyboard, Name = "待机键盘", Level = 22, Connected = false };
        fixture.Battery.VisibleDevices.Add(headset);
        fixture.Battery.VisibleDevices.Add(mouse);
        fixture.Battery.VisibleDevices.Add(standby);
        var dock = OpenDock();
        try
        {
            var root = (Border)dock.Content;
            var track = Visuals(root).OfType<MouseDock.Controls.FluidSelectionGrid>().Single(grid => grid.DragFromTrack && grid.IsVisible);
            var selected = track.Children.OfType<Button>().Last();
            DockWindow.SelectAudioDirection(track, selected);
            DockWindow.ShowAudioSelection(track, new(new([], null), new([new("mic", headset.Name)], "mic")));
            dock.ApplyBackground("");
            dock.ApplyBackgroundOpacity(.4);
            Pump(TimeSpan.FromMilliseconds(300));

            var pixels = new byte[192 * 140 * 4];
            Color[] samples = [Colors.Black, Colors.White, Colors.Yellow, Colors.Blue, Colors.Magenta, Colors.Lime];
            for (int y = 0; y < 140; y++)
            for (int x = 0; x < 192; x++)
            {
                var pixel = samples[(x / 24 + y / 20 * 5) % samples.Length];
                int offset = (y * 192 + x) * 4;
                pixels[offset] = pixel.B;
                pixels[offset + 1] = pixel.G;
                pixels[offset + 2] = pixel.R;
                pixels[offset + 3] = 255;
            }

            var image = BitmapSource.Create(192, 140, 96, 96, PixelFormats.Bgra32, null, pixels, 192 * 4);
            image.Freeze();
            foreach (bool light in new[] { false, true })
            {
                var theme = ThemePreset.ById(light ? "cloud" : "dusk").Clone();
                theme.Surface = light ? Colors.Black : Colors.White;
                theme.Accent = light ? Colors.White : Colors.Black;
                theme.Text = light ? Colors.Black : Colors.White;
                theme.TextDim = theme.Text;
                dock.ApplyTheme(theme, false);
                var ink = dock.Readability;
                var trackColor = ColorOf(ink.AudioTrack);
                var thumb = ColorOf(ink.AudioThumb);
                Require(trackColor.A == 255 && thumb.A == 255 &&
                    ColorContrast.Ratio(trackColor, thumb) >= 3 &&
                    ColorContrast.Ratio(ColorOf(selected.Foreground), trackColor) >= 4.5 &&
                    ColorContrast.Ratio(ColorOf(selected.Foreground), thumb) >= 4.5,
                    "Slider labels or the selected thumb lost contrast against the adjacent fill.");

                Require(ink.GlyphEdge is GlyphOutlineEffect, "The contrast effect must stay on the glyph.");
                var edge = ((GlyphOutlineEffect)ink.GlyphEdge).OutlineColor;
                foreach (Brush text in new[] { dock.Foreground, ((TextBlock)dock.FindName("FooterText")).Foreground,
                    ink.LowBattery, ink.Charging })
                    Require(ColorContrast.Ratio(ColorOf(text), edge) >= 4.5,
                        "Card text must contrast with its own glyph edge.");
                var playing = DockWindow.AudioStatusFor(track)!;
                Require(playing.Effect is GlyphOutlineEffect && ((TextBlock)dock.FindName("FooterText")).Effect is GlyphOutlineEffect,
                    "Playback and footer text must render with the glyph effect.");

                var oldOpacity = root.Background.Opacity;
                PictureBackground.SetWallpaper(root, image);
                Require(root.Background is DrawingBrush && Math.Abs(root.Background.Opacity - .4) < .001 &&
                    oldOpacity == .4 && dock.Opacity == 1 && root.Opacity == 1,
                    "Window opacity must affect the wallpaper instead of the controls.");
                Require(Visuals(root).OfType<TextBlock>().Where(text => text.Name == "Pct").All(text => text.Opacity == 1) &&
                    Visuals(root).OfType<Border>().Where(border => border.Name == "Row").All(border => border.Opacity == 1),
                    "Battery and device text must stay opaque in standby.");
                dock.UpdateLayout();
                var bitmap = RenderCard();
                var content = (Grid)root.Child;
                content.Opacity = 0;
                var wallpaperOnly = RenderCard();
                content.Opacity = 1;

                RenderTargetBitmap RenderCard()
                {
                    var rendered = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth),
                        (int)Math.Ceiling(root.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                    var visual = new DrawingVisual();
                    using (var drawing = visual.RenderOpen())
                    {
                        var bounds = new Rect(root.RenderSize);
                        drawing.DrawRectangle(light ? Brushes.Black : Brushes.White, null, bounds);
                        drawing.DrawRectangle(new VisualBrush(root)
                        {
                            ViewboxUnits = BrushMappingMode.Absolute,
                            Viewbox = bounds,
                            Stretch = Stretch.Fill
                        }, null, bounds);
                    }
                    rendered.Render(visual);
                    return rendered;
                }
                Directory.CreateDirectory("artifacts");
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(bitmap));
                using var output = File.Create($"artifacts/dock-wallpaper-contrast-{(light ? "light" : "dark")}.png");
                png.Save(output);
                var active = track.DisplayedThumb;
                Require(!active.IsEmpty, "The slider did not render a selected thumb.");
                var thumbPoint = track.TranslatePoint(new Point(active.Left + 8, active.Top + active.Height / 2), root);
                var trackPoint = track.TranslatePoint(new Point(8, track.ActualHeight / 2), root);
                Require(ColorContrast.Ratio(ReadPixel(bitmap, thumbPoint), ReadPixel(bitmap, trackPoint)) >= 3,
                    $"Rendered slider thumb {ReadPixel(bitmap, thumbPoint)} at {thumbPoint} and track {ReadPixel(bitmap, trackPoint)} at {trackPoint} must still be distinct, Fill={track.Fill}, Size={root.RenderSize}.");
                var headsetRow = Visuals(root).OfType<Border>().Single(item => item.Name == "Row" && item.DataContext == headset);
                Require(headsetRow.Background == Brushes.Transparent && playing.Parent is Border { Background: null },
                    "Device rows and playback status must not cover the wallpaper.");
                var title = Visuals(root).OfType<TextBlock>().Single(text => text.Text == "MouseDock");
                var footer = (TextBlock)dock.FindName("FooterText");
                var clearPoints = new[]
                {
                    title.TranslatePoint(new Point(title.ActualWidth + 16, title.ActualHeight / 2), root),
                    headsetRow.TranslatePoint(new Point(5, headsetRow.ActualHeight / 2), root),
                    footer.TranslatePoint(new Point(footer.ActualWidth - 20, footer.ActualHeight / 2), root)
                };
                foreach (var point in clearPoints)
                {
                    var actual = ReadPixel(bitmap, point);
                    var expected = ReadPixel(wallpaperOnly, point);
                    Require(Math.Abs(actual.R - expected.R) <= 2 && Math.Abs(actual.G - expected.G) <= 2 &&
                        Math.Abs(actual.B - expected.B) <= 2, $"Wallpaper pixel at {point} was covered: {actual} vs {expected}.");
                }
            }
        }
        finally { dock.Close(); }

        static Color ColorOf(Brush brush) => ((SolidColorBrush)brush).Color;
        static Color ReadPixel(BitmapSource bitmap, Point point)
        {
            byte[] pixel = new byte[4];
            bitmap.CopyPixels(new Int32Rect((int)point.X, (int)point.Y, 1, 1), pixel, 4, 0);
            return Color.FromRgb(pixel[2], pixel[1], pixel[0]);
        }

        static IEnumerable<DependencyObject> Visuals(DependencyObject node)
        {
            yield return node;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                foreach (var child in Visuals(VisualTreeHelper.GetChild(node, i))) yield return child;
        }
    }

    private static DockWindow OpenDock()
    {
        var dock = new DockWindow { Left = -2000, Top = -2000, ShowActivated = false };
        dock.Show();
        dock.UpdateLayout();
        return dock;
    }

    private static IEnumerable<Color> PercentColors(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is TextBlock { Name: "Pct", Foreground: SolidColorBrush brush }) yield return brush.Color;
            foreach (var color in PercentColors(child)) yield return color;
        }
    }

    private static void Pump(TimeSpan duration)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = duration };
        timer.Tick += (_, _) => frame.Continue = false;
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
    }

    private static void SetApp(string property, object? value) =>
        typeof(MouseDock.App).GetProperty(property)!.SetValue(null, value);


    private static void RefreshVisible(BatteryService battery) =>
        typeof(BatteryService).GetMethod("RefreshVisible", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(battery, null);
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly Dictionary<string, object?> _original = new();
        internal AppSettings Settings { get; } = new() { Provider = "json", JsonPath = "missing-visual-audit.json" };
        internal BatteryService Battery { get; }

        internal Fixture()
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            foreach (string property in new[] { "Settings", "Battery", "Dock", "Mini", "Icon", "DefaultPhotoAsset" })
                _original[property] = typeof(MouseDock.App).GetProperty(property)!.GetValue(null);
            Battery = new BatteryService(Settings);
            var frame = new DispatcherFrame();
            EventHandler refreshed = (_, _) => frame.Continue = false;
            Battery.Refreshed += refreshed;
            var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            timeout.Tick += (_, _) => frame.Continue = false;
            timeout.Start();
            Dispatcher.PushFrame(frame);
            timeout.Stop();
            Battery.Refreshed -= refreshed;
            SetApp("Battery", Battery);
            SetApp("Settings", Settings);
            SetApp("Dock", null);
            SetApp("Mini", null);
            SetApp("Icon", null);
        }

        public void Dispose()
        {
            Battery.Dispose();
            foreach (var (property, value) in _original) SetApp(property, value);
        }
    }

    /// <summary>Tests can run from the repo root or from bin; walk up until the asset is found.</summary>
    private static string FindAsset(string relative)
    {
        string direct = Path.GetFullPath(relative);
        if (File.Exists(direct)) return direct;
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, relative.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(candidate)) return candidate;
        }
        return direct;
    }
}

