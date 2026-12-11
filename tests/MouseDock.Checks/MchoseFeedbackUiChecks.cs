using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Services.Detection;
using MouseDock.Views;

internal static class MchoseFeedbackUiChecks
{
    internal static void Run(string? report = null, string? output = null)
    {
        var reading = Replay(report);
        bool rejectedFull = reading.Status == "unverified-full";
        if (reading.Percent == null && !rejectedFull)
            throw new Exception("Keyboard report could not be replayed: " + reading.Status);
        using var fixture = new AppearanceFixture();
        // Exercise the real polling/selection collection path, not direct VisibleDevices insertion.
        var source = new ReportedSource();
        using var service = new BatteryService(fixture.Settings, source, false);
        fixture.Set("Battery", service);
        DeviceInfo Keyboard() => service.Devices.Single(d => d.Id == "reported-keyboard");
        void SeedFull()
        {
            source.Level = 100;
            source.Charging = source.RejectedFull = false;
            Wait(service.PollAsync());
            if (Keyboard().Level != 100 || Keyboard().IsStale) throw new Exception("100% cache fixture was not seeded");
        }
        void PollReading()
        {
            source.Level = reading.Percent ?? -1;
            source.Charging = reading.Charging == true;
            source.RejectedFull = rejectedFull;
            Wait(service.PollAsync());
            if (Keyboard().Level != source.Level || Keyboard().IsStale)
                throw new Exception("Polling kept an obsolete keyboard battery value");
        }
        if (rejectedFull)
        {
            SeedFull();
            PollReading();
            // Reconnect exercises the separate last-known cache used when no live device card exists.
            SeedFull();
            source.Connected = false;
            Wait(service.PollAsync());
            if (service.Devices.Any(d => d.Id == "reported-keyboard")) throw new Exception("Keyboard did not disconnect");
            source.Connected = true;
        }
        PollReading();
        var device = Keyboard();
        var headset = service.Devices.Single(d => d.Id == "reported-v9");
        if (service.VisibleDevices.Count != 2 || !device.IsDisplayEligible || !headset.IsDisplayEligible)
            throw new Exception("Polling or default selection lost a reported device");
        var window = new DockWindow { ShowActivated = false, Left = -2000 };
        fixture.Set("Dock", window);
        window.Show(); window.ApplyTheme(MouseDock.App.Theme, false); window.UpdateLayout();
        window.BeginAnimation(UIElement.OpacityProperty, null); window.Opacity = 1;
        window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Render);
        IEnumerable<TextBlock> Texts(DependencyObject element)
        {
            if (element is TextBlock text) yield return text;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
                foreach (var child in Texts(VisualTreeHelper.GetChild(element,i))) yield return child;
        }
        var pct = Texts(window).Single(t => t.Name == "Pct" && t.DataContext == device);
        string expected = reading.Percent is int percent ? percent + "%" : "—";
        if (!pct.IsVisible || pct.Opacity <= 0 || pct.Text != device.LevelText || pct.Text != expected)
            throw new Exception("The normal keyboard card did not show the replay result");
        if (device.Charging != (reading.Charging == true)) throw new Exception("The card changed the replayed charging state");
        var unknown = Texts(window).Single(t => t.Name == "Pct" && t.DataContext == headset);
        if (!unknown.IsVisible || unknown.Text != "—")
            throw new Exception("Unknown V9 battery hid the device instead of showing a dash");
        if (output != null)
        {
            var root = (FrameworkElement)window.Content;
            var bmp = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth), (int)Math.Ceiling(root.ActualHeight),96,96,PixelFormats.Pbgra32);
            bmp.Render(root); var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bmp));
            using var file = File.Create(output); png.Save(file);
        }
        Console.WriteLine($"Captured keyboard response -> BatteryService.PollAsync -> selection -> visible card: {pct.Text}; charging={device.Charging}; V9 unavailable -> {unknown.Text}");
    }

    private static BatteryReplay.Result Replay(string? report)
    {
        const string protocol = "ExtraKeyboard:MchoseBy";
        if (report != null)
        {
            using var zip = ZipFile.OpenRead(report);
            using var stream = zip.GetEntry(BatteryReplay.EntryName)!.Open();
            var capture = JsonSerializer.Deserialize<BatteryReplay.Capture>(stream)!;
            return BatteryReplay.Replay(capture.Queries.Single(q => q.Protocol == protocol), capture.Collections);
        }

        var frame = Convert.FromHexString("134A0100026401000000000000000000000000C5");
        var trace = new BatteryReplay.Trace();
        for (int i = 0; i < 2; i++)
        {
            trace.Add("keyboard-output", true, raw: KeyboardExpansionMchoseBy.Request(20), keep: true);
            trace.Add("keyboard-input", true, raw: frame, keep: true);
        }
        var collection = new BatteryReplay.Collection("keyboard", 1, 0x41E4, 0x2001, "MCHOSE 2.4G Wireless",
            0xFF02, 2, 20, 20, 0, false, false, InterfaceLabel: "MI_01/COL_01", UsbRevision: 0x3001,
            ReportIds: "IN[13] OUT[13] FEATURE[]");
        return BatteryReplay.Replay(new("keyboard", 1, protocol, "Online", null, 100, trace.Snapshot()), [collection]);
    }

    private sealed class ReportedSource : IBatterySource
    {
        public string Key => "reported-offline";
        public string Label => "Reported offline input";
        private readonly AutoDetectSource source = new();
        internal int Level = -1;
        internal bool Connected = true;
        internal bool Charging, RejectedFull;
        public IEnumerable<DeviceInfo> Read() => source.UpdateFromDetection(new()
        {
            new() { Id = "reported-keyboard", Name = "MCHOSE 2.4G Wireless", Kind = DeviceKind.Keyboard,
                Connected = Connected, Level = Level, Charging = Charging,
                Detail = "41E4:2001", HandledBy = HandledBy.ExtraKeyboard,
                Note = RejectedFull ? KeyboardExpansionMchoseBy.UnconfirmedFullDiagnostic : "" },
            // The supplied V9 report has no battery input. Never fabricate its percentage.
            new() { Id = "reported-v9", Name = "MCHOSE V9 PRO", Kind = DeviceKind.Headset, Connected = true, Level = -1 }
        });
    }

    internal static void Wait(Task task)
    {
        if (!task.IsCompleted)
        {
            var frame = new DispatcherFrame();
            var dispatcher = Dispatcher.CurrentDispatcher;
            var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            timeout.Tick += (_, _) => frame.Continue = false;
            timeout.Start();
            task.ContinueWith(_ => dispatcher.BeginInvoke(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            timeout.Stop();
        }
        if (!task.IsCompleted) throw new TimeoutException("Offline service polling did not finish");
        task.GetAwaiter().GetResult();
    }
}
