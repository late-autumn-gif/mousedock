using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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

    internal static void WaterOrb()
    {
        var device = new DeviceInfo { Name = "Preview", Kind = DeviceKind.Mouse, Level = -1 };
        var strip = new TaskbarBatteryStrip([device], "water", true, false, Brushes.White, 20);
        var window = new Window { Content = strip, ShowActivated = false, ShowInTaskbar = false, Left = -2400 };
        try
        {
            window.Show();
            window.UpdateLayout();
            var number = Descendants<TextBlock>(strip).Single(t => t.Name == "BatteryNumber");
            var orb = Descendants<BatteryOrb>(strip).Single();
            Require(strip.StyleName == "water" && orb.Level == -1 && number.Text == "—", "Unknown water volume became a reading.");
            device.Level = 0;
            Require(number.Text == "0" && orb.Level == 0, "A real zero was lost.");
            device.Level = 56;
            TaskbarEmbeddingChecks.Pump(500);
            var a = Bitmap(orb);
            TaskbarEmbeddingChecks.Pump(320);
            var b = Bitmap(orb);
            int filledPixel = (31 * (int)orb.ActualWidth + 18) * 4;
            Require(b[filledPixel + 3] is > 145 and < 255 && b[filledPixel + 1] > b[filledPixel + 2] + 40,
                "The water fill lost its transparent cyan color.");
            if (SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast)
                Require(!a.SequenceEqual(b), "A visible partial water orb did not ripple.");
            device.Level = 100;
            TaskbarEmbeddingChecks.Pump(500);
            var full = Bitmap(orb);
            TaskbarEmbeddingChecks.Pump(130);
            Require(number.Text == "100" && !full.SequenceEqual(b) && full.SequenceEqual(Bitmap(orb)), "A full water orb did not settle.");
            window.Hide();
            device.Level = -1;
            Require(number.Text == "—", "The old reading survived a transition to unknown.");
        }
        finally { window.Close(); }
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

    private static byte[] Bitmap(FrameworkElement element)
    {
        var image = new RenderTargetBitmap((int)element.ActualWidth, (int)element.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        image.Render(element);
        var bytes = new byte[image.PixelWidth * image.PixelHeight * 4];
        image.CopyPixels(bytes, image.PixelWidth * 4, 0);
        return bytes;
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T wanted) yield return wanted;
            foreach (var descendant in Descendants<T>(child)) yield return descendant;
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
