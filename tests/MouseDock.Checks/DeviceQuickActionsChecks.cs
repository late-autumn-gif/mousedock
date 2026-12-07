using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MouseDock.Controls;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Views;
using NAudio.CoreAudioApi;

internal static class DeviceQuickActionsChecks
{
    internal static void Discovery()
    {
        using var fixture = new AppearanceFixture();
        var source = new ScanSource();
        typeof(BatteryService).GetField("_source", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(fixture.Battery, source);
        var oldContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        try
        {
            bool refreshed = false;
            fixture.Battery.Refreshed += (_, _) => refreshed = true;
            fixture.Settings.HiddenDeviceIds.Add("hidden-fixture");
            var dock = new DockWindow();
            fixture.Set("Dock", dock);
            ((Button)dock.FindName("RefreshDevicesButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            PumpUntil(() => refreshed);
            Require(source.Scans == 1 && fixture.Battery.VisibleDevices.Any(d => d.Id == "usb-fixture" && d.Level < 0),
                "The card control did not discover a new device with an unknown battery.");
            Require(fixture.Battery.Devices.Any(d => d.Id == "hidden-fixture") &&
                fixture.Battery.VisibleDevices.All(d => d.Id != "hidden-fixture"), "Refresh overrode a hidden device.");
            source.Bluetooth = true;
            refreshed = false;
            var icon = new IconWindow { ShowActivated = false };
            fixture.Set("Icon", icon);
            icon.Show();
            var menu = icon.CreateIconMenu();
            Find(menu.Items, "刷新设备").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            PumpUntil(() => refreshed);
            Require(source.Scans == 2 && fixture.Battery.VisibleDevices.Any(d => d.Id == "ble-fixture"),
                "The floating menu did not discover the second connected device.");
            Require(Find(menu.Items, "悬浮图标样式").Items.Count == IconWindow.StyleChoices.Length &&
                Find(menu.Items, "切换显示方式").Items.Count == 6, "The floating menu lost a group of choices.");
            menu.IsOpen = true;
            try { TaskbarEmbeddingChecks.Pump(100); SaveVisual(menu, "floating-device-menu"); }
            finally { menu.IsOpen = false; }

            var rapoo = fixture.Battery.VisibleDevices.Single(d => d.Id == "rapoo-live-fixture");
            void Poll()
            {
                var work = fixture.Battery.PollAsync();
                PumpUntil(() => work.IsCompleted);
                work.GetAwaiter().GetResult();
            }

            source.ReportRapoo = false;
            Poll();
            Require(rapoo is { Level: 37, Connected: true, IsStale: true } &&
                fixture.Battery.VisibleDevices.Contains(rapoo), "A missed report must mark the last reading stale during debounce.");
            source.ReportRapoo = true;
            Poll();
            Require(rapoo is { Level: 37, Connected: true, IsStale: false }, "A fresh report clears the stale marker.");
            source.ReportRapoo = false;
            Poll();
            Poll();
            Poll();
            Require(!fixture.Battery.Devices.Contains(rapoo), "A silent receiver cannot hold a permanent device card.");
        }
        finally { SynchronizationContext.SetSynchronizationContext(oldContext); }
    }

    internal static void Rings()
    {
        using var fixture = new AppearanceFixture();
        var window = new SettingsWindow();
        fixture.Set("SettingsView", window);
        window.Reload();
        window.SelectSection("display");
        var whole = (RadioButton)window.FindName("RingContinuous");
        var split = (RadioButton)window.FindName("RingSegmented");
        Require(split.IsChecked == true, "Existing profiles should retain three arcs.");
        string oldKey = TaskbarBatteryStrip.AppearanceKey(fixture.Settings, MouseDock.App.Theme);
        whole.IsChecked = true;
        Require(SettingsStore.Load().Clone().ContinuousBatteryRing &&
            oldKey != TaskbarBatteryStrip.AppearanceKey(fixture.Settings, MouseDock.App.Theme) &&
            ScreenEdgeWindow.CreateRingBadge(fixture.Battery.VisibleDevices.First(), fixture.Settings, MouseDock.App.Theme).Ring.ContinuousRing,
            "The continuous setting did not persist or reach the taskbar and right edge.");
        split.IsChecked = true;
        Require(!SettingsStore.Load().ContinuousBatteryRing, "The segmented option did not persist.");

        var segmented = Ring(100, false);
        var empty = Ring(0, true);
        var unknown = Ring(-1, true);
        var full = Ring(100, true);
        var partial = Ring(75, true);
        Require(Pixel(segmented, 32, 12).A == 0 && Pixel(empty, 32, 12).B >= 200,
            "The continuous track still has a gap or the segmented track closed up.");
        Require(Pixel(unknown, 32, 12).A < Pixel(empty, 32, 12).A && Pixel(full, 32, 12).R >= 200,
            "Unknown, zero and full ring states lost their visual distinction.");
        Require(Pixel(partial, 32, 52).R >= 200 && Pixel(partial, 18, 18).B >= 200,
            "A progress arc greater than 180 degrees rendered the wrong sweep.");

        var panel = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.White };
        panel.Children.Add(new Image { Source = full, Width = 64, Height = 64 });
        panel.Children.Add(new Image { Source = segmented, Width = 64, Height = 64 });
        panel.Measure(new Size(128, 64));
        panel.Arrange(new Rect(0, 0, 128, 64));
        SaveVisual(panel, "battery-ring-variants");
    }

    internal static void DockAudioButtons()
    {
        using var fixture = new AppearanceFixture();
        var earContainer = Guid.NewGuid();
        var outputs = new WindowsAudioRouting.Endpoint[]
        {
            new("speaker", "扬声器 (Realtek(R) Audio)") { FormFactor = 1, IsOnboardSpeaker = true },
            new("headset", "耳机 (2- Air Plus Pro3)") { FormFactor = 3, Container = earContainer },
            new("other", "Headphones (Air Plus Pro30)") { FormFactor = 3 },
            new("monitor", "显示器 (HDMI)") { FormFactor = 9 },
            new("usb", "扬声器 (USB Audio)") { FormFactor = 1 },
            new("virtual", "CABLE Input") { FormFactor = 1 }
        };
        var inputs = new WindowsAudioRouting.Endpoint[]
        {
            new("system-mic", "麦克风阵列 (Realtek(R) Audio)") { FormFactor = 4 },
            new("headset-mic", "麦克风 (Air Plus Pro3)") { FormFactor = 5, Container = earContainer },
            new("usb-mic", "USB Microphone") { FormFactor = 4 }
        };
        var headset = new DeviceInfo { Name = "耳机测试设备", Kind = DeviceKind.Headset, Level = 86, ConfirmedModel = "Air Plus Pro3" };
        int enumerations = 0;
        string currentOutput = "headset", currentInput = "headset-mic";
        var endpointsApplied = new System.Collections.Concurrent.ConcurrentQueue<(DataFlow Flow, string Id)>();
        var dock = new DockWindow(new WallpaperEngineSource().ReadAsync, () =>
        {
            Interlocked.Increment(ref enumerations);
            return new(new(outputs, Volatile.Read(ref currentOutput)), new(inputs, Volatile.Read(ref currentInput)));
        }, (flow, endpoint) =>
        {
            endpointsApplied.Enqueue((flow, endpoint.Id));
            if (flow == DataFlow.Render) Volatile.Write(ref currentOutput, endpoint.Id);
            else Volatile.Write(ref currentInput, endpoint.Id);
            return new(true, "已切换");
        }) { ShowActivated = false, ShowInTaskbar = false };
        fixture.Set("Dock", dock);
        dock.Show();
        TaskbarEmbeddingChecks.Pump(100);
        fixture.Battery.VisibleDevices.Add(headset);
        PumpUntil(() => FindButtons(dock).Any(button => button.Name == "OutputDevicesButton" &&
            button.DataContext == headset && button.IsVisible && button.Parent is FluidSelectionGrid grid &&
            DockWindow.AudioStatusFor(grid)?.Text == "当前输出 · 耳机 (2- Air Plus Pro3)"));
        var buttons = FindButtons(dock).Where(button => button.Name is "OutputDevicesButton" or "InputDevicesButton").ToArray();
        var outputMenuButton = buttons.Single(button => button.Name == "OutputDevicesButton" && button.DataContext == headset);
        var inputMenuButton = buttons.Single(button => button.Name == "InputDevicesButton" && button.DataContext == headset);
        Require(outputMenuButton.IsVisible && inputMenuButton.IsVisible &&
            outputMenuButton.TranslatePoint(new Point(), inputMenuButton).X < 0 &&
            buttons.Where(button => button.DataContext != headset).All(button => !button.IsVisible),
            "The two directions must appear only on headset cards, with output on the left.");

        var context = DeviceActions.CreateMenu(headset, fixture.Battery);
        Require(!context.Items.OfType<MenuItem>().Any(item => item.Header is "切换输入设备" or "切换输出设备") &&
            context.Items.OfType<MenuItem>().Any(item => Equals(item.Header, "刷新设备")),
            "Headset right-click actions must keep device management without duplicate audio entries.");

        var track = (FluidSelectionGrid)outputMenuButton.Parent;
        Require(ReferenceEquals(track, inputMenuButton.Parent) && track.Children.Count == 2 && track.ClickSelectedStop &&
            track.Parent is Border { Parent: StackPanel { Children.Count: 2 } audioSection } &&
            audioSection.Parent is StackPanel deviceSection &&
            deviceSection.Children[0] is Border { Name: "Row" } row &&
            audioSection.TranslatePoint(new Point(), row).Y - row.ActualHeight is >= 0 and <= 6 &&
            !DeviceActions.GetEnabled(audioSection),
            "A single two-stop rail and current endpoint status belong directly below the headset.");
        Require(ReferenceEquals(track.SelectedStop, outputMenuButton) &&
            DockWindow.AudioStatusFor(track) is { Text: "当前输出 · 耳机 (2- Air Plus Pro3)" } &&
            Volatile.Read(ref enumerations) == 1 && endpointsApplied.IsEmpty,
            $"The output direction should initialize without changing any system defaults. " +
            $"Status={DockWindow.AudioStatusFor(track)?.Text}; reads={Volatile.Read(ref enumerations)}; changes={endpointsApplied.Count}.");

        foreach (string themeId in new[] { "cloud", "dusk" })
        {
            var theme = ThemePreset.ById(themeId);
            fixture.Set("Theme", theme);
            dock.ApplyTheme(theme, false);
            TaskbarEmbeddingChecks.Pump(150);
            var outputIcon = CheckDeviceButton(outputMenuButton, "输出设备");
            var inputIcon = CheckDeviceButton(inputMenuButton, "输入设备");
            Require(outputIcon.Data.ToString() != inputIcon.Data.ToString() &&
                Math.Abs(inputMenuButton.ActualWidth - outputMenuButton.ActualWidth) <= 1 &&
                outputMenuButton.TabIndex == 0 && inputMenuButton.TabIndex == 1,
                "The equal-width stops need distinct output and input icons and ordered tab stops.");
            SaveVisual((FrameworkElement)dock.Content, $"dock-headset-audio-{themeId}");
        }

        System.Windows.Shapes.Path CheckDeviceButton(Button menu, string label)
        {
            var presenter = FindPresenter(menu);
            var text = (TextBlock)menu.ContentTemplate.FindName("DeviceLabel", presenter);
            var icon = (System.Windows.Shapes.Path)menu.ContentTemplate.FindName("DeviceIcon", presenter);
            var arrow = (System.Windows.Shapes.Path)menu.ContentTemplate.FindName("Arrow", presenter);
            Require(text.Text == label && Equals(menu.Content, label) && menu.IsVisible &&
                icon.TranslatePoint(new Point(icon.ActualWidth, 0), text).X <= 0 &&
                arrow.TranslatePoint(new Point(), text).X >= text.ActualWidth &&
                arrow.Data.Bounds.Height > arrow.Data.Bounds.Width,
                $"{label} must have a leading icon and trailing chevron inside its stop.");
            Require(Hit(text) is DependencyObject textHit && menu.IsAncestorOf(textHit) &&
                Hit(arrow) is DependencyObject arrowHit && menu.IsAncestorOf(arrowHit),
                $"{label} must open from both its text and its chevron.");
            return icon;
        }

        IInputElement Hit(FrameworkElement element) => dock.InputHitTest(
            element.TranslatePoint(new Point(element.ActualWidth / 2, element.ActualHeight / 2), dock));

        double ArrowAngle(Button button)
        {
            var arrow = button.ContentTemplate.FindName("Arrow", FindPresenter(button)) as System.Windows.Shapes.Path;
            return (arrow?.RenderTransform as RotateTransform)?.Angle ?? double.NaN;
        }
        ContextMenu OpenMenu(Button button)
        {
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            PumpUntil(() => button.ContextMenu is { IsOpen: true } menu && menu.Items.OfType<MenuItem>().Any(item => item.IsChecked));
            return button.ContextMenu!;
        }

        Require(ArrowAngle(outputMenuButton) == 0 && ArrowAngle(inputMenuButton) == 0, "Closed chevrons must point right.");
        var outputMenu = OpenMenu(outputMenuButton);
        PumpUntil(() => ArrowAngle(outputMenuButton) == 90 && ArrowAngle(inputMenuButton) == 0);
        Require(outputMenu.Items.OfType<MenuItem>().Where(item => item.IsEnabled).Select(item => item.Header).SequenceEqual(outputs.Select(endpoint => (object)endpoint.Name)),
            "The open output menu must list the active playback endpoints.");
        SaveVisual((FrameworkElement)dock.Content, "dock-headset-audio-output-open");
        SaveVisual(outputMenu, "dock-headset-audio-output-menu");
        outputMenuButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        PumpUntil(() => !outputMenu.IsOpen && ArrowAngle(outputMenuButton) == 0);

        var inputMenu = OpenMenu(inputMenuButton);
        PumpUntil(() => ArrowAngle(inputMenuButton) == 90 && ArrowAngle(outputMenuButton) == 0);
        Require(ReferenceEquals(track.SelectedStop, inputMenuButton) &&
            DockWindow.AudioStatusFor(track) is { Text: "当前输入 · 麦克风 (Air Plus Pro3)" } && endpointsApplied.IsEmpty &&
            inputMenu.Items.OfType<MenuItem>().Where(item => item.IsEnabled).Select(item => item.Header).SequenceEqual(inputs.Select(endpoint => (object)endpoint.Name)),
            "The open input menu must list the active recording endpoints.");
        Require(Volatile.Read(ref enumerations) == 1, "Opening either direction reuses the shared inventory.");
        SaveVisual((FrameworkElement)dock.Content, "dock-headset-audio-input");
        SaveVisual(inputMenu, "dock-headset-audio-input-menu");
        Find(inputMenu.Items, "USB Microphone").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        PumpUntil(() => inputMenuButton.IsEnabled && endpointsApplied.Count == 1 && ArrowAngle(inputMenuButton) == 0);
        Require(endpointsApplied.Single() == (DataFlow.Capture, "usb-mic") && currentOutput == "headset" &&
            DockWindow.AudioStatusFor(track) is { Text: "当前输入 · USB Microphone" },
            "Choosing an input closes its menu and changes recording only.");
        inputMenu = OpenMenu(inputMenuButton);
        Require(Find(inputMenu.Items, "USB Microphone").IsChecked && Volatile.Read(ref enumerations) == 2,
            "Reopening uses the refreshed inventory after changing the default.");
        outputMenu = OpenMenu(outputMenuButton);
        PumpUntil(() => !inputMenu.IsOpen && ArrowAngle(inputMenuButton) == 0 && ArrowAngle(outputMenuButton) == 90);
        Find(outputMenu.Items, "显示器 (HDMI)").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        PumpUntil(() => outputMenuButton.IsEnabled && endpointsApplied.Count == 2 && ArrowAngle(outputMenuButton) == 0);
        Require(endpointsApplied.Last() == (DataFlow.Render, "monitor") && currentInput == "usb-mic" &&
            DockWindow.AudioStatusFor(track) is { Text: "当前输出 · 显示器 (HDMI)" },
            "Choosing an output changes playback only and refreshes the card's current output.");

        outputMenu = OpenMenu(outputMenuButton);
        Require(Find(outputMenu.Items, "显示器 (HDMI)").IsChecked && Volatile.Read(ref enumerations) == 3,
            "The reopened output menu uses the latest confirmed default without enumerating again.");

        Volatile.Write(ref currentOutput, "speaker");
        typeof(DockWindow).GetMethod("InvalidateAudioInventory",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(dock, null);
        PumpUntil(() => Find(outputMenu.Items, outputs[0].Name).IsChecked);
        Require(Volatile.Read(ref enumerations) == 4 && !Find(outputMenu.Items, "显示器 (HDMI)").IsChecked &&
            DockWindow.AudioStatusFor(track) is { Text: "当前输出 · 扬声器 (Realtek(R) Audio)" },
            "Invalidating the inventory updates both the open menu and card status.");

        var calls = new List<(string Output, string? Input)>();
        AudioActionResult Run(bool speaker, WindowsAudioRouting.Endpoint[] playback, WindowsAudioRouting.Endpoint[] capture,
            string model = "Air Plus Pro3") => WindowsAudioRouting.SwitchCardPair(speaker, [model],
            new WindowsAudioRouting.AudioInventory(new(playback, "virtual"), new(capture, null)),
            pair =>
            {
                calls.Add((pair.Output.Id, pair.Input?.Id));
                return new(true, "ok");
            }).Result;

        Require(Run(true, outputs, inputs).Success && Run(false, outputs, inputs).Success &&
            calls.SequenceEqual(new (string, string?)[] { ("speaker", "system-mic"), ("headset", "headset-mic") }),
            "The two direct actions did not route to the intended output and input pairs.");
        Require(WindowsAudioRouting.IsOnboardAudioInterface(@"{2}.\\?\intelaudio#func_01") &&
            WindowsAudioRouting.IsOnboardAudioInterface(@"\\?\HDAUDIO#FUNC_01") &&
            !WindowsAudioRouting.IsOnboardAudioInterface(@"\\?\root#media") &&
            !WindowsAudioRouting.IsOnboardAudioInterface(@"\\?\usb#vid_1234") &&
            !WindowsAudioRouting.IsOnboardAudioInterface(null!),
            "Only an identified onboard adapter interface can supply the speaker stop.");
        Require(!Run(true, outputs.Where(endpoint => !endpoint.IsOnboardSpeaker).ToArray(), inputs).Success &&
            calls.Count == 2, "An external or virtual default must not be used when there is no onboard speaker.");
        Require(!Run(false, outputs, inputs, "Air Plus Pro").Success &&
            !Run(true, [.. outputs, outputs[0] with { Id = "second-speaker" }], inputs).Success &&
            calls.Count == 2, "An unknown headset or ambiguous output must not change defaults.");
        Require(Run(false, outputs, [inputs[0], inputs[2]]) is { Success: true, Message: WindowsAudioRouting.UnpairedInputMessage } &&
            Run(false, outputs, [inputs[1] with { Container = Guid.NewGuid() }]).Success &&
            Run(true, [outputs[0]], []).Success &&
            calls.Skip(2).SequenceEqual(new[] { ("headset", (string?)null), ("headset", null), ("speaker", null) }),
            "A unique playback endpoint can be selected without touching unrelated or missing microphones.");

        var roles = new[] { DataFlow.Render, DataFlow.Capture }.SelectMany(flow =>
            new[] { Role.Console, Role.Multimedia, Role.Communications }.Select(role => (flow, role)))
            .ToDictionary(key => key, key => key.flow == DataFlow.Render ? "speaker" : "system-mic");
        var result = WindowsAudioRouting.ApplyPairDefaults("headset", "headset-mic", (flow, role) => roles[(flow, role)],
            (flow, role, id) =>
            {
                if (flow == DataFlow.Capture && role == Role.Multimedia && id == "headset-mic")
                    throw new InvalidOperationException("fixture");
                roles[(flow, role)] = id;
            });
        Require(!result.Success && roles.All(entry => entry.Value == (entry.Key.flow == DataFlow.Render ? "speaker" : "system-mic")),
            "A failed microphone update must restore both playback and capture defaults.");
        result = WindowsAudioRouting.ApplyPairDefaults("headset", "headset-mic", (flow, role) => roles[(flow, role)],
            (flow, role, id) => roles[(flow, role)] = id);
        Require(result.Success && roles.All(entry => entry.Value == (entry.Key.flow == DataFlow.Render ? "headset" : "headset-mic")),
            "Switching pairs must verify all audio roles.");
        result = WindowsAudioRouting.ApplyPairDefaults("speaker", null!, (flow, role) => roles[(flow, role)],
            (flow, role, id) =>
            {
                Require(flow == DataFlow.Render, "Playback-only changes must never write a microphone role.");
                roles[(flow, role)] = id;
            });
        Require(result.Success && roles.All(entry => entry.Value == (entry.Key.flow == DataFlow.Render ? "speaker" : "headset-mic")),
            "Playback-only changes must preserve the microphone for every role.");
        result = WindowsAudioRouting.ApplyPairDefaults(null!, "usb-mic", (flow, role) => roles[(flow, role)],
            (flow, role, id) =>
            {
                Require(flow == DataFlow.Capture, "Input-only changes must never write a playback role.");
                roles[(flow, role)] = id;
            });
        Require(result.Success && roles.All(entry => entry.Value == (entry.Key.flow == DataFlow.Render ? "speaker" : "usb-mic")),
            "Input-only changes must preserve playback for every role.");

        static ContentPresenter FindPresenter(Button button) => (ContentPresenter)
            ((Border)VisualTreeHelper.GetChild(button, 0)).Child;
        static IEnumerable<Button> FindButtons(DependencyObject root)
        {
            if (root is Button button) yield return button;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (var child in FindButtons(VisualTreeHelper.GetChild(root, i))) yield return child;
        }
    }

    internal static void Audio()
    {
        var endpoints = WindowsAudioRouting.MenuOrder(
            [new("wire", "Headset"), new("usb", "Headset"), new("bt", "Bluetooth"), new("USB", "Duplicate endpoint")], "usb");
        Require(endpoints.Length == 3 && endpoints[0].Id == "usb" && endpoints.Any(e => e.Name == "Headset（2）"),
            "Default ordering or disambiguation was lost.");

        using var fixture = new AppearanceFixture();
        using var tray = (System.Windows.Forms.ContextMenuStrip)typeof(MouseDock.App)
            .GetMethod("CreateTrayMenu", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [null])!;
        Require(!tray.Items.OfType<System.Windows.Forms.ToolStripMenuItem>()
            .Any(item => item.Text is "切换输入设备" or "切换输出设备"), "Tray still exposes audio switching.");
        var icon = new IconWindow { ShowActivated = false };
        fixture.Set("Icon", icon);
        Require(!icon.CreateIconMenu().Items.OfType<MenuItem>()
            .Any(item => item.Header is "切换输入设备" or "切换输出设备"), "Floating icons still expose audio switching.");

        bool audioAvailable = false;
        foreach (var flow in new[] { DataFlow.Render, DataFlow.Capture })
        {
            var snapshot = WindowsAudioRouting.List(flow);
            // Audio service can be unavailable on a headless machine. The menu must
            // still receive a bounded, user-visible result without performing writes.
            var active = snapshot.Devices ?? throw new InvalidOperationException("Windows did not return an endpoint array.");
            Require(snapshot.Error == null || active.Length == 0, "Windows enumeration returned an invalid snapshot.");
            audioAvailable |= active.Length > 0;
            Console.WriteLine($"Windows audio {flow}: {active.Length} active, default present={snapshot.DefaultId != null}.");
        }
        if (audioAvailable)
        {
            var clientType = typeof(WindowsAudioRouting).GetNestedType("PolicyConfigClient", BindingFlags.NonPublic)!;
            var policyType = typeof(WindowsAudioRouting).GetNestedType("IPolicyConfig", BindingFlags.NonPublic)!;
            var client = Activator.CreateInstance(clientType)!;
            try { Require(policyType.IsInstanceOfType(client), "Windows does not expose the expected audio policy interface."); }
            finally { Marshal.ReleaseComObject(client); }
        }
    }

    private static MenuItem Find(ItemCollection items, string label) =>
        items.OfType<MenuItem>().Single(item => Equals(item.Header, label));

    private static RenderTargetBitmap Ring(int level, bool continuous)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
            BatteryRingDrawing.Draw(dc, new Point(32, 32), 20, level, Brushes.Blue, Brushes.Red, continuous);
        var bitmap = new RenderTargetBitmap(64, 64, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return bitmap;
    }

    private static Color Pixel(BitmapSource source, int x, int y)
    {
        var bytes = new byte[4];
        source.CopyPixels(new Int32Rect(x, y, 1, 1), bytes, 4, 0);
        return Color.FromArgb(bytes[3], bytes[2], bytes[1], bytes[0]);
    }

    private static void SaveVisual(FrameworkElement element, string name)
    {
        var dpi = VisualTreeHelper.GetDpi(element);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth * dpi.DpiScaleX),
            (int)Math.Ceiling(element.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(element);
        Directory.CreateDirectory("artifacts");
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine("artifacts", name + ".png"));
        encoder.Save(file);
    }

    private static void PumpUntil(Func<bool> done)
    {
        for (int i = 0; i < 50 && !done(); i++) TaskbarEmbeddingChecks.Pump(40);
        Require(done(), "Timed out waiting for the menu action.");
    }

    private static void Require(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); }

    private sealed class ScanSource : IBatterySource
    {
        public string Key => "discovery";
        public string Label => "discovery";
        internal int Scans;
        internal bool Bluetooth;
        internal bool ReportRapoo = true;
        public IEnumerable<DeviceInfo> Read()
        {
            Scans++;
            yield return new() { Id = "usb-fixture", Name = "USB fixture", Kind = DeviceKind.Mouse, Connected = true, Level = -1 };
            yield return new() { Id = "hidden-fixture", Name = "Hidden fixture", Kind = DeviceKind.Mouse, Connected = true, Level = -1 };
            if (Bluetooth)
                yield return new() { Id = "ble-fixture", Name = "Bluetooth fixture", Kind = DeviceKind.Headset, Connected = true, Level = -1 };
            if (ReportRapoo)
                yield return new() { Id = "rapoo-live-fixture", Name = "雷柏 VT9 PRO", Kind = DeviceKind.Mouse, Connected = true, Level = 37 };
        }
    }
}
