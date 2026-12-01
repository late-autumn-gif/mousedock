using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using MouseDock.Controls;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Views;

internal static class InteractionMotionChecks
{
    internal static void SelectionAndTilt()
    {
        var grid = new FluidSelectionGrid { Width = 240, Height = 36, Columns = 3, Fill = Brushes.CadetBlue };
        var choices = Enumerable.Range(0, 3).Select(i => new RadioButton { Content = i.ToString(), GroupName = "Motion" }).ToArray();
        foreach (var choice in choices) grid.Children.Add(choice);
        choices[0].IsChecked = true;
        var window = new Window { Content = grid, ShowActivated = false, ShowInTaskbar = false, Left = -2400 };
        try
        {
            window.Show();
            window.UpdateLayout();
            var highlight = (DependencyProperty)typeof(FluidSelectionGrid)
                .GetField("HighlightProperty", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            double left = ((Rect)grid.GetValue(highlight)).Left;
            choices[1].IsChecked = true;
            if (SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast)
            {
                TaskbarEmbeddingChecks.Pump(95);
                double inFlight = ((Rect)grid.GetValue(highlight)).Left;
                Require(inFlight > left && inFlight < left + 80, "The selection highlight jumped instead of moving.");
            }
            TaskbarEmbeddingChecks.Pump(290);
            Require(Math.Abs(((Rect)grid.GetValue(highlight)).Left - left - 80) < 1, "The selection missed its destination.");

            var motion = new HoverCardMotion();
            var area = new Rect(0, 0, 420, 220);
            var content = new Rect(15, 13, 390, 194);
            motion.Follow(new Point(402, 201));
            var transform = motion.ContentTransform(area, content, motion.Strength);
            if (SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast)
                Require(Math.Abs(transform.M12) + Math.Abs(transform.M21) > .01,
                    "The card content stayed flat while its edge moved.");
            motion.Leave();
            TaskbarEmbeddingChecks.Pump(235);
            Require(motion.ContentTransform(area, content, motion.Strength).IsIdentity, "The card did not return to neutral.");
        }
        finally { window.Close(); }
    }

    internal static void RemovedWaterStyle()
    {
        var previous = SettingsStore.TestDirectory;
        SettingsStore.TestDirectory = System.IO.Path.GetFullPath("artifacts/removed-water-style");
        try
        {
            SettingsStore.Save(new AppSettings { IconStyle = "water", TaskbarStyle = "water", EdgeStyle = "WATER" });
            var loaded = SettingsStore.Load();
            Require(loaded.IconStyle == "ring" && loaded.TaskbarStyle == "ring" && loaded.EdgeStyle == "ring",
                "A saved water style did not fall back to the default ring.");
            Require(!IconWindow.StyleChoices.Any(s => s.Item1 == "water") &&
                !TaskbarBatteryStrip.Styles(false).Any(s => s.Id == "water") &&
                !TaskbarBatteryStrip.Styles(true).Any(s => s.Id == "water") &&
                TaskbarBatteryStrip.NormalizeStyle("water") == "ring", "A display surface still offers the water style.");
            SettingsStore.Save(new AppSettings { IconStyle = "water", TaskbarStyle = "card", EdgeStyle = "pill" });
            loaded = SettingsStore.Load();
            Require(loaded.IconStyle == "ring" && loaded.TaskbarStyle == "card" && loaded.EdgeStyle == "pill",
                "Migrating the removed icon style affected other choices.");
        }
        finally { SettingsStore.TestDirectory = previous; }
    }

    internal static void RefreshArc()
    {
        using var fixture = new AppearanceFixture();
        using var scanGate = new ManualResetEventSlim();
        using var service = new BatteryService(fixture.Settings, new BlockingSource(scanGate), false);
        fixture.Set("Battery", service);
        var dock = new DockWindow { ShowActivated = false, ShowInTaskbar = false, Left = -2400 };
        fixture.Set("Dock", dock);
        dock.Show();
        var button = (Button)dock.FindName("RefreshDevicesButton");
        var arc = (Grid)dock.FindName("RefreshSpinner");
        try
        {
            _ = dock.Dispatcher.BeginInvoke(() => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
            TaskbarEmbeddingChecks.Pump(125);
            Require(arc.IsVisible, "The refresh arc disappeared before the scan completed.");
            if (SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast)
                Require(Math.Abs(((RotateTransform)arc.RenderTransform).Angle) > 2, "The refresh arc did not rotate.");
            scanGate.Set();
            for (int i = 0; i < 30 && arc.IsVisible; i++) TaskbarEmbeddingChecks.Pump(40);
            Require(!arc.IsVisible, "The refresh arc stayed visible after the scan settled.");
        }
        finally { scanGate.Set(); }
    }

    private sealed class BlockingSource(ManualResetEventSlim gate) : IBatterySource
    {
        public string Key => "json";
        public string Label => "Refresh fixture";
        public IEnumerable<DeviceInfo> Read()
        {
            gate.Wait(TimeSpan.FromSeconds(3));
            return [];
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
