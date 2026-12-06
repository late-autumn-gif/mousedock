using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Views;

internal static class DockAudioCapture
{
    private sealed record Capture(BitmapSource Bitmap, Rect ScreenBounds);

    internal static void Run(string destination)
    {
        using var fixture = new AppearanceFixture();
        fixture.Battery.VisibleDevices.Clear();
        fixture.Battery.VisibleDevices.Add(new DeviceInfo
        {
            Id = "preview-headset", Name = "Air Plus Pro3", ConfirmedModel = "Air Plus Pro3",
            Kind = DeviceKind.Headset, Transport = "蓝牙 LE", Level = 86, Connected = true
        });
        var outputs = new WindowsAudioRouting.Endpoint[]
        {
            new("headset", "耳机 (Air Plus Pro3)") { FormFactor = 3 },
            new("speaker", "扬声器 (Realtek(R) Audio)") { FormFactor = 1, IsOnboardSpeaker = true },
            new("hdmi", "显示器 (HDMI)") { FormFactor = 9 },
            new("usb", "扬声器 (USB Audio)") { FormFactor = 1 }
        };
        var inputs = new WindowsAudioRouting.Endpoint[]
        {
            new("headset-mic", "麦克风 (Air Plus Pro3)") { FormFactor = 5 },
            new("array", "麦克风阵列 (Realtek(R) Audio)") { FormFactor = 4 },
            new("usb-mic", "麦克风 (USB Audio)") { FormFactor = 4 }
        };
        var dock = new DockWindow(new WallpaperEngineSource().ReadAsync,
            () => new(new(outputs, "headset"), new(inputs, "headset-mic")))
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = 160, Top = 100, ShowInTaskbar = false
        };
        fixture.Set("Dock", dock);
        dock.Show();
        TaskbarEmbeddingChecks.Pump(600);
        var card = (FrameworkElement)dock.Content;
        var outputButton = FindButton(card, "OutputDevicesButton");
        var inputButton = FindButton(card, "InputDevicesButton");
        var closed = new[] { Render(card) };
        var output = Expanded(outputButton, card);
        var input = Expanded(inputButton, card);
        var bounds = closed.Concat(output).Concat(input).Select(capture => capture.ScreenBounds)
            .Aggregate(Rect.Union);
        bounds.Inflate(18, 18);

        Directory.CreateDirectory(destination);
        Save(Path.Combine(destination, "dock-01-closed.png"), closed, bounds);
        Save(Path.Combine(destination, "dock-02-output-devices.png"), output, bounds);
        Save(Path.Combine(destination, "dock-03-input-devices.png"), input, bounds);
    }

    private static Button FindButton(DependencyObject root, string name) =>
        Descendants(root).OfType<Button>().Single(button => button.Name == name && button.IsVisible);

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Descendants(VisualTreeHelper.GetChild(root, i))) yield return child;
    }

    private static Capture[] Expanded(Button button, FrameworkElement card)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
        for (int i = 0; i < 50 && !IsReady(button.ContextMenu); i++) TaskbarEmbeddingChecks.Pump(40);
        if (!IsReady(button.ContextMenu)) throw new InvalidOperationException($"Menu did not open: {button.Name}");
        var menu = button.ContextMenu!;
        try
        {
            TaskbarEmbeddingChecks.Pump(200);
            return [Render(card), Render(menu)];
        }
        finally
        {
            menu.IsOpen = false;
            TaskbarEmbeddingChecks.Pump(160);
        }
    }

    private static bool IsReady(ContextMenu? menu) =>
        menu is { IsOpen: true } && menu.Items.OfType<MenuItem>().Any(item => item.IsChecked);

    private static Capture Render(FrameworkElement element)
    {
        element.UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(element);
        int width = (int)Math.Ceiling(element.ActualWidth * dpi.DpiScaleX);
        int height = (int)Math.Ceiling(element.ActualHeight * dpi.DpiScaleY);
        var bitmap = new RenderTargetBitmap(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(element);
        bitmap.Freeze();
        var origin = element.PointToScreen(new Point());
        return new(bitmap, new Rect(origin.X, origin.Y, width, height));
    }

    private static void Save(string file, Capture[] captures, Rect bounds)
    {
        var canvas = new DrawingVisual();
        using (var dc = canvas.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(235, 236, 241)), null, new Rect(bounds.Size));
            foreach (var capture in captures)
            {
                var placement = capture.ScreenBounds;
                placement.Offset(-bounds.X, -bounds.Y);
                dc.DrawImage(capture.Bitmap, placement);
            }
        }
        var frame = new RenderTargetBitmap((int)Math.Ceiling(bounds.Width), (int)Math.Ceiling(bounds.Height), 96, 96, PixelFormats.Pbgra32);
        frame.Render(canvas);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(frame));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }
}
