using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Views;
using App = MouseDock.App;
using Forms = System.Windows.Forms;

internal static class ReferenceThemeChecks
{
    internal static void Themes()
    {
        var expected = new[] {
            ("reference-mint", "#141719", "#a6f5bf", "#f6f7f7", "#53b89e"),
            ("pine", "#111916", "#accbb3", "#edf1ec", "#52785d"),
            ("ocean", "#101c20", "#7bc9d3", "#e9f4f5", "#247783"),
            ("rose", "#21191d", "#e4afc8", "#f8eef2", "#a14f76"),
            ("plum", "#1b1720", "#cdb0dd", "#f2edf5", "#86519f"),
            ("amber", "#201912", "#f1b77e", "#f7efe6", "#a15e24")
        };
        foreach (var (id, darkBg, darkAccent, lightBg, lightAccent) in expected)
        {
            Require(ThemePreset.Presets.Any(p => p.Id == id), $"Reference theme {id} is missing.");
            foreach (bool light in new[] { false, true })
            {
                var theme = ReferenceThemes.Resolve(id, light ? "light" : "dark");
                Require(theme.IsLight == light && theme.BgTop == ThemePreset.C(light ? lightBg : darkBg) &&
                    theme.Accent == ThemePreset.C(light ? lightAccent : darkAccent), $"{id} lost its reference palette.");
                Require(theme.Text != theme.BgTop && theme.TextDim != theme.Surface, "Theme text became invisible.");
            }
        }
        var legacy = JsonSerializer.Deserialize<AppSettings>("""{"ThemeId":"amber","ThemeMode":"light"}""")!;
        Require(!Palette.ResolveTheme(legacy).IsLight, "Old brightness override changed the chosen preset.");
        Require(ThemePreset.ById("mint").Accent == ThemePreset.C("#7FE7C4"), "Legacy mint changed.");
        Require(ReferenceThemes.Resolve("amber", "light").TextDim == ThemePreset.C("#503F30"),
            "Amber secondary text differs from the original light palette.");
        Require(ThemePreset.ById("cloud").IsLight && ThemePreset.ById("missing").Id == "dusk", "Legacy theme fallback changed.");
    }

    internal static void Preferences()
    {
        var settings = JsonSerializer.Deserialize<AppSettings>(
            """{"ThemeMode":"light","BackgroundZoom":2.25,"BackgroundPositionX":0.2,"BackgroundPositionY":0.8,"BackgroundDepth":0.65,"SelectedDeviceIds":["r98"],"DockBackground":"own.png"}""")!;
        var options = new JsonSerializerOptions
        { NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals };
        using var clone = JsonDocument.Parse(JsonSerializer.Serialize(settings.Clone(), options));
        foreach (var pair in new[] { ("BackgroundZoom", 2.25), ("BackgroundPositionX", .2), ("BackgroundPositionY", .8), ("BackgroundDepth", .65) })
            Require(clone.RootElement.TryGetProperty(pair.Item1, out var value) && value.GetDouble() == pair.Item2,
                $"Clone or serialization lost {pair.Item1}.");
        Require(settings.Clone().SelectedDeviceIds.SequenceEqual(new[] { "r98" }) &&
            settings.Clone().DockBackground == "own.png",
            "Appearance cloning altered existing preferences.");
    }

    internal static void AppearanceMode()
    {
        foreach (var preset in ThemePreset.Presets)
        {
            var light = Palette.ResolvePreset(preset.Id, "light");
            var dark = Palette.ResolvePreset(preset.Id, "dark");
            Require(light.IsLight && !dark.IsLight && light.Id == preset.Id && dark.Id == preset.Id &&
                light.BgTop != dark.BgTop, $"The {preset.Id} day/night variants are not distinct.");
            var night = Palette.ResolveTheme(new AppSettings { ThemeId = preset.Id, AppearanceMode = "dark" });
            var day = Palette.ResolveTheme(new AppSettings { ThemeId = preset.Id, AppearanceMode = "light" });
            var defaultTheme = Palette.ResolveTheme(new AppSettings { ThemeId = preset.Id, AppearanceMode = "theme" });
            foreach (var (mode, variant) in new[] { ("light", light), ("dark", dark) })
            {
                var mixed = new AppSettings { ThemeId = preset.Id, AppearanceMode = mode, MixAppearanceWithTheme = true };
                var resolved = Palette.ResolveTheme(mixed);
                if (!resolved.IsLight)
                {
                    Require(resolved.BgTop != Palette.NightBackground && resolved.Surface != Palette.NightSurface &&
                        new[] { resolved.BgTop, resolved.BgBottom, resolved.Surface, resolved.Hover }.All(background =>
                            new[] { resolved.Text, resolved.TextDim, resolved.Accent, resolved.Accent2, resolved.Low }
                                .All(color => ColorContrast.Ratio(color, background) >= 4.5)),
                        $"The {preset.Id} theme inherited monochrome night or lost text contrast.");
                    Require(ColorContrast.Ratio(resolved.Accent, resolved.Hover) >= 4.5 &&
                        ColorContrast.Ratio(resolved.Accent2, resolved.Hover) >= 4.5 &&
                        ColorContrast.Ratio(resolved.TextDim, resolved.Hover) >= 4.5 &&
                        resolved.BgTop.R < resolved.Surface.R && resolved.Surface.R < resolved.Hover.R,
                        $"The {preset.Id} dark palette lost surface hierarchy or raised-surface contrast.");
                }
                Require(resolved.IsLight == variant.IsLight && resolved.BgTop == variant.BgTop &&
                    resolved.Surface == variant.Surface && Palette.InterfaceAccent(resolved, mixed) == variant.Accent,
                    $"The {preset.Id} mixed mode lost its {mode} variant.");
                Require(new[] { resolved.BgTop, resolved.BgBottom, resolved.Surface }.All(surface =>
                    ColorContrast.Ratio(resolved.Text, surface) >= 4.5 && ColorContrast.Ratio(resolved.TextDim, surface) >= 4.5),
                    $"The {preset.Id} mixed mode has low contrast on {mode} surfaces.");
            }
            Require(night.BgTop == ThemePreset.C("#101010") && night.BgBottom == ThemePreset.C("#101010") && night.Surface == ThemePreset.C("#1B1B1B") &&
                night.Accent == dark.Accent && day.BgTop == Colors.White && day.BgBottom == Colors.White &&
                day.Surface == ThemePreset.C("#F3F3F3") &&
                defaultTheme.BgTop == Palette.ResolvePreset(preset.Id, "theme").BgTop,
                $"The {preset.Id} day/night backgrounds did not remain independent of the theme default.");
        }
        var custom = new AppSettings { ThemeId = "pine", ThemeColors = new() { ["background"] = "#273B52", ["surface"] = "#203050" } };
        Require(Palette.ResolveTheme(custom).BgTop == ThemePreset.C("#273B52"), "Default mode ignored a saved background.");
        custom.AppearanceMode = "light";
        Require(Palette.ResolveTheme(custom).BgTop == Colors.White, "A saved theme background replaced pure daytime white.");
        custom.AppearanceMode = "dark";
        Require(Palette.ResolveTheme(custom).BgTop == ThemePreset.C("#101010"), "A saved theme background replaced the nighttime charcoal.");
        Require(Palette.ResolveTheme(custom).Surface == ThemePreset.C("#1B1B1B"), "A saved theme surface tinted explicit night mode.");
        using var fixture = new AppearanceFixture();
        fixture.Settings.ThemeId = "amber";
        fixture.Settings.ThemeColors["accent"] = "#289A88";
        fixture.Set("Theme", Palette.ResolveTheme(fixture.Settings));
        var window = new SettingsWindow { ShowActivated = false, ShowInTaskbar = false };
        fixture.Set("SettingsView", window);
        window.Show();
        window.SelectSection("appearance");
        var modes = ((Panel)window.FindName("ThemeModeChoices")).Children.OfType<RadioButton>().ToArray();
        RadioButton Choice(string mode) => modes.Single(choice => Equals(choice.Tag, mode));
        Require(Choice("theme").IsChecked == true && !App.Theme.IsLight, "Existing settings lost the preset default.");
        Choice("light").IsChecked = true;
        Require(App.Theme.IsLight && SettingsStore.Load().Clone().AppearanceMode == "light",
            "Settings did not apply or save daytime mode.");
        Capture("day");
        var wpf = App.CreateQuickMenu(window).Items.OfType<MenuItem>().Single(item => Equals(item.Header, "外观模式"));
        var darkMenu = wpf.Items.OfType<MenuItem>().ToArray();
        Require(darkMenu[0].IsChecked, "The context menu did not reflect the settings selection.");
        darkMenu[1].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Require(!App.Theme.IsLight && App.Theme.BgTop == ThemePreset.C("#101010") && App.Theme.BgBottom == ThemePreset.C("#101010") &&
            Choice("dark").IsChecked == true &&
            SettingsStore.Load().AppearanceMode == "dark", "The context menu did not update Settings.");
        Capture("night");

        using var tray = (Forms.ContextMenuStrip)typeof(App).GetMethod("CreateTrayMenu", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, [null])!;
        var trayMode = tray.Items.OfType<Forms.ToolStripMenuItem>().Single(item => item.Text == "外观模式");
        ((Forms.ToolStripMenuItem)trayMode.DropDownItems[0]).PerformClick();
        var saved = SettingsStore.Load();
        Require(App.Theme.IsLight && Choice("light").IsChecked == true && saved.ThemeId == "amber" &&
            saved.AppearanceMode == "light" && saved.ThemeColors["accent"] == "#289A88",
            "The tray selection lost the current preset or custom colors.");

        var single = (RadioButton)window.FindName("AppearanceSingle");
        var mixedControl = (RadioButton)window.FindName("AppearanceMixed");
        Require(single.IsChecked == true, "Legacy preferences must start with the existing monochrome modes.");
        mixedControl.IsChecked = true;
        Require(App.Theme.BgTop == Palette.ResolvePreset("amber", "light").BgTop &&
            SettingsStore.Load().Clone().MixAppearanceWithTheme && Choice("light").IsChecked == true,
            "Mixing while in daytime did not retain the daytime choice and persist.");
        Capture("mixed-day");
        Choice("dark").IsChecked = true;
        Require(App.Theme.BgTop == Palette.ResolvePreset("amber", "dark").BgTop &&
            mixedControl.IsChecked == true && !App.Theme.IsLight, "Mixed nights did not keep the thematic dark palette.");
        Capture("mixed-night");
        Choice("theme").IsChecked = true;
        Require(App.Theme.BgTop == Palette.ResolvePreset("amber", "theme").BgTop &&
            mixedControl.IsChecked == true, "Default did not retain the theme's native palette.");
        Choice("dark").IsChecked = true;
        single.IsChecked = true;
        Require(App.Theme.BgTop == ThemePreset.C("#101010") && !SettingsStore.Load().MixAppearanceWithTheme &&
            Choice("dark").IsChecked == true, "Returning to monochrome did not keep the nighttime choice.");

        if (Environment.GetEnvironmentVariable("MOUSEDOCK_GLASS_PREVIEW") == "1")
        {
            var root = (FrameworkElement)window.Content;
            var switches = (FrameworkElement)window.FindName("AppearanceSwitches");
            int frame = 0;
            void Record(int count, string? still = null)
            {
                for (int step = 0; step < count; step++)
                {
                    TaskbarEmbeddingChecks.Pump(42);
                    var origin = switches.TranslatePoint(new Point(), root);
                    var bounds = new Int32Rect((int)origin.X - 10, 0,
                        (int)Math.Ceiling(switches.ActualWidth) + 20, (int)Math.Ceiling(origin.Y + switches.ActualHeight + 10));
                    var visual = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth), bounds.Height, 96, 96, PixelFormats.Pbgra32);
                    visual.Render(root);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(new CroppedBitmap(visual, bounds)));
                    using var output = File.Create($"artifacts/glass-switches-{frame++:000}.png");
                    encoder.Save(output);
                    if (step == count - 1 && still != null)
                    {
                        using var image = File.Create($"artifacts/glass-switches-{still}.png");
                        var snapshot = new PngBitmapEncoder();
                        snapshot.Frames.Add(BitmapFrame.Create(new CroppedBitmap(visual, bounds)));
                        snapshot.Save(image);
                    }
                }
            }

            fixture.Settings.ThemeColors.Remove("accent");
            App.RefreshTheme();
            mixedControl.IsChecked = true;
            Choice("light").IsChecked = true;
            Record(16, "day");
            Choice("theme").IsChecked = true;
            Record(14, "default");
            Choice("dark").IsChecked = true;
            Record(16, "night");
            single.IsChecked = true;
            Record(13, "single-amber");
            var themeList = (ListBox)window.FindName("ThemeList");
            themeList.SelectedItem = themeList.Items.OfType<SettingsWindow.ThemeRow>().Single(row => row.Id == "ocean");
            Record(13, "single-ocean");
            themeList.SelectedItem = themeList.Items.OfType<SettingsWindow.ThemeRow>().Single(row => row.Id == "amber");
            mixedControl.IsChecked = true;
            Record(13, "mixed");
            Choice("light").IsChecked = true;
            Record(13);
        }

        void Capture(string mode)
        {
            TaskbarEmbeddingChecks.Pump(440);
            var root = (FrameworkElement)window.Content;
            var bitmap = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(root);
            Directory.CreateDirectory("artifacts");
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var output = File.Create($"artifacts/appearance-{mode}.png");
            encoder.Save(output);
        }
    }

    internal static void Crop()
    {
        var crop = ProductionType("MouseDock.Services.PictureBackground").GetMethod("Crop")!;
        Rect Calculate(Size source, Size target, double zoom, double x, double y) =>
            (Rect)crop.Invoke(null, [source, target, zoom, x, y])!;
        var left = Calculate(new Size(400, 200), new Size(100, 100), 1, 0, .5);
        var right = Calculate(new Size(400, 200), new Size(100, 100), 1, 1, .5);
        Require(left == new Rect(0, 0, .5, 1) && right == new Rect(.5, 0, .5, 1),
            "Landscape cropping stretched or ignored its position.");
        var portrait = Calculate(new Size(200, 400), new Size(100, 100), 2, .5, 1);
        Require(portrait == new Rect(.25, .75, .5, .25), "Portrait zoom/crop is incorrect.");
        foreach (double invalid in new[] { double.NaN, double.PositiveInfinity, -100d, 100d })
        {
            var bounds = Calculate(new Size(400, 200), new Size(320, 700), invalid, invalid, invalid);
            Require(!bounds.IsEmpty && new Rect(0, 0, 1, 1).Contains(bounds), "Invalid persisted crop escaped the image.");
        }
    }

    private static BitmapSource TestPicture() =>
        BitmapSource.Create(4, 2, 96, 96, PixelFormats.Bgr32, null,
            Enumerable.Repeat(new byte[] { 0, 0, 255, 0 }, 8).SelectMany(p => p).ToArray(), 16);

    private static string ImportPicture(BitmapSource image)
    {
        string directory = Path.GetFullPath("artifacts/reference-theme-checks");
        Directory.CreateDirectory(directory);
        string source = Path.Combine(directory, "input-" + Guid.NewGuid().ToString("N") + ".png");
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using (var file = File.Open(source, FileMode.CreateNew, FileAccess.Write)) encoder.Save(file);
        var imported = PictureBackground.Import(source, directory);
        Require(File.Exists(imported) && imported != source, "Picture import did not retain an independent local copy.");
        File.Delete(source);
        return imported;
    }

    internal static void Background()
    {
        var type = ProductionType("MouseDock.Services.PictureBackground");
        var image = TestPicture();
        var theme = ThemePreset.ById("dusk");
        var settings = JsonSerializer.Deserialize<AppSettings>("""{"BackgroundDepth":0}""")!;
        Brush Create(AppSettings s) => (Brush)type.GetMethod("Create")!.Invoke(null, [image, new Size(40, 40), s, theme])!;
        var plain = Pixel(Create(settings));
        typeof(AppSettings).GetProperty("BackgroundDepth")!.SetValue(settings, .8);
        var tinted = Pixel(Create(settings));
        Require(plain.R > 250 && plain.G < 3 && tinted.R < plain.R - 100, "Background depth was not applied.");
        Require(plain.A == 255 && tinted.A == 255, "Picture background left transparent gaps.");

        string imported = ImportPicture(image);
        Require(Palette.Load(imported) != null, "Imported picture still depends on its original path.");
        var editorType = ProductionType("MouseDock.Views.BackgroundEditorWindow");
        var original = new AppSettings { CustomBackground = imported };
        var editor = (Window)Activator.CreateInstance(editorType, [original])!;
        var draft = (AppSettings)editorType.GetProperty("Draft")!.GetValue(editor)!;
        typeof(AppSettings).GetProperty("BackgroundZoom")!.SetValue(draft, 3d);
        editor.Close();
        Require((double)typeof(AppSettings).GetProperty("BackgroundZoom")!.GetValue(original)! == 1,
            "Closing the editor changed saved settings.");
    }

    internal static void Surfaces()
    {
        string[] names = ["Settings", "Theme", "Battery", "Dock", "Mini", "Icon", "Taskbar", "Edge", "SettingsView"];
        var properties = names.Select(n => typeof(MouseDock.App).GetProperty(n)!).ToArray();
        var previous = properties.Select(p => p.GetValue(null)).ToArray();
        var directory = typeof(SettingsStore).GetProperty("TestDirectory", BindingFlags.Static | BindingFlags.NonPublic)!;
        var oldDirectory = directory.GetValue(null);
        var settings = new AppSettings { Provider = "json", JsonPath = "missing-theme.json", ThemeId = "ocean" };
        using var battery = (BatteryService)Activator.CreateInstance(typeof(BatteryService), BindingFlags.Instance | BindingFlags.NonPublic,
            null, [settings, null, false], null)!;
        MouseDock.Views.SettingsWindow? window = null;
        MouseDock.Views.MiniWindow? mini = null;
        try
        {
            foreach (var property in properties) property.SetValue(null, null);
            properties[0].SetValue(null, settings);
            properties[1].SetValue(null, Palette.ResolveTheme(settings));
            properties[2].SetValue(null, battery);
            directory.SetValue(null, Path.GetFullPath("artifacts/reference-theme-checks/settings"));
            window = new MouseDock.Views.SettingsWindow();
            window.Reload();
            Require(window.FindName("EditBackgroundButton") is Button, "Settings have no picture editor action.");
            Require(window.FindName("ThemeLight") == null, "Separate light/dark selection is still present.");
            ThemeWheel(window, settings);
            settings.CustomBackground = ImportPicture(TestPicture());
            var before = MouseDock.App.Theme;
            MouseDock.App.RefreshTheme();
            window.Reload();
            Require(((Border)window.FindName("Root")).Background is DrawingBrush, "Settings picture did not reach settings.");
            Require(before.Accent == MouseDock.App.Theme.Accent && before.BgTop == MouseDock.App.Theme.BgTop,
                "The settings picture changed the theme palette.");
            var dock = new MouseDock.Views.DockWindow();
            try
            {
                dock.ApplyBackground("");
                Require(((Border)dock.FindName("Root")).Background is LinearGradientBrush, "Settings picture leaked to the main card.");
            }
            finally { dock.Close(); }
            mini = new MouseDock.Views.MiniWindow();
            mini.ApplyBackground("");
            var root = (Border)mini.FindName("Root");
            Require(root.Background is LinearGradientBrush, "Settings picture leaked to the mini view.");
            mini.ApplyBackground(settings.CustomBackground);
            root.Measure(new Size(200, 200));
            root.Arrange(new Rect(0, 0, 200, 200));
            root.UpdateLayout();
            Require(root.Background is ImageBrush, "Resizing overwrote the mini view's own picture.");
            var themeList = (ListBox)window.FindName("ThemeList");
            string selectedPicture = settings.CustomBackground;
            themeList.SelectedItem = themeList.Items.Cast<MouseDock.Views.SettingsWindow.ThemeRow>().Single(row => row.Id == "amber");
            Require(settings.CustomBackground == selectedPicture && ((Border)window.FindName("Root")).Background is DrawingBrush,
                "Changing a theme cleared the settings picture.");
            settings.DockBackground = "independent.png";
            var clear = typeof(MouseDock.Views.SettingsWindow).GetMethod("OnClearBackground", BindingFlags.Instance | BindingFlags.NonPublic)!;
            clear.Invoke(window, [window, new RoutedEventArgs()]);
            Require(settings.DockBackground == "independent.png" && ((Border)window.FindName("Root")).Background is LinearGradientBrush,
                "Clearing the settings picture modified the main panel's own picture.");
            mini.ApplyBackground("");
            Require(root.Background is LinearGradientBrush, "Clearing the independent mini picture did not restore the theme.");
        }
        finally
        {
            window?.Close();
            mini?.Close();
            for (int i = 0; i < properties.Length; i++) properties[i].SetValue(null, previous[i]);
            directory.SetValue(null, oldDirectory);
        }
    }

    private static void ThemeWheel(MouseDock.Views.SettingsWindow window, AppSettings settings)
    {
        window.SelectSection("appearance");
        var list = (ListBox)window.FindName("ThemeList");
        list.SelectedItem = list.Items.Cast<MouseDock.Views.SettingsWindow.ThemeRow>().Single(r => r.Id == "pine");
        var root = (FrameworkElement)window.Content;
        root.Measure(new Size(760, 620));
        root.Arrange(new Rect(root.DesiredSize));
        root.UpdateLayout();
        var scroll = (ScrollViewer)window.FindName("RootScroll");
        Require(scroll.ScrollableHeight > 0, "Theme wheel fixture has no scrollable settings.");
        scroll.ScrollToTop();
        root.UpdateLayout();
        var item = (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(list.SelectedItem);
        Require(item != null, "Selected theme was not realized.");
        item!.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120)
            { RoutedEvent = Mouse.MouseWheelEvent });
        root.UpdateLayout();
        double down = scroll.VerticalOffset;
        Require(down > 0, "Selecting a theme traps the wheel instead of scrolling the settings page.");
        item.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, 120)
            { RoutedEvent = Mouse.MouseWheelEvent });
        root.UpdateLayout();
        Require(scroll.VerticalOffset < down && settings.ThemeId == "pine",
            "Scrolling over a selected theme does not return upward or changes the theme.");
    }

    private static Color Pixel(Brush brush)
    {
        var element = new Border { Width = 40, Height = 40, Background = brush };
        element.Measure(new Size(40, 40));
        element.Arrange(new Rect(0, 0, 40, 40));
        var bitmap = new RenderTargetBitmap(40, 40, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var pixel = new byte[4];
        bitmap.CopyPixels(new Int32Rect(20, 20, 1, 1), pixel, 4, 0);
        return Color.FromArgb(pixel[3], pixel[2], pixel[1], pixel[0]);
    }

    private static Type ProductionType(string name)
    {
        var type = typeof(AppSettings).Assembly.GetType(name);
        Require(type != null, $"Missing {name}.");
        return type!;
    }
    private static void Require(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); }
}
