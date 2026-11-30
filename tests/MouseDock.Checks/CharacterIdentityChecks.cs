using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MouseDock.Controls;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Views;

internal static class CharacterIdentityChecks
{
    private static DeviceInfo[] Pair() => new[] {
        new DeviceInfo { Id = "mouse-a", Name = "MCHOSE A7 V2 Ultra+", Level = 90 },
        new DeviceInfo { Id = "keyboard-b", Name = "RK R98Pro V2", Kind = DeviceKind.Keyboard, Level = 90 }
    };
    private static TaskbarBatteryStrip Strip(DeviceInfo[] devices, AppSettings settings, bool vertical = false,
        bool showNumber = true) => new(devices, "character", showNumber, vertical, Brushes.WhiteSmoke, 20,
            "#FFCC00", "", null, settings, ThemePreset.ById("dusk"));
    private static Dictionary<string, string> Artwork(DependencyObject root) => Children<CharacterBatteryIcon>(root)
        .ToDictionary(art => ((DeviceInfo)art.DataContext).Id, art => art.Character, StringComparer.OrdinalIgnoreCase);

    internal static void Assignments()
    {
        var settings = new AppSettings { ReferenceCharacter = "asuka" };
        var devices = Pair().Concat(new[] {
            new DeviceInfo { Id = "mouse-c", Name = "Third", Level = 56 },
            new DeviceInfo { Id = "headset-d", Name = "Fourth", Level = 26 }
        }).ToArray();
        Require(Artwork(Strip(devices, settings)).Values.All(c => c == "asuka"),
            "A saved single character must apply to every device.");
        CharacterAssignments.SetSelected(settings, "rei", true);
        Require(Artwork(Strip(devices, settings)).Values.SequenceEqual(new[] { "asuka", "rei", "asuka", "rei" }),
            "Two selected characters must repeat in selection order.");
        CharacterAssignments.SetSelected(settings, "peek", true);
        var options = new JsonSerializerOptions { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };
        var restored = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings.Clone(), options), options)!;
        Require(Artwork(Strip(devices, restored)).Values.SequenceEqual(new[] { "asuka", "rei", "peek", "asuka" }),
            "The selection order must survive restart and cycle for extra devices.");
        Require(Artwork(Strip(devices.Take(2).ToArray(), restored)).Values.SequenceEqual(new[] { "asuka", "rei" }),
            "Two visible devices must use the first two selected characters.");
    }

    internal static void DefaultSelection()
    {
        using var fixture = new AppearanceFixture();
        fixture.Battery.VisibleDevices.Clear();
        var devices = Pair().Append(new DeviceInfo { Id = "headset-c", Name = "Headset", Level = 60 }).ToArray();
        foreach (var device in devices) fixture.Battery.VisibleDevices.Add(device);
        fixture.Settings.SurfaceMode = "taskbar";
        fixture.Settings.TaskbarStyle = fixture.Settings.EdgeStyle = "character";
        fixture.Settings.DeviceCharacters[devices[0].Id] = "asuka";
        fixture.Settings.ManualCharacterDeviceIds.Add(devices[0].Id);
        var settings = new SettingsWindow();
        var taskbar = new TaskbarWindow();
        var edge = new ScreenEdgeWindow();
        fixture.Set("Taskbar", taskbar);
        fixture.Set("Edge", edge);
        try
        {
            settings.Reload();
            var choices = ((Panel)settings.FindName("ReferenceCharacterChoices")).Children.OfType<CheckBox>().ToArray();
            void Toggle(string key, bool value)
            {
                var choice = choices.Single(c => Equals(c.Tag, key));
                choice.IsChecked = value;
                choice.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            }
            void CheckArtwork(params string[] expected)
            {
                foreach (var surface in new[] { (FrameworkElement)taskbar.Content, (FrameworkElement)edge.Content })
                {
                    Arrange(surface);
                    Require(Artwork(surface).Values.SequenceEqual(expected), "The visible character order differs from the selection.");
                }
            }

            CheckArtwork("rei", "rei", "rei");
            Toggle("rei", false);
            Require(choices.Single(c => Equals(c.Tag, "rei")).IsChecked == true, "The last character was cleared.");
            Toggle("asuka", true);
            CheckArtwork("rei", "asuka", "rei");
            Toggle("peek", true);
            CheckArtwork("rei", "asuka", "peek");
            Toggle("peek", false);
            Toggle("rei", false);
            CheckArtwork("asuka", "asuka", "asuka");
            Toggle("peek", true);
            CheckArtwork("asuka", "peek", "asuka");
            settings.Reload();
            Require(choices.Count(c => c.IsChecked == true) == 2 &&
                SettingsStore.Load().SelectedCharacters.SequenceEqual(new[] { "asuka", "peek" }),
                "Checkboxes did not reload the ordered selection.");
        }
        finally { settings.Close(); taskbar.Close(); edge.Close(); }
    }

    internal static void PreviewAndFull()
    {
        var settings = new AppSettings();
        var devices = Pair();
        Strip(devices, settings);
        Require(settings.DeviceCharacters.Count == 0,
            "Rendering a preview adds fictional device assignments to saved settings.");
        devices[0].ChargeFull = true;
        devices[1].Charging = true;
        foreach (bool vertical in new[] { false, true })
        {
            var strip = Strip(devices, settings, vertical, false);
            Arrange(strip);
            Require(!Children<TextBlock>(strip).Any(t => t.Name is "FullMark" or "ChargingMark"),
                "Character cards must not display standalone charging or full-charge marks.");
            devices[0].IsStale = false;
        }
    }

    internal static void ArtworkOnly()
    {
        var gallery = new StackPanel { Background = Brushes.DimGray };
        foreach (bool vertical in new[] { false, true })
        {
            var devices = Pair();
            devices[1].Level = 30;
            var strip = Strip(devices, new AppSettings { SelectedCharacters = ["rei", "asuka"] }, vertical);
            Arrange(strip);
            var arts = Children<CharacterBatteryIcon>(strip).ToArray();
            Require(arts.Length == 2 && arts.All(art => !art.ShowNumber && !art.ShowGlyph &&
                new Rect(strip.RenderSize).Contains(Bounds(art, strip))) && !Children<TextBlock>(strip).Any(),
                "The compact strip must contain only artwork and bars within its bounds.");
            Require(arts.Select(art => art.Level).SequenceEqual(new[] { 90, 30 }), "Each bar needs its own live level.");
            devices[0].Level = -1;
            devices[1].Level = 0;
            devices[0].Charging = true;
            devices[0].IsStale = true;
            Arrange(strip);
            Require(arts.Select(art => art.Level).SequenceEqual(new[] { -1, 0 }) && !arts[0].Charging,
                "Live unknown, zero or stale charging state failed to update the artwork.");
            devices[0].IsStale = false;
            devices[0].Charging = false;
            devices[0].Level = 90;
            devices[1].Level = 30;
            foreach (double dpi in new[] { 1d, 1.5, 2, 3 })
                Save(strip, $"artwork-only-{vertical}-{dpi}", dpi);
            gallery.Children.Add(strip);
        }
        Save(gallery, "artwork-only-gallery", 3);
    }

    internal static void Floating()
    {
        using var fixture = new AppearanceFixture();
        fixture.Battery.VisibleDevices.Clear();
        var devices = Pair();
        foreach (var device in devices) fixture.Battery.VisibleDevices.Add(device);
        CharacterAssignments.SetSelected(fixture.Settings, "asuka", true);
        var icon = new IconWindow();
        fixture.Set("Icon", icon);
        try
        {
            icon.ApplyStyle("character", false);
            var root = (FrameworkElement)icon.FindName("RootGrid");
            Arrange(root);
            var badges = Children<CharacterDeviceBadge>(root).ToArray();
            Require(badges.Length == 2 && badges.All(badge => !Children<TextBlock>(badge).Any()),
                "The floating characters have visible captions.");
            var initial = Artwork(root);
            Require(Artwork(Strip(devices, fixture.Settings)).Values.SequenceEqual(initial.Values),
                "Compact and floating artwork must agree for the same device order.");
            fixture.Battery.VisibleDevices.Move(0, 1);
            icon.UpdateValue();
            Arrange(root);
            Require(Artwork(root)[devices[1].Id] == "rei", "Characters must follow the displayed device order.");
            devices[0].Level = 42;
            Require(Children<CharacterBatteryIcon>(root).Single(t => ReferenceEquals(t.DataContext, devices[0])).Level == 42,
                "Floating battery bars no longer update their own live levels.");
            Save(root, "artwork-only-floating", 2);
        }
        finally { icon.Close(); }
    }

    internal static void Editor()
    {
        using var fixture = new AppearanceFixture();
        fixture.Battery.VisibleDevices.Clear();
        var devices = Pair();
        foreach (var device in devices) fixture.Battery.VisibleDevices.Add(device);
        fixture.Settings.SelectedCharacters = ["asuka", "peek"];
        var editor = new CharacterEditorWindow(fixture.Settings);
        try
        {
            var root = (FrameworkElement)editor.Content;
            Arrange(root);
            var selectors = Children<ComboBox>(root).ToArray();
            var deviceChoice = selectors.Single(c => c.Name == "CharacterDeviceChoices");
            var artworkChoice = selectors.Single(c => c.Name == "CharacterArtworkChoices");
            deviceChoice.SelectedIndex = 1;
            Require(Children<CharacterBatteryIcon>(root).Single().Character == "peek",
                "The editor must preview the character assigned to the second device.");
            artworkChoice.SelectedIndex = 1;
            Require(Children<CharacterBatteryIcon>(root).Single().Character == "photo" &&
                Children<TextBlock>(root).Any(t => t.Name == "CharacterDeviceName"),
                "Switching to photo must restore the photo caption layout.");
            artworkChoice.SelectedIndex = 0;
            Require(Children<CharacterBatteryIcon>(root).Single().Character == "peek" &&
                !Children<TextBlock>(root).Any(t => t.Name == "CharacterDeviceName"),
                "Switching back must return to the checked characters without captions.");
            editor.ApplyTo(fixture.Settings);
            Require(fixture.Settings.SelectedCharacters.SequenceEqual(new[] { "asuka", "peek" }),
                "Photo and character appearance editing must preserve the checked characters.");
        }
        finally { editor.Close(); }
    }

    private static Rect Bounds(FrameworkElement element, Visual ancestor) =>
        element.TransformToAncestor(ancestor).TransformBounds(new Rect(element.RenderSize));
    private static IEnumerable<T> Children<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T item) yield return item;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Children<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
    }
    private static void Arrange(FrameworkElement element)
    {
        element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        element.Arrange(new Rect(element.DesiredSize));
        element.UpdateLayout();
    }
    private static void Save(FrameworkElement element, string name, double dpi)
    {
        Arrange(element);
        var image = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth * dpi),
            (int)Math.Ceiling(element.ActualHeight * dpi), dpi * 96, dpi * 96, PixelFormats.Pbgra32);
        image.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        Directory.CreateDirectory("artifacts/character-device-identity/ui");
        using var stream = File.Create($"artifacts/character-device-identity/ui/{name}.png");
        encoder.Save(stream);
    }
    private static void Require(bool value, string reason)
    { if (!value) throw new InvalidOperationException(reason); }
}
