using System.Diagnostics;
using System.IO;
using System.Windows.Interop;
using MouseDock.Services.Detection;
using MouseDock.Views;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;
using MouseDock.Models;
using MouseDock.Services;

internal static class PowerEventChecks
{
    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageW(IntPtr hwnd, int message, IntPtr code, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    private sealed class Source : IBatterySource
    {
        public string Key => "offline";
        public string Label => "Power events";
        internal bool Charging;
        internal int Calls;
        public IEnumerable<DeviceInfo> Read()
        {
            Interlocked.Increment(ref Calls);
            yield return new DeviceInfo { Id = "test", Detail = "3837:1018", Kind = DeviceKind.Mouse,
                Name = "MCHOSE A7 V3 Pro", Connected = true, Transport = "2.4G", Level = 39, Charging = Charging };
        }
    }

    // 手动、限时、仅查询已确认的 A7 接收器。日志不保存设备路径及原始报文。
    internal static int Watch()
    {
        const string product = VendorProtocol.A7V3ProProduct;
        var channels = HidDiscovery.EnumerateDpiChannels(0x3837, 0x1018).Where(c =>
        {
            HidInventory.ParsePath(c.Path, out _, out _, out string label);
            return InstanceScope.MatchesUsbInstance(c.InstanceId, c.Path, c.Vid, c.Pid) &&
                VendorProtocol.AllowsA7V3ProReports(c.Vid, c.Pid, product, label,
                    c.Signature.InputIds, c.Signature.OutputIds);
        }).ToArray();
        if (channels.Length != 1) return 1;
        var channel = channels[0];
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        using var fixture = new AppearanceFixture();
        var device = new DeviceInfo { Name = product, RawName = product, Kind = DeviceKind.Mouse, Id = "watch",
            Detail = "3837:1018", Connected = true, RecognitionEnabled = true, Level = -1 };
        fixture.Battery.VisibleDevices.Clear();
        fixture.Battery.VisibleDevices.Add(device);
        fixture.Settings.Home.Tiles = [];
        var dock = new DockWindow((_, _) => Task.FromResult<WallpaperContent?>(null),
            () => new(new([], null), new([], null)))
            { ShowActivated = false, ShowInTaskbar = false, ReadDriverApps = () => new() };
        fixture.Set("Dock", dock);
        dock.Show();
        TaskbarEmbeddingChecks.Pump(400);
        var window = HwndSource.FromHwnd(new WindowInteropHelper(dock).Handle);
        string logPath = Path.Combine(SettingsStore.Dir, "a7-power-watch.log");
        Directory.CreateDirectory(SettingsStore.Dir);
        void Log(string line) => File.AppendAllText(logPath, $"{DateTime.Now:HH:mm:ss.fff} {line}\n");
        window.AddHook((IntPtr h, int msg, IntPtr code, IntPtr data, ref bool handled) =>
        {
            if (msg == 0x219) Log($"device-change {code}");
            return IntPtr.Zero;
        });
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(225) };
        bool busy = false;
        timer.Tick += async (_, _) =>
        {
            if (busy) return;
            busy = true;
            var elapsed = Stopwatch.StartNew();
            var result = await Task.Run(() =>
            {
                using var scope = InstanceScope.Enter(channel.InstanceId);
                return VendorProtocol.ReadModernPower(channel.Path, channel.Pid);
            });
            if (result is { Level: >= 0, ChargingKnown: true })
            {
                bool changed = BatteryService.ApplyPowerReading(device, new(result.Level, result.Charging, false, false));
                if (changed)
                {
                    dock.RefreshDevices();
                    await Dispatcher.Yield(DispatcherPriority.ContextIdle);
                }
                Log($"level={result.Level} charging={result.Charging} changed={changed} elapsed={elapsed.ElapsedMilliseconds}");
            }
            else Log($"unavailable elapsed={elapsed.ElapsedMilliseconds}");
            busy = false;
        };
        timer.Start();
        TaskbarEmbeddingChecks.Pump(90000);
        timer.Stop();
        TaskbarEmbeddingChecks.Pump(400);
        dock.Close();
        return 0;
    }

    internal static void Run()
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        try
        {
            var source = new Source();
            using var service = new BatteryService(new AppSettings(), source, false);
            MchoseFeedbackUiChecks.Wait(service.PollAsync());
            var device = service.Devices.Single();
            var clock = new Stopwatch();
            long updated = -1;
            service.Refreshed += (_, _) => updated = clock.ElapsedMilliseconds;
            using var listener = new DeviceChangeListener(service);
            if (IsWindowVisible(listener.Handle)) throw new Exception("Hotplug listener was visible");
            foreach (var code in new[] { 7, 0x8004, 0x8000, 7 })
            {
                source.Charging = !source.Charging;
                int before = source.Calls;
                updated = -1;
                clock.Restart();
                for (int i = 0; i < 8; i++) SendMessageW(listener.Handle, 0x219, code, 0);
                TaskbarEmbeddingChecks.Pump(510);
                Console.WriteLine($"charging={source.Charging}, message to refresh={updated}ms");
                if (device.IsChargingActive != source.Charging || updated is < 0 or > 500 || source.Calls != before + 1)
                    throw new Exception("Device changes were missed, duplicated or delayed");
            }
            var correct = source.Read().Single();
            correct.Charging = true;
            correct.IsStale = true;
            service.ApplyEarlyPower([correct]);
            if (device.IsChargingActive) throw new Exception("Stale reading accepted");
            correct.IsStale = false;
            correct.Id = "other";
            service.ApplyEarlyPower([correct]);
            if (device.IsChargingActive) throw new Exception("Wrong device accepted");
            correct.Id = device.Id;
            service.ApplyEarlyPower([correct]);
            if (!device.IsChargingActive) throw new Exception("Validated early charging state lost");
            BatteryService.ApplyPowerReading(device, new(40, false, false, false));
            if (device.IsChargingActive || device.Level != 40) throw new Exception("Unplug not reflected");
            source.Charging = true;
            SendMessageW(listener.Handle, 0x219, 7, 0);
            service.Dispose();
            TaskbarEmbeddingChecks.Pump(100);
            if (device.IsChargingActive) throw new Exception("Late update after disposal");
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }
}
