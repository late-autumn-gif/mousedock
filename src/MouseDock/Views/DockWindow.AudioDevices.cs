using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
        if (_audioClosed || _switchingAudio || sender is not Button { CommandParameter: FluidSelectionGrid track } button) return;
        bool wasOpen = button.ContextMenu?.IsOpen == true;
        CloseAudioDeviceMenu();
        if (wasOpen) return;

        DataFlow flow = Equals(button.Tag, "output") ? DataFlow.Render : DataFlow.Capture;
        var menu = App.CreateThemedMenu(button, themeBackground: true);
        menu.MinWidth = button.ActualWidth;
        menu.Placement = PlacementMode.Bottom;
        var loading = new MenuItem { Header = "正在读取音频设备…", IsEnabled = false };
        menu.Items.Add(new MenuItem { Header = button.Content, IsEnabled = false, FontWeight = FontWeights.SemiBold });
        menu.Items.Add(new Separator());
        menu.Items.Add(loading);
        menu.Closed += (_, _) =>
        {
            if (ReferenceEquals(button.ContextMenu, menu)) button.ClearValue(ContextMenuProperty);
            if (ReferenceEquals(_audioDeviceMenu, menu)) _audioDeviceMenu = null;
        };
        button.ContextMenu = _audioDeviceMenu = menu;
        menu.IsOpen = true;

        var inventory = await Task.Run(_readAudioInventory);
        await Dispatcher.InvokeAsync(() =>
        {
            if (_audioClosed || !menu.IsOpen) return;
            var snapshot = flow == DataFlow.Render ? inventory.Output : inventory.Input;
            if (snapshot.Error != null || snapshot.Devices.Length == 0)
            {
                loading.Header = snapshot.Error ?? (flow == DataFlow.Render ? "没有可用的输出设备" : "没有可用的输入设备");
                return;
            }
            menu.Items.Remove(loading);
            foreach (var endpoint in snapshot.Devices)
            {
                var item = App.MenuAction(endpoint.Name, () => SelectAudioEndpoint(track, flow, endpoint));
                item.IsChecked = WindowsAudioRouting.IsSame(endpoint.Id, snapshot.DefaultId);
                menu.Items.Add(item);
            }
        });
    }

    private void OnAudioDevicesUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu }) menu.IsOpen = false;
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
            string feedback = result.Success && flow == DataFlow.Render ? null : result.Message;
            CompleteAudioSwitch(track, WithCurrentAudioDefault(inventory).Output, feedback);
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

    private void CompleteAudioSwitch(FluidSelectionGrid track, WindowsAudioRouting.Snapshot output, string feedback)
    {
        _switchingAudio = false;
        foreach (var grid in _audioSwitches)
        {
            grid.IsEnabled = true;
            ShowAudioSelection(grid, output, ReferenceEquals(grid, track) ? feedback : null);
        }
    }
}
