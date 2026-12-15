using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using MouseDock.Controls;
using MouseDock.Models;
using MouseDock.Services;

namespace MouseDock.Views;

public partial class DockWindow
{
    internal Action<ProcessStartInfo> StartDriver { get; set; } = info => Process.Start(info)?.Dispose();

    private readonly List<(HomeTile Tile, DeviceInfo Device, HomeCard Card)> _homeCards = [];
    private void EditHome(object sender, RoutedEventArgs e) => EditHome();

    internal void EditHome(bool catalog = false)
    {
        var editor = new LayoutEditorWindow { Owner = this };
        if (catalog) editor.ShowCatalog(null, null);
        KeepEditorOnScreen(editor);
        editor.ShowDialog();
    }

    private void KeepEditorOnScreen(Window editor)
    {
        void KeepOnScreen()
        {
            var work = CardWorkArea(VisualTreeHelper.GetDpi(this));
            editor.MaxHeight = work.Height;
            editor.Left = Math.Clamp(editor.Left, work.Left, Math.Max(work.Left, work.Right - editor.ActualWidth));
            editor.Top = Math.Clamp(editor.Top, work.Top, Math.Max(work.Top, work.Bottom - editor.ActualHeight));
        }
        editor.Loaded += (_, _) => KeepOnScreen();
        editor.SizeChanged += (_, _) => { if (editor.IsLoaded) KeepOnScreen(); };
    }

    private int RefreshHome()
    {
        var devices = App.Battery.VisibleDevices;
        var home = App.Settings.Home;
        if (home.Tiles.Count == 0)
        {
            if (DeviceList.ItemsSource == null) DeviceList.ItemsSource = devices;
            if (HomeScroll.Visibility == Visibility.Visible)
            {
                _homeCards.Clear();
                HomeGrid.ArrangeCards([]);
                HomeScroll.Visibility = Visibility.Collapsed;
                DeviceScroll.Visibility = Visibility.Visible;
            }
            return devices.Count;
        }

        home.Observe(devices, DateTimeOffset.Now);
        var entries = HomeLayout.IncludeDevices(home.Tiles, devices)
            .Where(t => !t.Hidden)
            .Select(t => (Tile: t, Device: t.Kind == HomeKind.Device ? HomeLayout.Find(devices, t.DeviceId) : null))
            .Where(p => p.Tile.Kind != HomeKind.Device || p.Device != null).ToList();
        // 数值更新只刷新卡面，保留已有 DPI 控件、音频选择、滚动位置和键盘焦点。
        bool rebuild = HomeScroll.Visibility != Visibility.Visible ||
            !_homeCards.Select(c => (c.Tile, c.Device)).SequenceEqual(entries);
        if (rebuild)
        {
            DeviceList.ItemsSource = null;
            DeviceScroll.Visibility = Visibility.Collapsed;
            HomeScroll.Visibility = Visibility.Visible;
            HomeScroll.MaxHeight = Math.Max(120, SystemParameters.WorkArea.Height - 140);
            _homeCards.Clear();
            var cards = new List<(FrameworkElement, bool)>();
            foreach (var (tile, device) in entries)
            {
                var face = new HomeCard(tile) { Background = new SolidColorBrush(App.Theme.Surface) };
                _homeCards.Add((tile, device, face));
                if (tile.Kind == HomeKind.Drivers)
                {
                    face.ManageDrivers += ManageDrivers;
                    face.OpenDriver += LaunchDriver;
                    cards.Add((new Border { Child = face, Background = face.Background, CornerRadius = new(9),
                        MinHeight = 88, Padding = new Thickness(8, 6, 8, 8) }, tile.Large));
                    continue;
                }
                if (device != null)
                {
                    // 复用设备卡模板，继续由原来的处理程序执行 DPI 和音频操作。
                    cards.Add((new ContentPresenter { Content = device, ContentTemplate = DeviceList.ItemTemplate, Tag = face }, tile.Large));
                    continue;
                }
                var button = new Button
                {
                    Style = (Style)FindResource("DockAction"), Background = face.Background,
                    Content = face, Padding = new Thickness(10, 9, 10, 9), MinHeight = 88,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch
                };
                AutomationProperties.SetName(button, tile.Title);
                button.Click += (_, _) => ShowWidgetMenu(button, tile);
                cards.Add((button, tile.Large));
            }
            if (cards.Count == 0)
            {
                var empty = new TextBlock { Text = "首页暂无卡片，点击「编辑布局」添加", FontSize = 12,
                    Margin = new(4, 12, 4, 12), TextWrapping = TextWrapping.Wrap };
                cards.Add((empty, true));
            }
            HomeGrid.ArrangeCards(cards);
        }
        else foreach (var entry in _homeCards) entry.Card.Refresh();
        return entries.Count(p => p.Device != null);
    }

    private bool SaveHome(Action<HomeLayout> change)
    {
        var old = App.Settings.Home;
        var copy = old.Clone();
        change(copy);
        App.Settings.Home = copy;
        if (!SettingsStore.TrySave(App.Settings))
        {
            App.Settings.Home = old;
            FooterText.Text = "保存失败，请检查目录权限";
            return false;
        }
        RefreshDevices();
        return true;
    }

    private void ShowWidgetMenu(Button anchor, HomeTile tile)
    {
        var menu = App.CreateThemedMenu(anchor, true);
        menu.Placement = PlacementMode.Bottom;
        var home = App.Settings.Home;
        var devices = App.Battery.VisibleDevices;
        switch (tile.Kind)
        {
            case HomeKind.Battery:
            case HomeKind.Timeline:
                void Choose(string id, string label)
                {
                    var option = App.MenuAction(label, () => SaveHome(h =>
                    {
                        int i = h.Tiles.FindIndex(t => t.Kind == tile.Kind);
                        if (i >= 0) h.Tiles[i] = tile with { DeviceId = id };
                    }));
                    option.IsChecked = tile.DeviceId == id;
                    menu.Items.Add(option);
                }
                Choose("", tile.Kind == HomeKind.Battery ? "跟随主设备" : "全部设备");
                foreach (var d in devices) Choose(d.Id, d.DisplayName);
                if (tile.Kind == HomeKind.Timeline)
                {
                    menu.Items.Add(new Separator());
                    foreach (var h in home.History.Where(h => tile.DeviceId == "" || h.DeviceId == tile.DeviceId))
                    {
                        var d = HomeLayout.Find(devices, h.DeviceId);
                        if (d != null) menu.Items.Add(new MenuItem
                        {
                            Header = $"{h.At:MM/dd HH:mm}  {d.DisplayName}  {h.Level}  {h.Status}", IsEnabled = false
                        });
                    }
                }
                break;
            case HomeKind.Overview:
            case HomeKind.Low:
                var list = tile.Kind == HomeKind.Low ? HomeLayout.LowDevices(devices, App.Settings.LowBatteryWarn) : devices;
                foreach (var d in list)
                    menu.Items.Add(new MenuItem { Header = $"{d.DisplayName}   {(d.IsStale && !d.CachedCentivolts.HasValue ? "—" : d.LevelText)}   {d.StatusText}", IsEnabled = false });
                if (menu.Items.Count > 0) menu.Items.Add(new Separator());
                menu.Items.Add(App.MenuAction("管理设备", () => { App.ShowSettings(this); App.SettingsView.SelectSection("devices"); }));
                break;
            case HomeKind.Mode:
                App.AddSurfaceChoices(menu.Items);
                break;
            case HomeKind.Audio:
                foreach (var scene in home.Scenes)
                    menu.Items.Add(App.MenuAction("切换到 " + scene.Name, () => _ = UseScene(scene)));
                var create = App.MenuAction("将当前输入和输出存为场景", () => _ = UseScene(null));
                create.IsEnabled = home.Scenes.Count < 12;
                menu.Items.Add(create);
                if (home.Scenes.Count > 0)
                {
                    var remove = new MenuItem { Header = "移除场景" };
                    foreach (var scene in home.Scenes)
                        remove.Items.Add(App.MenuAction(scene.Name, () => SaveHome(h => h.Scenes.Remove(scene))));
                    menu.Items.Add(remove);
                }
                break;
        }
        anchor.ContextMenu = menu;
        menu.Closed += (_, _) => anchor.ClearValue(ContextMenuProperty);
        menu.IsOpen = true;
    }

    private void ManageDrivers(Button anchor)
    {
        if (OwnedWindows.OfType<DriverFavoritesWindow>().FirstOrDefault() is { } existing)
        {
            existing.Activate();
            return;
        }
        var window = new DriverFavoritesWindow((id, add) => SaveHome(h =>
        {
            if (!add) h.Drivers.Remove(id);
            else if (!h.Drivers.Contains(id)) h.Drivers.Add(id);
        })) { Owner = this };
        KeepEditorOnScreen(window);
        window.Show();
    }

    private async void LaunchDriver(string id)
    {
        var entry = DriverLauncher.Find(id);
        if (entry == null) return;
        var installed = entry.Exe == null ? null : await Task.Run(DriverLauncher.Installed).ConfigureAwait(false);
        await Dispatcher.InvokeAsync(() =>
        {
            if (!IsLoaded) return;
            var plan = DriverLauncher.Resolve(id, installed);
            if (plan == null) { FooterText.Text = "未找到对应的驱动客户端"; return; }
            try
            {
                StartDriver(plan);
                if (installed != null && !installed.ContainsKey(id)) FooterText.Text = "未找到客户端，已打开网页驱动";
            }
            catch (Exception) { FooterText.Text = "打开驱动失败，请检查安装或浏览器"; }
        });
    }

    private async Task UseScene(SoundScene scene)
    {
        if (_switchingAudio || _audioClosed) return;
        _switchingAudio = true;
        try
        {
            var inventory = await Task.Run(_readAudioInventory).ConfigureAwait(false);
            if (scene == null)
            {
                await Dispatcher.InvokeAsync(() => { if (!_audioClosed) SaveScene(inventory); });
                return;
            }
            if (_audioClosed) return;
            var result = await Task.Run(() => WindowsAudioRouting.SwitchScene(scene, inventory)).ConfigureAwait(false);
            await Dispatcher.InvokeAsync(() =>
            {
                if (!_audioClosed) FooterText.Text = result.Success ? "已切换声音场景" : result.Message;
            });
        }
        catch (Exception)
        {
            await Dispatcher.InvokeAsync(() => { if (!_audioClosed) FooterText.Text = "无法读取或切换音频设备"; });
        }
        finally
        {
            await Dispatcher.InvokeAsync(() =>
            {
                _switchingAudio = false;
                InvalidateAudioInventory();
            });
        }
    }

    private void SaveScene(WindowsAudioRouting.AudioInventory inventory)
    {
        var output = inventory.Output.Devices.FirstOrDefault(d => d.Id == inventory.Output.DefaultId);
        var input = inventory.Input.Devices.FirstOrDefault(d => d.Id == inventory.Input.DefaultId);
        if (output == null || inventory.Input.Error != null) { FooterText.Text = "无法读取音频设备"; return; }
        string name = output.Name + (input == null ? "" : " · " + input.Name);
        if (App.Settings.Home.Scenes.Any(s => s.Output == output.Id && s.Input == input?.Id))
        { FooterText.Text = "该场景已保存"; return; }
        string unique = name;
        for (int i = 2; App.Settings.Home.Scenes.Any(s => s.Name == unique); i++)
            unique = $"{name} ({i})";
        SaveHome(h => h.Scenes.Add(new(unique, output.Id, input?.Id)));
    }
}
