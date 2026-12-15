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
        public IEnumerable<DeviceInfo> Read()
        {
            if (!Online) yield break;
            foreach (string id in new[] { "dw1", "dw2", "cw", "ew" })
            {
                bool dw = id.StartsWith("dw");
                yield return new DeviceInfo
                {
                    Id = id,
                    Connected = true,
                    Kind = DeviceKind.Mouse,
                    Name = id == "ew" ? ZowieProtocol.EwModel : "ZOWIE",
                    Transport = "2.4G",
                    HandledByLabel = nameof(HandledBy.ExtraMouse),
                    PeripheralConfirmed = true,
                    Detail = dw ? "04A5:800A" : id == "cw" ? "04A5:8006" : "04A5:8020",
                    Level = dw ? -1 : 57,
                    Charging = id == "ew",
                    IsStale = dw,
                    CachedCentivolts = dw ? 388 : null,
                    BatteryBand = dw ? "3.88V" : ""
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
        if (Models(ew) != null || !ew.IsChargingActive || Models(first)?.Items.Count != 8 || Models(cw)?.Items.Count != 3 ||
            first.LevelText != "3.88V" || service.SetZowieModel(first, "EC1-CW")) throw new Exception("Wrong receiver menu");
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
        if (!card.Summary.Contains("≈中") || !card.Summary.Contains("缓存") || !card.Summary.Contains("3.88V"))
            throw new Exception("DW card lost cache provenance " + card.Summary);
        if (DrawIcon(first).SequenceEqual(DrawIcon(second))) throw new Exception("DW bands missing from floating icon");
        if (service.SetDisplayName(first, "工作鼠标") != null) throw new Exception("Custom name failed");
        Choose(first, "不指定型号");
        if (first.DisplayName != "工作鼠标" || first.LevelText != "3.88V" || SettingsStore.Load().ZowieModels.ContainsKey(first.Id))
            throw new Exception("Clearing the model must preserve custom name");
        source.Online = false;
        Poll();
        if (first.LevelText != "—" || second.LevelText != "—" || ew.IsChargingActive)
            throw new Exception("Missed scan retained battery or charge");
        settings.Close();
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
