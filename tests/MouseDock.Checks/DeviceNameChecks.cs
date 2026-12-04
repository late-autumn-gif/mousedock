using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MouseDock.Controls;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Views;

internal static class DeviceNameChecks
{
    internal static void Run()
    {
        using var fixture = new AppearanceFixture();
        string? previousPath = SettingsStore.TestDirectory;
        string folder = Path.Combine(Path.GetDirectoryName(previousPath)!, "name-" + Guid.NewGuid().ToString("N"));
        SettingsStore.TestDirectory = folder;
        string blocker = Path.Combine(folder, "blocked");
        var first = new DeviceInfo { Id = "instance-test-a", Name = "ATK U2 Ultra", ConfirmedModel = "ATK U2 Ultra",
            RawName = "Wireless mouse 8k dongle", DetectionIds = ["instance-shared-receiver"] };
        var second = new DeviceInfo { Id = "instance-test-b", Name = first.Name, DetectionIds = first.DetectionIds };
        fixture.Battery.Devices.Add(first);
        fixture.Battery.Devices.Add(second);
        try
        {
            var menu = DeviceActions.CreateMenu(first, fixture.Battery);
            Require(menu.Items.OfType<MenuItem>().Any(item => Equals(item.Header, "修改名称…")), "device menu has a rename action");
            var name = new TextBlock { DataContext = first };
            name.SetBinding(TextBlock.TextProperty, new Binding(nameof(DeviceInfo.DisplayName)));

            using var scope = new SettingsPreview(fixture);
            var rename = scope.FindActions();
            Require(rename.Length == 2 && rename.All(button => button.IsVisible && button.ActualHeight >= 28) &&
                rename[0].DataContext == first && rename[1].DataContext == second,
                "Settings offers a separate visible rename button on every device row");
            scope.Open(rename[0], window =>
            {
                var input = Element<TextBox>(window, "NameInput");
                Require(input.Text == first.Name && input.MaxLength == DevicePreferences.CustomNameLimit &&
                    AutomationProperties.GetName(input) == "设备显示名称", "input starts with current, accessible name");
                Require(Element<Button>(window, "SaveButton").IsDefault && Element<Button>(window, "CancelButton").IsCancel,
                    "Enter and Escape have standard bindings");
                Capture(window, "dark");
                input.Text = "  游戏鼠标  ";
                Click(Element<Button>(window, "SaveButton"));
            });
            Require(first.DisplayName == "游戏鼠标" && name.Text == first.DisplayName && second.DisplayName == second.Name &&
                first.Name == first.ConfirmedModel && first.RawName == "Wireless mouse 8k dongle",
                "display changes live without changing another mouse, its receiver, or identity evidence");
            Require(scope.LabelFor(first) == "游戏鼠标" && scope.LabelFor(second) == second.Name,
                "each Settings row displays only its own name immediately after saving");
            scope.Window.UpdateLayout();
            Capture(scope.Window, "settings");
            scope.Open(rename[1], window =>
            {
                Element<TextBox>(window, "NameInput").Text = "取消的名称";
                var close = Descendants<Button>(window).Single(button => AutomationProperties.GetName(button) == "关闭");
                Click(close);
            });
            Require(second.DisplayName == second.Name && fixture.Settings.DeviceNames.Count == 1,
                "closing the edit discards unsaved text without changing another device");
            var loaded = SettingsStore.Load();
            var isolated = new DevicePreferences(loaded.Clone());
            var reconnected = new DeviceInfo { Id = first.Id.ToUpperInvariant(), Name = first.Name };
            isolated.Apply(reconnected);
            Require(reconnected.DisplayName == "游戏鼠标", "saved name survives independent reload and settings clone");

            File.WriteAllText(blocker, "fixture");
            SettingsStore.TestDirectory = blocker;
            Edit(first, text => fixture.Battery.SetDisplayName(first, text), window =>
            {
                Element<TextBox>(window, "NameInput").Text = "保存失败的名称";
                Click(Element<Button>(window, "SaveButton"));
                var message = Element<TextBlock>(window, "SaveMessage");
                Require(message.IsVisible && message.Text.Contains("保存失败") &&
                    first.DisplayName == "游戏鼠标" && fixture.Settings.DeviceNames[first.Id] == "游戏鼠标",
                    "failed save keeps the dialog open and rolls back settings and display");
                window.Close();
            });
            SettingsStore.TestDirectory = folder;
            Require(fixture.Battery.SetDisplayName(first, new string('a', 49)) != null &&
                fixture.Battery.SetDisplayName(first, "a\nb") != null, "single-line and length validation");

            Edit(first, text => fixture.Battery.SetDisplayName(first, text), window =>
            {
                var restore = Element<Button>(window, "RestoreButton");
                Require(restore.IsVisible && restore.IsEnabled, "reset is available for renamed devices");
                Require(Element<Button>(window, "SaveButton").Foreground is SolidColorBrush ink &&
                    Element<Button>(window, "SaveButton").Background is SolidColorBrush fill &&
                    ColorContrast.Ratio(ink.Color, fill.Color) >= 4.5, "the primary action label is readable");
                Capture(window, "light");
                Click(restore);
            }, fixture);
            Require(first.DisplayName == first.Name && name.Text == first.Name && SettingsStore.Load().DeviceNames.Count == 0,
                "reset removes the custom name from disk");
        }
        finally
        {
            SettingsStore.TestDirectory = previousPath;
            File.Delete(blocker);
            File.Delete(Path.Combine(folder, "settings.json"));
            if (Directory.Exists(folder)) Directory.Delete(folder);
        }
    }

    private static void Edit(DeviceInfo device, Func<string, string> save, Action<DeviceNameWindow> use,
        AppearanceFixture? light = null)
    {
        if (light != null) light.Set("Theme", ThemePreset.ById("cloud"));
        var window = new DeviceNameWindow(device, save);
        Exception? failure = null;
        window.ContentRendered += (_, _) =>
        {
            try { use(window); }
            catch (Exception ex) { failure = ex; window.Close(); }
        };
        window.ShowDialog();
        if (failure != null) throw failure;
    }

    private static T Element<T>(Window window, string name) where T : FrameworkElement => (T)window.FindName(name);

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));

    private static void Capture(Window window, string theme)
    {
        string? folder = Environment.GetEnvironmentVariable("MOUSEDOCK_NAME_PREVIEW");
        if (string.IsNullOrEmpty(folder)) return;
        var root = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
        var dpi = VisualTreeHelper.GetDpi(root);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX),
            (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var destination = File.Create(Path.Combine(folder, $"device-name-{theme}.png"));
        encoder.Save(destination);
    }

    private static void Require(bool expression, string reason)
    {
        if (!expression) throw new InvalidOperationException(reason);
    }

    private sealed class SettingsPreview : IDisposable
    {
        internal SettingsWindow Window { get; }
        private readonly ItemsControl devices;

        internal SettingsPreview(AppearanceFixture fixture)
        {
            Window = new SettingsWindow { ShowInTaskbar = false };
            fixture.Set("SettingsView", Window);
            Window.Reload();
            Window.SelectSection("devices");
            Window.Show();
            Window.UpdateLayout();
            devices = Element<ItemsControl>(Window, "DeviceChecks");
        }

        internal Button[] FindActions() => Descendants<Button>(devices)
            .Where(button => Equals(button.Content, "自定义名称")).ToArray();

        internal string LabelFor(DeviceInfo device) =>
            ((TextBlock)Descendants<CheckBox>(devices).Single(box => box.DataContext == device).Content).Text;

        internal void Open(Button action, Action<DeviceNameWindow> use)
        {
            Exception? failure = null;
            bool opened = false;
            var check = Window.Dispatcher.InvokeAsync(() =>
            {
                var dialog = Window.OwnedWindows.OfType<DeviceNameWindow>().SingleOrDefault();
                if (dialog == null) return;
                opened = true;
                try { use(dialog); }
                catch (Exception ex) { failure = ex; dialog.Close(); }
            }, DispatcherPriority.ApplicationIdle);
            Click(action);
            if (!opened) check.Abort();
            if (failure != null) throw failure;
            Require(opened, "the Settings button opens the rename dialog owned by Settings");
        }

        public void Dispose() => Window.Close();
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) yield return match;
            foreach (var descendant in Descendants<T>(child)) yield return descendant;
        }
    }
}
