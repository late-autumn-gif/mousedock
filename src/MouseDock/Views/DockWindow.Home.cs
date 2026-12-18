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

    internal Func<Dictionary<string, string>> ReadDriverApps { get; set; } = DriverLauncher.Installed;
    internal Dictionary<string, string> DriverApps { get; private set; }
    private Task<Dictionary<string, string>> driverScan;
    private readonly List<(HomeTile Tile, DeviceInfo Device, HomeCard Card)> _homeCards = [];

    // 打开收藏、重新检测及点击启动时共用正在执行的扫描。电量刷新仅使用上次的安装快照。
    internal Task<Dictionary<string, string>> ScanDriverApps() => driverScan ??= ScanAndRefreshDrivers();

    private async Task<Dictionary<string, string>> ScanAndRefreshDrivers()
    {
        // 从主面板或管理窗口调用，扫描完成后回到 WPF 线程更新当前卡片。
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
        try
        {
            var apps = await Task.Run(ReadDriverApps).ConfigureAwait(false);
            await Dispatcher.InvokeAsync(() =>
            {
                if (!IsLoaded) return;
                DriverApps = apps;
                foreach (var item in _homeCards)
                    if (item.Tile.Kind == HomeKind.Drivers) item.Card.Refresh();
            });
            return apps;
        }
        finally { await Dispatcher.InvokeAsync(() => { driverScan = null; }); }
    }

    private async void LoadSavedDrivers()
    {
        if (App.Settings.Home.Drivers.Count == 0) return;
        try { await ScanDriverApps(); }
        catch (Exception)
        {
            await Dispatcher.InvokeAsync(() => { if (IsLoaded) FooterText.Text = "检测驱动失败，请打开管理重新检测"; });
        }
    }

    private void EditHome(object sender, RoutedEventArgs e) => EditHome();
    private void AddWidgetClick(object sender, RoutedEventArgs e) => EditHome(true);

    internal LayoutEditor EditorView { get; private set; }
    private Rect beforeEdit;
    private SizeToContent beforeSizing;

    internal void EditHome(bool catalog = false)
    {
        if (EditorView == null)
        {
            beforeEdit = new Rect(Left, Top, ActualWidth, ActualHeight);
            beforeSizing = SizeToContent;
            var editor = new LayoutEditor(EndEdit);
            editor.HeightRequested += FitEditor;
            EditorView = editor;
            Dashboard.Visibility = Visibility.Collapsed;
            CardHost.Children.Add(editor);
            editor.RequestHeight();
            editor.Focus();
        }
        if (catalog) EditorView.ShowCatalog(null, null);
    }

    private void FitEditor(double desiredHeight)
    {
        var work = CardWorkArea(VisualTreeHelper.GetDpi(this));
        double w = Math.Min(work.Width, Math.Max(316, beforeEdit.Width));
        double h = Math.Min(work.Height, Math.Max(desiredHeight, beforeSizing == SizeToContent.Manual ? beforeEdit.Height : 0));
        ApplyCardBounds(new Rect(Math.Clamp(beforeEdit.Left, work.Left, work.Right - w),
            Math.Clamp(beforeEdit.Top, work.Top, work.Bottom - h), w, h));
    }

    private void EndEdit()
    {
        if (EditorView == null) return;
        var editor = EditorView;
        EditorView = null;
        editor.HeightRequested -= FitEditor;
        editor.CancelDrag();
        CardHost.Children.Remove(editor);
        Dashboard.Visibility = Visibility.Visible;
        if (beforeSizing == SizeToContent.Manual) ApplyCardBounds(beforeEdit);
        else
        {
            Root.Width = _defaultCardWidth;
            Width = Height = double.NaN;
            SizeToContent = beforeSizing;
        }
        RefreshDevices();
        UpdateLayout();
        var work = CardWorkArea(VisualTreeHelper.GetDpi(this));
        Left = Math.Clamp(beforeEdit.Left, work.Left, Math.Max(work.Left, work.Right - ActualWidth));
        Top = Math.Clamp(beforeEdit.Top, work.Top, Math.Max(work.Top, work.Bottom - ActualHeight));
        if (IsVisible) EditLayout.Focus();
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

    private Color HomeCardColor() => WallpaperEnabled
        ? Palette.WithAlpha(App.Theme.BgTop, (byte)(App.Theme.IsLight ? 0x20 : 0x66))
        : App.Theme.Surface;

    private void UpdateHomeCardSurfaces()
    {
        var color = HomeCardColor();
        foreach (var entry in _homeCards)
            if (entry.Card.Background is SolidColorBrush brush) brush.Color = color;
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
                CloseInlineDpi();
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
            CloseInlineDpi();
            DeviceList.ItemsSource = null;
            DeviceScroll.Visibility = Visibility.Collapsed;
            HomeScroll.Visibility = Visibility.Visible;
            HomeScroll.MaxHeight = Math.Max(120, SystemParameters.WorkArea.Height - 140);
            _homeCards.Clear();
            var cards = new List<(FrameworkElement, bool)>();
            foreach (var (tile, device) in entries)
            {
                var face = new HomeCard(tile) { Background = new SolidColorBrush(HomeCardColor()) };
                _homeCards.Add((tile, device, face));
                if (tile.Kind == HomeKind.Drivers)
                {
                    face.ManageDrivers += _ => ManageDrivers();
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
                    Style = (Style)FindResource(tile.Kind == HomeKind.Timeline ? "DockQuietCard" : "DockAction"),
                    Background = face.Background,
                    Content = face, Padding = new Thickness(10, 9, 10, 9), MinHeight = 88,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Top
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
                    menu.Items.Add(new MenuItem { Header = $"{d.DisplayName}   {(!d.Connected || d.IsStale && !d.CachedCentivolts.HasValue ? "—" : d.LevelText)}   {d.StatusText}", IsEnabled = false });
                if (menu.Items.Count > 0) menu.Items.Add(new Separator());
                menu.Items.Add(App.MenuAction("管理设备", () => { App.ShowSettings(this); App.SettingsView.SelectSection("devices"); }));
                break;
        }
        anchor.ContextMenu = menu;
        menu.Closed += (_, _) => anchor.ClearValue(ContextMenuProperty);
        menu.IsOpen = true;
    }

    internal void ManageDrivers()
    {
        if (OwnedWindows.OfType<DriverFavoritesWindow>().FirstOrDefault() is { } existing)
        {
            existing.Activate();
            return;
        }
        var window = new DriverFavoritesWindow(ScanDriverApps, (id, add) => SaveHome(h =>
        {
            var key = DriverLauncher.Find(id).Key;
            if (!add) h.Drivers.RemoveAll(saved => DriverLauncher.Find(saved)?.Key == key);
            else if (!h.Drivers.Any(saved => DriverLauncher.Find(saved)?.Key == key))
            {
                h.Drivers.Add(id);
                if (!h.Tiles.Any(t => t.Kind == HomeKind.Drivers))
                    h.Tiles = [.. HomeLayout.IncludeDevices(h.Tiles, App.Battery.VisibleDevices), new(HomeKind.Drivers, Large: true)];
            }
        })) { Owner = this };
        KeepEditorOnScreen(window);
        window.Show();
    }

    private async void LaunchDriver(string id)
    {
        var entry = DriverLauncher.Find(id);
        if (entry == null) return;
        Dictionary<string, string> installed;
        try { installed = await ScanDriverApps(); }
        catch (Exception)
        {
            await Dispatcher.InvokeAsync(() => { if (IsLoaded) FooterText.Text = "检测驱动失败，请重新检测"; });
            return;
        }
        await Dispatcher.InvokeAsync(() =>
        {
            if (!IsLoaded) return;
            var plan = DriverLauncher.Resolve(id, installed);
            if (plan == null) { FooterText.Text = "未找到对应的驱动客户端"; return; }
            try
            {
                StartDriver(plan);
                if (entry.Exe != null && !installed.ContainsKey(id)) FooterText.Text = "未找到客户端，已打开网页版";
            }
            catch (Exception) { FooterText.Text = "打开驱动失败，请检查安装或浏览器"; }
        });
    }
}
