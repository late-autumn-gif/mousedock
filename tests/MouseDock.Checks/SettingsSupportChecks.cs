using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Views;

internal static class SettingsSupportChecks
{
    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    private static void Click(Button button)
    {
        Require(button.IsVisible && button.IsEnabled, "Button unavailable: " + button.Name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        TaskbarEmbeddingChecks.Pump(100);
    }

    private static void Escape(Window window)
    {
        window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, Key.Escape)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        TaskbarEmbeddingChecks.Pump(60);
    }

    private static void Capture(Window window, string name)
    {
        var root = (FrameworkElement)window.Content;
        var image = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth), (int)Math.Ceiling(root.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        if (window is SettingsWindow)
            image.Render(root);
        else
        {
            var drawing = new DrawingVisual();
            using (var context = drawing.RenderOpen())
            {
                context.DrawRectangle(window.Background, null, new Rect(root.RenderSize));
                context.DrawRectangle(new VisualBrush(root), null, new Rect(root.RenderSize));
            }
            image.Render(drawing);
        }
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        Directory.CreateDirectory("artifacts/support");
        using var file = File.Create($"artifacts/support/{name}.png");
        encoder.Save(file);
    }

    internal static void Run()
    {
        using var fixture = new AppearanceFixture();
        var mouse = new DeviceInfo { Name = "MCHOSE A7 V3 Pro", Id = "test-mouse", Kind = DeviceKind.Mouse, Level = 45, Transport = "2.4G" };
        fixture.Battery.Devices.Add(mouse);
        foreach (var device in new DeviceInfo?[] { null, mouse })
        {
            using var menu = (System.Windows.Forms.ContextMenuStrip)typeof(MouseDock.App)
                .GetMethod("CreateTrayMenu", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [device])!;
            var labels = menu.Items.Cast<System.Windows.Forms.ToolStripItem>().Select(i => i.Text).ToArray();
            Require(labels.Contains("管理设备…") && !labels.Any(x => x?.Contains("DPI") == true || x?.Contains("修改名称") == true), "Tray actions");
        }

        var window = new SettingsWindow { ShowActivated = false, ShowInTaskbar = false };
        int attempts = 0, pages = 0;
        var pending = new TaskCompletionSource<bool>();
        window.TryProjectStar = () => ++attempts == 1 ? Task.FromResult(false) : pending.Task;
        window.OpenProjectPage = () => { pages++; return true; };
        try
        {
            window.Show();
            window.SelectSection("help");
            foreach (var mode in new[] { "light", "dark" })
            {
                var theme = ReferenceThemes.Resolve("rose", mode);
                fixture.Set("Theme", theme);
                window.ApplyTheme(theme, false);
                TaskbarEmbeddingChecks.Pump(260);
                Require(window.FindName("BtnFeedback") == null && Equals(window.StarButton.Content, "🌟star") &&
                    window.BtnAbout.IsVisible && window.BtnReport.IsVisible, "Help page actions");
                Capture(window, "help-" + mode);
                Click(window.DonateButton);
                Require(window.SupportCaption.Text == "觉得好用的话可以支持一下作者吗，谢谢喵~ciallo~" &&
                    window.DonationCodes.IsVisible && !window.GroupCode.IsVisible && !window.SettingsBody.IsEnabled, "Two-code view");
                Capture(window, "support-" + mode);
                foreach (var (button, image, hash) in new[]
                {
                    (window.PaymentButton, window.PaymentImage, "8099B40655F3C7007BB9D026CF1970C75723B1D06BE6136DA682B0E96A134E72"),
                    (window.ThanksButton, window.ThanksImage, "B4E2EA0D09CA54AC6756CA76958CCFC30FA2224D62AA942234BACA5C408BD3B8")
                })
                {
                    using var file = Application.GetResourceStream(((BitmapImage)image.Source).UriSource).Stream;
                    Require(Convert.ToHexString(SHA256.HashData(file)) == hash && image.Stretch == Stretch.Uniform &&
                        image.ActualWidth >= 155 && image.ActualHeight >= 155, "Incorrect or clipped original: " + button.Name);
                    Click(button);
                    Require(window.ZoomedImage.Source == image.Source && window.ZoomedCode.IsVisible &&
                        window.ZoomedImage.ActualHeight > 285, "Zoomed code is too small");
                    Capture(window, $"zoom-{button.Name}-{mode}");
                    if (button == window.PaymentButton) Escape(window);
                    else Click(window.ZoomedCode);
                    Require(window.DonationCodes.IsVisible && !window.ZoomedCode.IsVisible, "Back to both codes");
                }
                Escape(window);
                Require(window.IsVisible && window.SettingsBody.IsEnabled && window.ThanksImage.Source == null, "Escape should close only overlay");
                Click(window.GroupButton);
                Require(window.GroupCode.Source != null && !window.DonationCodes.IsVisible && window.SupportCaption.Text.Contains("148894057"), "QQ group");
                Click(window.CloseSupportButton);

                bool notices = false;
                window.Dispatcher.InvokeAsync(() =>
                {
                    var about = window.OwnedWindows.OfType<AboutWindow>().Single();
                    Capture(about, "about-" + mode);
                    about.Dispatcher.InvokeAsync(() =>
                    {
                        var license = about.OwnedWindows.OfType<Window>().Single();
                        var text = ((TextBox)license.Content).Text;
                        notices = text.Contains("MouseDock") && text.Contains("Simple Icons") && text.Contains("Jint");
                        license.Close();
                    }, DispatcherPriority.ApplicationIdle);
                    about.Licenses.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    about.Done.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if (about.IsVisible) about.Close();
                }, DispatcherPriority.ApplicationIdle);
                Click(window.BtnAbout);
                Require(notices, "Embedded license resources missing");
                var devices = new[] { mouse, new DeviceInfo { Name = "VGN Neon75 Air", Id = "test-keyboard", Transport = "2.4G", Kind = DeviceKind.Keyboard } };
                window.Dispatcher.InvokeAsync(() =>
                {
                    var picker = window.OwnedWindows.OfType<ReportDevicePicker>().Single();
                    Capture(picker, "picker-" + mode);
                    picker.ChargingTest.IsChecked = true;
                    picker.Start.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }, DispatcherPriority.ApplicationIdle);
                var chosen = ReportDevicePicker.Pick(window, devices, out var canceled, out var charging);
                Require(!canceled && charging && chosen == mouse, "Incorrect default report target");
                window.Width = window.MinWidth;
                window.Height = window.MinHeight;
            }
            Require(attempts == 0 && pages == 0, "Star must be opt-in");
            Click(window.StarButton);
            Require(pages == 1 && window.StarButton.IsEnabled && window.StarStatus.Text.Contains("项目页"), "Browser is not success");
            Click(window.StarButton);
            window.StarButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(!window.StarButton.IsEnabled && attempts == 2, "Duplicate submission");
            pending.SetResult(true);
            TaskbarEmbeddingChecks.Pump(180);
            Require(Equals(window.StarButton.Content, "已标星") && window.StarButton.ContentTemplate == null &&
                !window.StarButton.IsEnabled && pages == 1, "Star success view");

            window.Dispatcher.InvokeAsync(() => window.OwnedWindows.OfType<ReportDevicePicker>().Single().Close(), DispatcherPriority.ApplicationIdle);
            Require(ReportDevicePicker.Pick(window, [], out var cancel, out var cable) == null && cancel && !cable, "Cancel empty report");
            window.SelectSection("devices");
            TaskbarEmbeddingChecks.Pump(280);
            Require(window.RefreshDevicesButton.Content is System.Windows.Shapes.Path &&
                AutomationProperties.GetName(window.RefreshDevicesButton) == "立即刷新", "Icon-only refresh");
            Capture(window, "devices");
            window.SelectSection("appearance");
            TaskbarEmbeddingChecks.Pump(260);
            window.EditBackgroundButton.BringIntoView();
            TaskbarEmbeddingChecks.Pump(150);
            Capture(window, "appearance");
            Click(window.DonateButton);
            window.Hide();
            Require(window.PaymentImage.Source == null && window.SettingsBody.IsEnabled, "Hidden QR images must be released");
        }
        finally { window.Close(); }

        var command = ProjectStar.Command();
        Require(!command.UseShellExecute && command.CreateNoWindow && !command.Environment.ContainsKey("GH_TOKEN") &&
            !command.Environment.ContainsKey("GITHUB_TOKEN") && command.ArgumentList.SequenceEqual(new[] { "api", "--hostname", "github.com",
            "--method", "PUT", "--silent", "user/starred/late-autumn-gif/mousedock" }), "Unexpected GitHub CLI invocation");
        int launches = 0;
        bool Open() { launches++; return true; }
        Require(ProjectStar.RunAsync(() => Task.FromResult(true), Open).Result == ProjectStar.Result.Starred && launches == 0, "Star success");
        Require(ProjectStar.RunAsync(() => Task.FromResult(false), Open).Result == ProjectStar.Result.Opened && launches == 1, "Browser fallback");
        Require(ProjectStar.RunAsync(() => throw new IOException(), () => false).Result == ProjectStar.Result.Failed, "No false success");
    }
}
