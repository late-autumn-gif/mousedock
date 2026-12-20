using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using MouseDock.Controls;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Services.Detection;
using MouseDock.Views;

internal static class Neon75Checks
{
    private sealed class Source : IBatterySource
    {
        public string Key => "offline";
        public string Label => "Neon75 fixture";
        internal bool Sleeping;
        public IEnumerable<DeviceInfo> Read()
        {
            yield return new DeviceInfo
            {
                Id = "neon", Detail = "391D:2A05", Name = "VGN Neon75 Air",
                Connected = true, Kind = DeviceKind.Keyboard, Transport = "2.4G",
                Level = 100, IsStale = Sleeping, IsSleeping = Sleeping
            };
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
        var keyboard = service.Devices.Single();
        fixture.Settings.Home.Tiles = [new(HomeKind.Device, keyboard.Id)];
        var dock = new DockWindow((_, _) => Task.FromResult<WallpaperContent?>(null),
            () => new(new([], null), new([], null)))
            { ShowActivated = false, ShowInTaskbar = false, ReadDriverApps = () => new() };
        fixture.Set("Dock", dock);
        dock.Show();
        try
        {
            void Check(string expected, double opacity)
            {
                service.SaveSelection();
                TaskbarEmbeddingChecks.Pump(360);
                var texts = Descendants(dock).OfType<TextBlock>()
                    .Where(b => b.IsVisible).ToArray();
                if (!texts.Any(b => b.Text == expected && b.Opacity == opacity) ||
                    texts.Any(b => b.Text.Contains("休眠") || b.Text.Contains("已过期")))
                    throw new Exception("Unexpected Neon75 card " + string.Join("|", texts.Select(b => $"{b.Text}@{b.Opacity}")));
            }
            Check("100%", 1);
            source.Sleeping = true;
            Poll();
            Check("100%", .45);
            if (!BatteryService.ApplyPowerReading(keyboard, new(99, false, false, false)))
                throw new Exception("Wake was dropped");
            Check("99%", 1);
            if (BatteryService.ApplyPowerReading(keyboard, new(99, false, false, false)))
                throw new Exception("Identical samples caused a refresh");
            BatteryService.ApplyPowerReading(keyboard, new(99, false, true, false));
            if (keyboard.IsSleeping || !keyboard.IsStale) throw new Exception("Timeout misclassified as sleep");
            BatteryService.ApplyPowerReading(keyboard, new(98, true, false, false));
            if (!keyboard.IsChargingActive) throw new Exception("Charging flag lost");
            BatteryService.ApplyPowerReading(keyboard, new(-1, false, false, true));
            if (keyboard.IsChargingActive) throw new Exception("Stale charging flag");
            Check("98%", .45);
            fixture.Settings.Home.Tiles = [];
            Check("98%", .45);
            BatteryService.ApplyPowerReading(keyboard, new(97, false, false, false));
            Check("97%", 1);
            source.Sleeping = false;
            service.CancelRecognition(keyboard);
            if (keyboard.IsSleeping || keyboard.HasLevel) throw new Exception("Disabled keyboard retained reading");
        }
        finally { dock.Close(); }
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
}
