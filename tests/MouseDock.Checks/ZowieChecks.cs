using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Threading;
using MouseDock.Controls;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Services.Detection;
using MouseDock.Views;

internal static class ZowieChecks
{
    private sealed class Source : IBatterySource
    {
        public string Key => "offline";
        public string Label => "ZOWIE fixture";
        internal bool Online = true;
        internal bool? Mode = true;
        internal bool HasTraffic = true;
        internal bool DpiReady = true;
        internal int? Y;
        internal int UsbMv = 3970;
        public IEnumerable<DeviceInfo> Read()
        {
            if (!Online) yield break;
            foreach (string id in new[] { "dw1", "dw2", "cw", "ew", "usb", "cable" })
            {
                bool dw = id.StartsWith("dw");
                yield return new DeviceInfo
                {
                    Id = id,
                    Connected = true,
                    Kind = DeviceKind.Mouse,
                    Name = id == "ew" ? ZowieProtocol.EwModel : "ZOWIE",
                    Transport = id is "usb" or "cable" ? "USB" : "2.4G",
                    Millivolts = id switch { "ew" => 4040, "usb" => UsbMv, "cable" => 3972, _ => null },
                    HandledByLabel = nameof(HandledBy.ExtraMouse),
                    PeripheralConfirmed = true,
                    Detail = dw ? "04A5:800A" : id == "usb" ? "04A5:800D" : id == "cable" ? "04A5:8005" : id == "cw" ? "04A5:8006" : "04A5:8020",
                    Level = dw || id == "usb" ? -1 : 57,
                    Charging = id == "ew",
                    ZowieMouseKey = id is "usb" or "dw1" or "cw" ? "mock-" + id : null,
                    ZowieChargeMode = id == "usb" ? Mode : null,
                    Dpi = DpiReady ? id switch { "ew" => 42000, "usb" => 1600, _ => -1 } : -1,
                    DpiSettings = id == "usb" && DpiReady && Y.HasValue ?
                        new MouseDpiState(0, 0, 1, true, [1600], MouseDpiProtocol.Zowie, Writable: false, CurrentY: Y) : null,
                    IsStale = dw,
                    CachedCentivolts = dw ? 387 : null,
                    ZowieReceivedPackets = id == "dw1" && HasTraffic,
                    BatteryBand = dw ? "3.87V" : ""
                };
            }
        }
    }

    internal static void Run()
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        try { Verify(); }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }

    private static void Verify()
    {
        using var fixture = new AppearanceFixture();
        var source = new Source();
        using var service = new BatteryService(fixture.Settings, source, false);
        fixture.Set("Battery", service);
        void Poll() => MchoseFeedbackUiChecks.Wait(service.PollAsync());
        Poll();
        var settings = new SettingsWindow { ShowActivated = false, ShowInTaskbar = false };
        fixture.Set("SettingsView", settings);
        settings.Reload();
        settings.SelectSection("devices");
        settings.Show();
        settings.UpdateLayout();
        var rows = (ItemsControl)settings.FindName("DeviceChecks");
        DeviceInfo Device(string id) => rows.Items.Cast<DeviceInfo>().Single(d => d.Id == id);
        var first = Device("dw1");
        var second = Device("dw2");
        var cw = Device("cw");
        var ew = Device("ew");
        MenuItem? Models(DeviceInfo d) => DeviceActions.CreateMenu(d, service).Items.OfType<MenuItem>()
            .SingleOrDefault(m => Equals(m.Header, "选择卓威型号"));
        MenuItem Choice(DeviceInfo d, string label) => Models(d)!.Items.OfType<MenuItem>().Single(m => Equals(m.Header, label));
        void Choose(DeviceInfo d, string label) => Choice(d, label).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        if (Models(ew) != null || !ew.IsChargingActive || Models(first)?.Items.Count != 10 || Models(cw)?.Items.Count != 4 ||
            first.LevelText != "3.87V" || service.SetZowieModel(first, "EC1-CW")) throw new Exception("Wrong receiver menu");
        var usb = Device("usb");
        var cable = Device("cable");
        Choose(usb, "EC3-DW");
        Choose(cable, "EC3-CW");
        if (usb.LevelText != "3.97V" || usb.HasLevel || usb.IsChargingActive || usb.StatusText != "充电或已满 · ≈51–100%" ||
            usb.IsFullActive || !cable.StatusText.Contains("USB 供电") || cable.IsChargingActive ||
            usb.DisplayName != "ZOWIE EC3-DW" || cable.DisplayName != "ZOWIE EC3-CW" || cable.LevelText != "57%" ||
            !ew.StatusText.Contains("4.04 V") || service.SetZowieModel(usb, "FK1-DW") ||
            !new HomeCard(new(HomeKind.Device, usb.Id)).Summary.Contains("3.97V"))
            throw new Exception("USB vs radio display");
        var early = source.Read().Single(d => d.Id == usb.Id);
        early.ZowieChargeMode = false;
        service.ApplyEarlyPower([early]);
        if (usb.ZowieChargeMode != false || !usb.StatusText.StartsWith("常规模式")) throw new Exception("Missed USB mode change");
        var fresh = source.Read().Single(d => d.Id == first.Id);
        fresh.IsStale = false;
        fresh.CachedCentivolts = null;
        fresh.BatteryBand = "";
        fresh.Level = 0;
        service.ApplyEarlyPower([fresh]);
        if (first.LevelText != "0%" || first.CachedCentivolts != null || first.IsStale) throw new Exception("Fresh charge retained cache");
        Poll();
        Choose(first, "FK1-DW");
        if (first.LevelText != "3.87V") throw new Exception("Unverified threshold");
        Choose(first, "EC2-DW");
        Choose(second, "FK2-DW");
        Choose(cw, "EC1-CW");
        if (cw.DisplayName != "ZOWIE EC1-CW" || cw.LevelText != "57%" || cw.Charging) throw new Exception("CW status");
        Choose(cw, "EC2-CW");
        Poll();
        var saved = SettingsStore.Load().Clone();
        if (!Choice(first, "EC2-DW").IsChecked || saved.ZowieModels[first.Id] != "EC2-DW" ||
            saved.ZowieModels[second.Id] != "FK2-DW" || saved.ZowieModels[cw.Id] != "EC2-CW" ||
            first.LevelText != "≈中" || second.LevelText != "≈高" || first.HasLevel || first.IsChargingActive)
            throw new Exception("Receiver choices or voltage bands crossed");
        var card = new HomeCard(new(HomeKind.Device, first.Id));
        if (!card.Summary.Contains("≈中") || !card.Summary.Contains("缓存") || !card.Summary.Contains("3.87V"))
            throw new Exception("DW card lost cache provenance " + card.Summary);
        if (!card.Summary.Contains("≈26–50%") || !card.Summary.Contains("有收包记录") ||
            second.StatusText.Contains("有收包记录") || !second.StatusText.Contains("≈51–100%"))
            throw new Exception("Cached ranges and receiver activity must stay separate");
        source.HasTraffic = false;
        Poll();
        if (first.StatusText.Contains("有收包记录") || first.LevelText != "≈中" || !first.IsStale)
            throw new Exception("Missing statistics retained old activity or invalidated the cached voltage");
        if (DrawIcon(first).SequenceEqual(DrawIcon(second))) throw new Exception("DW bands missing from floating icon");
        if (service.SetDisplayName(first, "工作鼠标") != null) throw new Exception("Custom name failed");
        Choose(first, "不指定型号");
        if (first.DisplayName != "工作鼠标" || first.LevelText != "3.87V" || SettingsStore.Load().ZowieModels.ContainsKey(first.Id))
            throw new Exception("Clearing the model must preserve custom name");
        fixture.Settings.Home.Tiles = [new(HomeKind.Device, usb.Id), new(HomeKind.Device, ew.Id)];
        var dock = new DockWindow((_, _) => Task.FromResult<WallpaperContent?>(null),
            () => new(new([], null), new([], null)))
            { ShowActivated = false, ShowInTaskbar = false, ReadDriverApps = () => new() };
        fixture.Set("Dock", dock);
        dock.Show();
        TaskbarEmbeddingChecks.Pump(360);
        var board = (HomeBoard)dock.FindName("HomeGrid");
        var buttons = Descendants(board).OfType<Button>().Where(b => b.Name == "DeviceDpiButton" &&
            b.DataContext is DeviceInfo { IsZowieMouse: true }).ToArray();
        if (buttons.Length < 2 || buttons.Any(b => b.Visibility != Visibility.Collapsed))
            throw new Exception($"Unexpected ZOWIE DPI buttons in card window ({buttons.Length})");
        bool VisibleText(string text) => Descendants(board).OfType<TextBlock>().Any(b => b.IsVisible && b.Text == text);
        bool VisibleStatus(string text) => Descendants(board).OfType<TextBlock>().Any(b => b.IsVisible &&
            b.DataContext == usb && b.Text.Contains(text) && b.ActualHeight > 0 && b.ActualWidth > 0);
        if (!VisibleStatus("充电或已满 · ≈51–100%")) throw new Exception("USB charge mode missing from device card");
        if (!VisibleText("3.97V") || !VisibleText("57%")) throw new Exception("Live card readings missing");
        if (!VisibleText("42000 DPI") || !VisibleText("1600 DPI") || ew.CanChangeDpi || usb.CanChangeDpi)
            throw new Exception("Missing read-only DPI or unexpected write access");
        source.UsbMv = 3780;
        Poll();
        TaskbarEmbeddingChecks.Pump(180);
        if (!VisibleStatus("充电指示 · ≈26–50%") || !VisibleText("3.78V") || usb.HasLevel ||
            usb.IsChargingActive || usb.IsFullActive) throw new Exception("USB indicator treated as actual current");
        source.UsbMv = 3970;
        source.Mode = false;
        Poll();
        TaskbarEmbeddingChecks.Pump(240);
        if (!VisibleStatus("常规模式 · ≈51–100%") || VisibleStatus("充电或已满") || usb.StatusText != "常规模式 · ≈51–100%" || usb.IsChargingActive || usb.IsFullActive ||
            !VisibleText("3.97V") || !VisibleText("1600 DPI")) throw new Exception("Power mode changed at constant voltage");
        source.Y = 26000;
        Poll();
        TaskbarEmbeddingChecks.Pump(240);
        if (!VisibleText("X 1600 / Y 26000 DPI") || usb.CanChangeDpi || VisibleText("1600 DPI"))
            throw new Exception("Independent axes must be visible and read only");
        source.Y = null;
        source.Mode = null;
        Poll();
        if (!usb.StatusText.Contains("充电状态未知")) throw new Exception("Power mode survived missing field");
        source.Mode = true;
        source.DpiReady = false;
        Poll();
        TaskbarEmbeddingChecks.Pump(240);
        if (VisibleText("42000 DPI") || VisibleText("1600 DPI") || !VisibleText("57%") ||
            !VisibleText("3.97V") || !ew.IsChargingActive) throw new Exception("DPI failure affected battery or left old DPI");
        var measure = Descendants(board).OfType<ZowieDpiButton>().Single(b => b.DataContext == usb);
        if (!measure.IsVisible || !VisibleText("测 DPI · 按住移 5 cm") ||
            !first.CanMeasureZowieDpi || !cw.CanMeasureZowieDpi || second.CanMeasureZowieDpi ||
            usb.Dpi > 0 || usb.CanChangeDpi) throw new Exception("Missing/unsafe per-instance measurement");
        foreach (double scale in new[] { 1.0, 1.5, 2.0 })
        {
            if (measure.ActualWidth <= 0 || measure.ActualHeight < 20) throw new Exception("Meter not laid out");
            var raster = new RenderTargetBitmap((int)Math.Ceiling(measure.ActualWidth * scale),
                (int)Math.Ceiling(measure.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            var drawing = new DrawingVisual();
            using (var context = drawing.RenderOpen())
                context.DrawRectangle(new VisualBrush(measure), null, new Rect(measure.RenderSize));
            raster.Render(drawing);
            var pixels = new byte[raster.PixelWidth * raster.PixelHeight * 4];
            raster.CopyPixels(pixels, raster.PixelWidth * 4, 0);
            if (pixels.Distinct().Count() < 8) throw new Exception($"Meter did not render {measure.RenderSize} {scale} {pixels.Distinct().Count()}");
        }
        var hwnd = (System.Windows.Interop.HwndSource)PresentationSource.FromVisual(dock);
        using (var capture = new ZowieDpiCapture(hwnd, "mock-usb", msg => throw new Exception(msg)))
        using (var competing = new ZowieDpiCapture(hwnd, "mock-cw", msg => throw new Exception(msg)))
        {
            if (!capture.Begin() || competing.Begin() || capture.Result() != null)
                throw new Exception("Measurement must be exclusive and require motion");
            capture.Dispose();
            if (!competing.Begin()) throw new Exception("Measurement registration leaked");
        }
        dock.Activate();
        measure.Focus();
        TaskbarEmbeddingChecks.Pump(60);
        void Press(System.Windows.Input.Key key) => measure.RaiseEvent(new System.Windows.Input.KeyEventArgs(
            System.Windows.Input.Keyboard.PrimaryDevice, hwnd, Environment.TickCount, key)
            { RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent });
        Press(System.Windows.Input.Key.Space);
        if (!VisibleText("直移 5 cm 后松开")) throw new Exception("Keyboard measurement did not start");
        Press(System.Windows.Input.Key.Escape);
        if (!VisibleText("测 DPI · 按住移 5 cm")) throw new Exception("Cancel did not restore hint");
        Press(System.Windows.Input.Key.Space);
        source.DpiReady = true;
        Poll();
        TaskbarEmbeddingChecks.Pump(240);
        if (!VisibleText("42000 DPI") || !VisibleText("1600 DPI") || measure.IsVisible || usb.CanMeasureZowieDpi)
            throw new Exception("DPI did not recover");
        using (var release = new ZowieDpiCapture(hwnd, "mock-usb", _ => { }))
            if (!release.Begin()) throw new Exception("DPI recovery left a registration");
        source.Online = false;
        Poll();
        if (first.CanMeasureZowieDpi || cw.CanMeasureZowieDpi || first.LevelText != "—" || second.LevelText != "—" || ew.IsChargingActive || ew.Charging || ew.HasLevel ||
            cable.HasLevel || usb.ZowieChargeMode.HasValue || usb.LevelText != "—" || usb.Millivolts.HasValue || ew.Millivolts.HasValue)
            throw new Exception("Missed scan retained battery or charge");
        TaskbarEmbeddingChecks.Pump(450);
        if (ew.Dpi > 0 || usb.Dpi > 0 || VisibleText("42000 DPI") || VisibleText("1600 DPI"))
            throw new Exception("Card retained old DPI");
        if (VisibleText("3.97V") || VisibleText("57%")) throw new Exception("Card retained old reading");
        dock.Close();
        settings.Close();
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var item in Descendants(child)) yield return item;
        }
    }

    private static byte[] DrawIcon(DeviceInfo mouse)
    {
        var icon = new ReferenceBatteryIcon { StyleName = "plain", DeviceModels = [mouse] };
        icon.Measure(new Size(96, 96));
        icon.Arrange(new Rect(0, 0, 96, 96));
        var image = new RenderTargetBitmap(96, 96, 96, 96, PixelFormats.Pbgra32);
        image.Render(icon);
        var pixels = new byte[96 * 96 * 4];
        image.CopyPixels(pixels, 96 * 4, 0);
        icon.DeviceModels = null;
        return pixels;
    }
}
