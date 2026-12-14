using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MouseDock.Controls;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Views;
using Forms = System.Windows.Forms;

internal static class HomeLayoutChecks
{
    private const string Output = "artifacts/home-layout";
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    internal static void Data()
    {
        using var fixture = new AppearanceFixture();
        var d = fixture.Battery.VisibleDevices[0];
        d.Level = 0;
        DeviceInfo[] devices = [d, new() { Level = -1 }, new() { Level = 20 }, new() { Level = 2, IsStale = true },
            new() { Level = 3, Charging = true }, new() { Level = 5, Connected = false }, new() { Level = 21 }];
        Check(HomeLayout.LowDevices(devices, 20).SequenceEqual([d, devices[2]]), "Low queue lost zero or admitted invalid data.");
        var layout = fixture.Settings.Home;
        layout.Observe(devices, DateTimeOffset.Now);
        Check(layout.History.Count == 0, "Timeline collected before opt-in.");
        layout.Tiles = [new(HomeKind.Device, d.Id, Hidden: true), new(HomeKind.Device, d.Id),
            new(HomeKind.Timeline), new(HomeKind.Timeline), new((HomeKind)999)];
        layout.Normalize();
        Check(layout.Tiles.Count == 2 && layout.Tiles[0].Hidden, "Duplicate or invalid entries.");
        var clone = fixture.Settings.Clone();
        clone.Home.Tiles.Clear();
        Check(layout.Tiles.Count == 2, "Draft aliases settings.");
        layout.Observe(devices, DateTimeOffset.Now);
        layout.Observe(devices, DateTimeOffset.Now);
        Check(layout.History.Count == 4, "Timeline did not filter stale, unknown, offline or repeated data.");
        for (int i = 1; i <= 150; i++) { d.Level = i % 100; layout.Observe([d], DateTimeOffset.Now); }
        Check(layout.History.Count == 120 && layout.History[0].Level == d.LevelText, "History cap/order.");
        var inventory = new WindowsAudioRouting.AudioInventory(new([new("a", "Out")], "a"), new([new("b", "In")], "b"));
        bool called = false;
        AudioActionResult Apply(WindowsAudioRouting.EndpointPair pair)
        {
            called = true;
            return new(pair.Output.Id == "a" && pair.Input.Id == "b", "");
        }
        Check(!WindowsAudioRouting.SwitchScene(new("scene", "a", "missing"), inventory, Apply).Success && !called,
            "Disconnected input allowed partial switch.");
        Check(WindowsAudioRouting.SwitchScene(new("scene", "a", "b"), inventory, Apply).Success && called, "Pair not applied.");
    }

    private static IEnumerable<DependencyObject> Tree(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var descendant in Tree(child)) yield return descendant;
        }
    }

    private static void Capture(Window window, string file)
    {
        TaskbarEmbeddingChecks.Pump(100);
        window.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)(1.5 * window.ActualWidth), (int)(1.5 * window.ActualHeight),
            144, 144, PixelFormats.Pbgra32);
        bitmap.Render(window);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(Output);
        using var stream = File.Create($"{Output}/{file}.png");
        png.Save(stream);
    }

    private static void Click(Button button)
    {
        Check(button.IsEnabled, "Disabled button: " + button.Name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        TaskbarEmbeddingChecks.Pump(35);
    }

    internal static void Editor()
    {
        using var fixture = new AppearanceFixture();
        var d = fixture.Battery.VisibleDevices.Single();
        d.Name = "MCHOSE A7 V3";
        d.Level = 30;
        fixture.Set("Theme", ReferenceThemes.Resolve("ocean", "light"));
        var dock = new DockWindow((_, _) => Task.FromResult<WallpaperContent?>(null),
            () => new(new([], null), new([], null))) { Left = 60, Top = 70 };
        fixture.Set("Dock", dock);
        dock.Show();
        dock.ApplyTheme(MouseDock.App.Theme, false);
        TaskbarEmbeddingChecks.Pump(310);
        Check(Tree(dock).OfType<TextBlock>().Any(t => t.Name == "Pct" && t.IsVisible), "Default device card changed.");
        var editor = new LayoutEditorWindow { Owner = dock };
        editor.Show();
        void Press(string name) => Click((Button)editor.FindName(name));
        HomeBoard Board() => (HomeBoard)editor.FindName("Board");
        void Add(HomeKind kind)
        {
            Press("OpenCatalog");
            Click(Tree(editor).OfType<Button>().Single(b => Equals(b.Tag, kind)));
        }
        Add(HomeKind.Battery);
        Press("Large");
        Check(Grid.GetColumnSpan(Board().Children[1]) == 3, "Large card did not span both columns.");
        Press("Undo");
        Check(Grid.GetColumn(Board().Children[1]) == 2, "Undo did not restore size.");
        editor.MoveTo((HomeTile)((Button)Board().Children[0]).Tag);
        Check(((HomeTile)((Button)Board().Children[0]).Tag).Kind == HomeKind.Battery, "Reorder did not move selected tile.");
        Press("Undo");
        Press("StyleButton");
        var style = ((Button)editor.FindName("StyleButton")).ContextMenu!;
        Check(style.Items.Count == 5, "Missing battery styles.");
        ((MenuItem)style.Items[3]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        style.IsOpen = false;
        Check(((HomeTile)((Button)Board().Children[1]).Tag).Face == BatteryFace.Segments, "Style not applied.");
        Press("Undo");
        Click((Button)Board().Children[0]);
        Capture(editor, "editor");
        Press("OpenCatalog");
        Capture(editor, "catalog");
        Check(!Tree(editor).OfType<Button>().Any(b => Equals(b.Tag, HomeKind.Battery)), "Duplicate catalog button.");
        Press("Back");
        Press("Remove");
        Press("Cancel");
        Check(fixture.Settings.Home.Tiles.Count == 0 && !d.Hidden, "Cancel wrote settings.");
        editor = new LayoutEditorWindow { Owner = dock };
        editor.Show();
        Add(HomeKind.Battery);
        Add(HomeKind.Low);
        Press("Large");
        Press("Done");
        var stored = SettingsStore.Load().Home;
        Check(stored.Tiles.Count == 3 && stored.Tiles[2].Large, "Completed layout did not survive reload.");
        Capture(dock, "home");
        var cards = Tree(dock).OfType<HomeCard>().Where(c => c.IsVisible).ToArray();
        Check(cards.Length == 3 && cards[1].Summary.Contains("30%"), "Missing live tile or preview mismatch.");
        Check(Tree(dock).OfType<Button>().Any(b => b.Name == "DeviceDpiButton" && b.IsVisible), "DPI entry lost.");
        var second = new DeviceInfo { Id = "other", Name = d.Name, Kind = DeviceKind.Headset, Level = 60, IsBatteryEstimated = true };
        fixture.Battery.VisibleDevices.Add(second);
        dock.RefreshDevices();
        TaskbarEmbeddingChecks.Pump(100);
        Check(Tree(dock).OfType<Button>().Any(b => b.Name == "InputDevicesButton" && b.IsVisible), "Headset control lost.");
        var batteryButton = Tree(dock).OfType<Button>().Single(b => b.Content is HomeCard c && c.Summary.StartsWith("单设备电量"));
        Click(batteryButton);
        var choices = batteryButton.ContextMenu!;
        ((MenuItem)choices.Items[2]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        choices.IsOpen = false;
        TaskbarEmbeddingChecks.Pump(70);
        Check(Tree(dock).OfType<HomeCard>().Single(c => c.Summary.StartsWith("单设备电量")).Summary.Contains("≈60%"),
            "Two equal model names broke the binding or lost the estimate mark.");
        fixture.Battery.VisibleDevices.Remove(second);
        dock.RefreshDevices();
        TaskbarEmbeddingChecks.Pump(65);
        cards = Tree(dock).OfType<HomeCard>().Where(c => c.IsVisible).ToArray();
        Check(cards[1].Summary.Contains("绑定设备未连接") && cards[1].Summary.Contains("—"), "Bound tile fell back to another physical device.");
        Click(Tree(dock).OfType<Button>().Single(b => b.Content == cards[1]));
        var restoreAuto = Tree(dock).OfType<Button>().Single(b => b.Content == cards[1]).ContextMenu!;
        ((MenuItem)restoreAuto.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        restoreAuto.IsOpen = false;
        TaskbarEmbeddingChecks.Pump(65);
        cards = Tree(dock).OfType<HomeCard>().Where(c => c.IsVisible).ToArray();
        d.Level = 0;
        dock.RefreshDevices();
        Check(cards[2].Summary.Contains("0%"), "Low card did not follow updates.");
        fixture.Set("Theme", ThemePreset.ById("dusk"));
        dock.ApplyTheme(MouseDock.App.Theme, false);
        editor = new LayoutEditorWindow { Owner = dock };
        editor.Show();
        Press("Remove");
        Press("Done");
        Check(fixture.Battery.VisibleDevices.Contains(d) && !d.Hidden && fixture.Settings.Home.Tiles[0].Hidden,
            "Home hide changed the shared selection.");
        editor = new LayoutEditorWindow { Owner = dock };
        editor.Show();
        Click((Button)Board().Children[0]);
        Press("Remove");
        foreach (var kind in new[] { HomeKind.Drivers, HomeKind.Overview, HomeKind.Timeline, HomeKind.Mode, HomeKind.Audio })
            Add(kind);
        Capture(editor, "dark-editor");
        Press("Done");
        Capture(dock, "dark-home");
        Check(Tree(dock).OfType<HomeCard>().Count() == 8, "Not all widgets were mounted.");
        editor = new LayoutEditorWindow { Owner = dock };
        editor.Show();
        Press("OpenCatalog");
        Press("Reset");
        Press("Done");
        Check(SettingsStore.Load().Home.Tiles.Count == 0 && Tree(dock).OfType<TextBlock>().Any(t => t.Name == "Pct" && t.IsVisible),
            "Reset did not restore default layout.");
    }

    internal static void Drivers()
    {
        using var fixture = new AppearanceFixture();
        fixture.Set("Theme", ReferenceThemes.Resolve("ocean", "light"));
        var home = fixture.Settings.Home;
        fixture.Battery.VisibleDevices[0].Name = "MCHOSE V7 Pro";
        fixture.Battery.VisibleDevices[0].Dpi = 1600;
        home.Tiles = [new(HomeKind.Drivers, Large: true)];
        var calls = new List<System.Diagnostics.ProcessStartInfo>();
        var dock = new DockWindow((_, _) => Task.FromResult<WallpaperContent?>(null),
            () => new(new([], null), new([], null))) { StartDriver = calls.Add };
        fixture.Set("Dock", dock);
        dock.Show();
        dock.ApplyTheme(MouseDock.App.Theme, false);
        TaskbarEmbeddingChecks.Pump(300);
        var installed = DriverLauncher.Installed();
        var models = new DeviceInfo[]
        {
            new() { Name = "MCHOSE V7 Pro", Kind = DeviceKind.Mouse, CustomName = "ATK A9 ProMax" },
            new() { Name = "ATK A9 ProMax 2.0 NK", Kind = DeviceKind.Mouse },
            new() { Name = "雷柏 VT9 PRO", Kind = DeviceKind.Mouse },
            new() { Name = "雷柏 VT3 MAX", Kind = DeviceKind.Mouse },
            new() { Name = "ROG Delta II", Kind = DeviceKind.Headset },
            new() { Name = "迈从 G87 V2", Kind = DeviceKind.Keyboard, Selected = false },
            new() { Name = "HyperX Cloud III Wireless", Kind = DeviceKind.Headset },
            new() { Name = "狼蛛 F99", Kind = DeviceKind.Keyboard },
            new() { Name = "VGN F1", Kind = DeviceKind.Mouse, ReceiverDiscovered = true },
            new() { Name = "Keychron K2", Kind = DeviceKind.Keyboard, Connected = false },
            new() { Name = "VGN F2", Kind = DeviceKind.Mouse, RecognitionEnabled = false }
        };
        foreach (var model in models) fixture.Battery.Devices.Add(model);
        var matches = DriverLauncher.Discover(models, new Dictionary<string, string>
            { ["hyperx"] = "present", ["aula-f99"] = "present", ["aula"] = "present", ["rapoo-game"] = "present" }, []);
        Check(matches.Single(c => c.Driver.Id == "mhub-web").Models.Contains("G87 V2") &&
            matches.Single(c => c.Driver.Id == "mhub-web").Models.Contains("V7 Pro") &&
            matches.Single(c => c.Driver.Id == "hyperx").Models.Contains("Cloud III") &&
            matches.Single(c => c.Driver.Id == "rog-web").Models.Contains("Delta II") &&
            matches.Single(c => c.Driver.Id == "rapoo-game").Models.Contains("VT9 PRO") &&
            matches.Single(c => c.Driver.Id == "rapoo-web").Models == "鼠标 · 雷柏 VT3 MAX" &&
            matches.Single(c => c.Driver.Id == "aula-f99").Models.Contains("F99") &&
            matches.Single(c => c.Driver.Id == "aula").Models == "" &&
            !matches.Any(c => c.Driver.Id is "vgn-web" or "keychron-web"), "Device discovery used an alias, a receiver, an offline model or the wrong client.");
        Console.WriteLine("Detected supported clients (not launched): " + string.Join(", ", installed.Keys.Order()));
        foreach (var (id, path) in installed)
        {
            var plan = DriverLauncher.Resolve(id, installed)!;
            Check(File.Exists(path) && plan.FileName == path && plan.Arguments == "" &&
                Path.GetFileName(plan.FileName).Equals(DriverLauncher.Find(id).Exe, StringComparison.OrdinalIgnoreCase),
                "Driver target is not the installed main executable.");
        }
        var web = DriverLauncher.Catalog.Where(e => e.Web != null).ToArray();
        foreach (var entry in web)
        {
            var cmd = DriverLauncher.Resolve(entry.Id, installed)!;
            Check(cmd.UseShellExecute && cmd.Arguments.Length == 0 &&
                new Uri(cmd.FileName).Scheme == "https" && cmd.FileName == entry.Web, "Bad web target.");
        }
        Check(DriverLauncher.Find("atk-web").Web != DriverLauncher.Find("vgn-web").Web, "ATK and VGN were combined.");
        Check(DriverLauncher.Resolve("https://example.org", installed) == null &&
            DriverLauncher.Resolve("unknown.exe", installed) == null, "Unlisted target accepted.");
        Check(DriverLauncher.Resolve("atk", new Dictionary<string, string>())!.FileName == DriverLauncher.Find("atk-web").Web,
            "ATK client missing fallback.");
        Check(DriverLauncher.Resolve("aula-f99", new Dictionary<string, string>()) == null, "Wrong model fallback.");
        Check(!DriverLauncher.Matches(DriverLauncher.Find("vk"), "Valkyrie VK M2", "Valkyrie All, Inc."), "VK and VK M2 confused.");
        void Choose(string id, bool cancel = false)
        {
            var manage = Tree(dock).OfType<Button>().Single(b => Equals(b.Content, "管理"));
            Click(manage);
            var picker = dock.OwnedWindows.OfType<DriverFavoritesWindow>().Single();
            for (int i = 0; i < 60 && !Tree(picker).OfType<Button>().Any(m => Equals(m.Tag, id)); i++)
                TaskbarEmbeddingChecks.Pump(50);
            var item = Tree(picker).OfType<Button>().Single(m => Equals(m.Tag, id));
            bool wasAdded = fixture.Settings.Home.Drivers.Contains(id);
            if (cancel) Capture(picker, "discovery");
            Click(item);
            Check(((Border)picker.FindName("Confirmation")).IsVisible && fixture.Settings.Home.Drivers.Contains(id) == wasAdded,
                "Favorite changed without confirmation.");
            if (cancel) Capture(picker, "confirm");
            Click((Button)picker.FindName(cancel ? "Cancel" : "Confirm"));
            picker.Close();
            TaskbarEmbeddingChecks.Pump(65);
        }
        Choose("mhub-web", true);
        Check(fixture.Settings.Home.Drivers.Count == 0 && calls.Count == 0, "Cancel launched a driver or added a favorite.");
        foreach (var id in new[] { "mhub-web", "atk-web", "rapoo-web" }.Concat(installed.Keys.Order().Take(3)))
        {
            int before = calls.Count;
            Choose(id);
            Check(SettingsStore.Load().Home.Drivers.Contains(id) && calls.Count == before, "Manage launched a driver or lost the favorite.");
            Click(Tree(dock).OfType<Button>().Single(b => Equals(b.Tag, id)));
            for (int i = 0; i < 60 && calls.Count == before; i++) TaskbarEmbeddingChecks.Pump(50);
            Check(calls.Count == before + 1 && calls.Last().FileName == (DriverLauncher.Find(id).Web ?? installed[id]),
                "One click did not dispatch exactly one matching driver.");
        }
        Capture(dock, "drivers");
        Choose("atk-web");
        Check(!SettingsStore.Load().Home.Drivers.Contains("atk-web"), "Favorite removal failed.");
    }

    internal static void Menu()
    {
        using var fixture = new AppearanceFixture();
        Directory.CreateDirectory(Output);
        foreach (string mode in new[] { "light", "dark" })
        {
            fixture.Settings.AppearanceMode = mode;
            fixture.Set("Theme", Palette.ResolveTheme(fixture.Settings));
            var create = typeof(MouseDock.App).GetMethod("CreateTrayMenu", BindingFlags.Static | BindingFlags.NonPublic)!;
            using var menu = (Forms.ContextMenuStrip)create.Invoke(null, [null])!;
            var position = Forms.Cursor.Position.X < 400 ? 430 : 15;
            menu.Show(new System.Drawing.Point(position, 50));
            TaskbarEmbeddingChecks.Pump(260);
            var pin = menu.Items.OfType<Forms.ToolStripMenuItem>().Single(i => i.Text == "始终置顶");
            using var idle = new System.Drawing.Bitmap(menu.Width, menu.Height);
            menu.DrawToBitmap(idle, menu.ClientRectangle);
            pin.Select();
            TaskbarEmbeddingChecks.Pump(320);
            using var selected = new System.Drawing.Bitmap(menu.Width, menu.Height);
            menu.DrawToBitmap(selected, menu.ClientRectangle);
            selected.Save($"{Output}/tray-{mode}.png");
            int y = pin.Bounds.Top + pin.Height / 2;
            foreach (int x in new[] { 1, 3, menu.Width - 4, menu.Width - 2 })
                Check(idle.GetPixel(x, y) != selected.GetPixel(x, y), $"Menu gap at {mode} x={x}.");
            menu.Close();
        }
    }
}
