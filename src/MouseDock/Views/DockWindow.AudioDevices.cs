using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using MouseDock.Controls;
using MouseDock.Services;
using NAudio.CoreAudioApi;

namespace MouseDock.Views;

public partial class DockWindow
{
    private readonly Func<DataFlow, WindowsAudioRouting.Endpoint, AudioActionResult> _applyAudioEndpoint;
    private ContextMenu _audioDeviceMenu;

    private async void OnAudioDevicesClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not Button { Parent: FluidSelectionGrid track } button) return;
        // 拖动结束后再打开菜单，让切换栏先释放鼠标捕获。
        await Dispatcher.Yield(DispatcherPriority.Input);
        if (_audioClosed || _switchingAudio || !track.IsVisible || !track.IsLoaded) return;
        bool wasOpen = button.ContextMenu?.IsOpen == true;
        CloseAudioDeviceMenu();
        if (wasOpen) return;

        SelectAudioDirection(track, button);
        DataFlow flow = AudioDirection(track);
        var menu = App.CreateThemedMenu(track, themeBackground: true);
        menu.MinWidth = track.ActualWidth;
        menu.Placement = PlacementMode.Bottom;
        menu.Items.Add(new MenuItem { Header = button.Content, IsEnabled = false, FontWeight = FontWeights.SemiBold });
        menu.Items.Add(new Separator());
        menu.Closed += (_, _) =>
        {
            if (ReferenceEquals(button.ContextMenu, menu)) button.ClearValue(ContextMenuProperty);
            if (ReferenceEquals(_audioDeviceMenu, menu)) _audioDeviceMenu = null;
        };
        button.ContextMenu = _audioDeviceMenu = menu;
        // 输入和输出共用这次枚举。已有快照时先填好条目，再弹出菜单。
        if (_audioInventory is { IsCompletedSuccessfully: true } cached &&
            AudioSnapshot(cached.Result, flow).Error != null)
            InvalidateAudioInventory();

        var pending = GetAudioInventoryAsync();
        if (!pending.IsCompletedSuccessfully)
        {
            if (AudioStatusFor(track) is { } status)
            {
                status.Text = flow == DataFlow.Render ? "正在读取当前输出…" : "正在读取当前输入…";
                status.ToolTip = null;
            }
            menu.Items.Add(new MenuItem { Header = "正在读取音频设备…", IsEnabled = false });
            menu.IsOpen = true;
        }

        var inventory = await pending;
        if (_audioClosed || inventory == null || !ReferenceEquals(menu, _audioDeviceMenu)) return;
        ShowAudioSelection(track, inventory);
        UpdateAudioDeviceMenu(track, inventory);
        if (!menu.IsOpen) menu.IsOpen = true;
    }

    private static WindowsAudioRouting.Snapshot AudioSnapshot(WindowsAudioRouting.AudioInventory inventory, DataFlow flow) =>
        flow == DataFlow.Render ? inventory.Output : inventory.Input;

    private void UpdateAudioDeviceMenu(FluidSelectionGrid track, WindowsAudioRouting.AudioInventory inventory)
    {
        if (_audioDeviceMenu is not { } menu || !ReferenceEquals(menu.PlacementTarget, track)) return;
        DataFlow flow = AudioDirection(track);
        var snapshot = AudioSnapshot(inventory, flow);
        if (ReferenceEquals(menu.Tag, snapshot)) return;
        menu.Tag = snapshot;
        while (menu.Items.Count > 2) menu.Items.RemoveAt(menu.Items.Count - 1);

        if (snapshot.Error != null || snapshot.Devices.Length == 0)
        {
            menu.Items.Add(new MenuItem
            {
                Header = snapshot.Error ?? (flow == DataFlow.Render ? "没有可用的输出设备" : "没有可用的输入设备"),
                IsEnabled = false
            });
            return;
        }
        foreach (var endpoint in snapshot.Devices)
        {
            var item = App.MenuAction(endpoint.Name, () => SelectAudioEndpoint(track, flow, endpoint));
            item.IsChecked = WindowsAudioRouting.IsSame(endpoint.Id, snapshot.DefaultId);
            menu.Items.Add(item);
        }
    }

    internal static void SelectAudioDirection(FluidSelectionGrid track, Button selected)
    {
        track.Select(selected);
        foreach (var button in track.Children.OfType<Button>())
        {
            bool active = ReferenceEquals(button, selected);
            button.FontWeight = active && Window.GetWindow(track) is not DockWindow { WallpaperEnabled: true } ? FontWeights.SemiBold : FontWeights.Normal;
            System.Windows.Automation.AutomationProperties.SetItemStatus(button, active ? "当前方向" : "");
        }
    }

    private static DataFlow AudioDirection(FluidSelectionGrid track) =>
        track.SelectedStop is Button { Tag: "input" } ? DataFlow.Capture : DataFlow.Render;

    internal static void ShowAudioSelection(FluidSelectionGrid track, WindowsAudioRouting.AudioInventory inventory, string feedback = null)
    {
        if (AudioStatusFor(track) is not TextBlock status) return;
        bool output = AudioDirection(track) == DataFlow.Render;
        var snapshot = output ? inventory.Output : inventory.Input;
        var current = snapshot.Devices.FirstOrDefault(endpoint => WindowsAudioRouting.IsSame(endpoint.Id, snapshot.DefaultId));
        string label = current != null
            ? $"{(output ? "当前输出" : "当前输入")} · {current.Name}"
            : snapshot.Error ?? (output ? "未找到默认输出设备" : "未找到默认输入设备");
        status.Text = string.IsNullOrEmpty(feedback) ? label : $"{label}\n{feedback}";
        status.ToolTip = current?.Name;
    }

    private void CloseAudioDeviceMenu()
    {
        if (_audioDeviceMenu is { } menu) menu.IsOpen = false;
    }

    private async void SelectAudioEndpoint(FluidSelectionGrid track, DataFlow flow, WindowsAudioRouting.Endpoint endpoint)
    {
        if (_audioClosed || _switchingAudio || !track.IsVisible) return;
        BeginAudioSwitch(track, flow == DataFlow.Render ? "正在切换输出设备…" : "正在切换输入设备…");
        var result = await Task.Run(() => _applyAudioEndpoint(flow, endpoint));
        await Dispatcher.InvokeAsync(async () =>
        {
            if (_audioClosed) return;
            InvalidateAudioInventory();
            var inventory = await GetAudioInventoryAsync();
            if (_audioClosed || inventory == null) return;
            CompleteAudioSwitch(track, inventory, result.Success ? null : result.Message);
        }).Task.Unwrap();
    }

    private void BeginAudioSwitch(FluidSelectionGrid track, string message)
    {
        _switchingAudio = true;
        _audioSelectionRevision++;
        CloseAudioDeviceMenu();
        foreach (var grid in _audioSwitches) grid.IsEnabled = false;
        if (AudioStatusFor(track) is { } status) status.Text = message;
    }

    private void CompleteAudioSwitch(FluidSelectionGrid track, WindowsAudioRouting.AudioInventory inventory, string feedback)
    {
        _switchingAudio = false;
        foreach (var grid in _audioSwitches)
        {
            grid.IsEnabled = true;
            ShowAudioSelection(grid, inventory, ReferenceEquals(grid, track) ? feedback : null);
        }
    }
}
