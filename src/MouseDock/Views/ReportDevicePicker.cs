using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MouseDock.Models;

namespace MouseDock.Views;

internal partial class ReportDevicePicker : Window
{
    private sealed record Target(DeviceInfo Device, string Title, string Subtitle, string Detail);

    internal ReportDevicePicker(Window owner, IReadOnlyList<DeviceInfo> devices)
    {
        InitializeComponent();
        DialogPalette.Apply(this, owner);
        Devices.Items.Add(new Target(null, "全部设备", "逐轮记录 HID 接口和读取结果", "含当前蓝牙和非 HID 设备快照"));
        foreach (var device in devices ?? [])
        {
            string battery = device.CachedCentivolts.HasValue ? "缓存 " + device.LevelText
                : device.Level < 0 && !device.HasZowieUsbVoltage ? "电量未知" : device.LevelText;
            Devices.Items.Add(new Target(device, device.DisplayName, $"{device.KindLabel} · {device.Transport} · {battery}",
                string.IsNullOrWhiteSpace(device.Detail) ? device.Id : $"{device.Detail} · {device.Id}"));
        }

        Devices.SelectedIndex = Devices.Items.Count > 1 ? 1 : 0;
        if (Devices.Items.Count == 1) Hint.Text = "可抓取尚未识别的 HID 接口。";
    }

    internal static DeviceInfo Pick(Window owner, IReadOnlyList<DeviceInfo> devices, out bool canceled, out bool cableConnected)
    {
        var picker = new ReportDevicePicker(owner, devices);
        canceled = picker.ShowDialog() != true;
        cableConnected = !canceled && picker.ChargingTest.IsChecked == true;
        return canceled ? null : (picker.Devices.SelectedItem as Target)?.Device;
    }

    private void OnStart(object sender, RoutedEventArgs e)
    {
        if (Devices.SelectedItem is Target) DialogResult = true;
    }

    private void OnDoubleClickDevice(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || sender is not ListBoxItem item) return;
        Devices.SelectedItem = item.Content;
        e.Handled = true;
        DialogResult = true;
    }
}
