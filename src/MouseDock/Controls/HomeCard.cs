using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using MouseDock.Models;
using MouseDock.Services;

namespace MouseDock.Controls;

public sealed class HomeBoard : Grid
{
    public HomeBoard()
    {
        ColumnDefinitions.Add(new());
        ColumnDefinitions.Add(new() { Width = new GridLength(8) });
        ColumnDefinitions.Add(new());
    }

    internal void ArrangeCards(IEnumerable<(FrameworkElement Card, bool Large)> cards)
    {
        Children.Clear();
        RowDefinitions.Clear();
        bool right = false;
        foreach (var (card, large) in cards)
        {
            if (large) right = false;
            if (!right) RowDefinitions.Add(new() { Height = GridLength.Auto });
            SetRow(card, RowDefinitions.Count - 1);
            SetColumn(card, right ? 2 : 0);
            SetColumnSpan(card, large ? 3 : 1);
            card.Margin = new Thickness(0, 0, 0, 8);
            Children.Add(card);
            right = !large && !right;
        }
    }
}

// 编辑预览与首页共用一套内容，设备断开或读数失效时不补用示例值。
internal sealed class HomeCard : StackPanel
{
    internal static readonly string[] Styles = ["细条", "圆环", "大数字", "分段", "电池图标"];
    public bool Compact => !tile.Large;
    private readonly HomeTile tile;
    private readonly bool editing, wallpaper;
    private readonly Brush ink, dim, accent, track, warning, charging;
    public Brush Ink => ink;
    // 只交给外层圆角容器绘制。内容面板保持透明，壁纸下也不会叠加第二层底色。
    public SolidColorBrush SurfaceBrush { get; init; }
    private readonly List<string> details = [];
    internal string Summary => string.Join("\n", details);
    internal event Action<Button> ManageDrivers;
    internal event Action<string> OpenDriver;
    private string[] driverIds;

    internal HomeCard(HomeTile tile, bool editing = false, bool wallpaper = false)
    {
        this.tile = tile;
        this.editing = editing;
        this.wallpaper = wallpaper;
        var theme = App.Theme;
        ink = new SolidColorBrush(theme.Text);
        dim = new SolidColorBrush(ColorContrast.Legible(theme.TextDim, [theme.Surface]));
        accent = new SolidColorBrush(ColorContrast.Legible(theme.Accent, [theme.Surface, Palette.ElevatedSurface(theme)]));
        Color[] surfaces = [theme.Surface, Palette.ElevatedSurface(theme)];
        var low = (SolidColorBrush)AppearanceColors.LowBatteryBrush(App.Settings, text: true);
        var charge = (SolidColorBrush)AppearanceColors.BatteryState(ink, 50, 0, true, text: true);
        warning = new SolidColorBrush(ColorContrast.Legible(low.Color, surfaces));
        charging = new SolidColorBrush(ColorContrast.Legible(charge.Color, surfaces));
        track = new SolidColorBrush(Palette.Mix(theme.Surface, theme.Text, .16));
        VerticalAlignment = VerticalAlignment.Top;
        Refresh();
    }

    private TextBlock Label(string text, double size = 12, bool bold = false, Brush brush = null) => new()
    {
        Text = text, FontSize = size, FontWeight = bold && !wallpaper ? FontWeights.SemiBold : FontWeights.Normal,
        Foreground = brush ?? ink, TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center
    };

    // 相同读数沿用当前视觉树。快照不参与设备匹配，也不向 UI 提供任何缓存电量。
    private readonly record struct ReadingState(string Id, string Name, DeviceKind Kind, bool Connected, int Level,
        bool Stale, bool Sleeping, bool Estimated, bool Charging, bool Full, bool Enabled, int? Voltage, int? Cached, string Band, bool? ZowieChargeMode, bool ZowieReceivedPackets)
    {
        internal ReadingState(DeviceInfo d) : this(d.Id, d.DisplayName, d.Kind, d.Connected, d.Level, d.IsStale, d.IsSleeping,
            d.IsBatteryEstimated, d.Charging, d.ChargeFull, d.RecognitionEnabled, d.Millivolts, d.CachedCentivolts, d.BatteryBand, d.ZowieChargeMode, d.ZowieReceivedPackets) { }
    }

    private readonly List<ReadingState> readings = [];
    private int lastThreshold = int.MinValue;
    private readonly List<HomeReading> timeline = [];

    private bool Changed(IList<DeviceInfo> devices, DeviceInfo device, HomeLayout home)
    {
        bool single = tile.Kind is HomeKind.Device or HomeKind.Battery;
        int count = single ? (device == null ? 0 : 1) : devices.Count;
        bool changed = lastThreshold != App.Settings.LowBatteryWarn || readings.Count != count;
        lastThreshold = App.Settings.LowBatteryWarn;
        if (readings.Count > count) readings.RemoveRange(count, readings.Count - count);
        for (int i = 0; i < count; i++)
        {
            var current = new ReadingState(single ? device : devices[i]);
            if (i == readings.Count) readings.Add(current);
            else if (current != readings[i])
            {
                readings[i] = current;
                changed = true;
            }
        }
        if (tile.Kind == HomeKind.Timeline && !timeline.SequenceEqual(home.History))
        {
            timeline.Clear();
            timeline.AddRange(home.History);
            changed = true;
        }
        return changed;
    }

    internal void Refresh()
    {
        var devices = App.Battery.VisibleDevices;
        var home = App.Settings.Home;
        if (!editing && tile.Kind == HomeKind.Drivers)
        {
            var apps = App.Dock?.DriverApps;
            bool loading = apps == null && home.Drivers.Count > 0;
            if (Children.Count != 0 && (loading && driverIds == null || home.Drivers.Count == 0 && driverIds is { Length: 0 })) return;
            string[] ids = loading ? null : DriverLauncher.Favorites(home.Drivers, apps).Select(e => e.Id).ToArray();
            if (driverIds == null || loading || !driverIds.SequenceEqual(ids)) BuildDrivers(ids);
            return;
        }
        var device = tile.DeviceId.Length == 0 ? devices.FirstOrDefault() : HomeLayout.Find(devices, tile.DeviceId);
        if (tile.Kind != HomeKind.Drivers && !Changed(devices, device, home)) return;
        string title = tile.Kind == HomeKind.Device ? device?.DisplayName ?? "设备已断开" : tile.Title;
        Children.Clear();
        details.Clear();
        details.Add(title);
        var heading = new DockPanel { Margin = new(0, 0, editing ? 18 : 0, 6) };
        if (tile.Kind == HomeKind.Device && device != null)
            heading.Children.Add(new DeviceGlyph { Kind = device.Kind, GlyphBrush = ink, Width = 14, Height = 14, Margin = new(0, 0, 5, 0) });
        if (!editing && tile.Kind != HomeKind.Device)
        {
            var arrow = Label("›", 15, false, dim);
            DockPanel.SetDock(arrow, Dock.Right);
            heading.Children.Add(arrow);
        }
        heading.Children.Add(Label(title, 13, true));
        Children.Add(heading);
        switch (tile.Kind)
        {
            case HomeKind.Device:
            case HomeKind.Battery:
                ShowBattery(device);
                break;
            case HomeKind.Overview:
                Rows(devices.Select(Reading), "暂无显示设备");
                break;
            case HomeKind.Low:
                Rows(HomeLayout.LowDevices(devices, App.Settings.LowBatteryWarn).Select(Reading), "暂无待充设备");
                break;
            case HomeKind.Drivers:
                if (App.Dock?.DriverApps is { } apps)
                    Rows(DriverLauncher.Favorites(home.Drivers, apps).Select(d => (d.Name, "驱动" + d.Source, accent)), "管理收藏");
                else Rows([], home.Drivers.Count == 0 ? "管理收藏" : "正在检测驱动…");
                break;
            case HomeKind.Timeline:
                Rows(home.History.Where(h => (tile.DeviceId == "" || tile.DeviceId == h.DeviceId) &&
                        HomeLayout.Find(devices, h.DeviceId) != null)
                    .Select(h => ($"{h.At:HH:mm}  {HomeLayout.Find(devices, h.DeviceId).DisplayName}", h.Level, accent)),
                    "等待电量记录");
                break;
        }
        ToolTip = Summary;
    }

    private void BuildDrivers(string[] ids)
    {
        driverIds = ids;
        Children.Clear();
        details.Clear();
        details.Add(tile.Title);
        var header = new DockPanel();
        var manage = new Button { Content = "管理", Foreground = accent, Padding = new(4, 1, 4, 1), ToolTip = "管理驱动收藏" };
        AutomationProperties.SetName(manage, "管理驱动收藏");
        manage.SetResourceReference(StyleProperty, "DockDriverAction");
        manage.Click += (_, _) => ManageDrivers?.Invoke(manage);
        DockPanel.SetDock(manage, Dock.Right);
        header.Children.Add(manage);
        header.Children.Add(Label(tile.Title, 13, true));
        Children.Add(header);
        if (driverIds == null)
        {
            Children.Add(Label("正在检测驱动…", 12, false, dim));
            return;
        }
        if (driverIds.Length == 0)
        {
            var add = new Button { Content = "＋ 收藏驱动", Foreground = accent, Padding = new(2), Margin = new(0, 4, 0, 0) };
            add.SetResourceReference(StyleProperty, "DockDriverAction");
            add.Click += (_, _) => ManageDrivers?.Invoke(add);
            Children.Add(add);
        }
        foreach (var entry in driverIds.Select(DriverLauncher.Find))
        {
            var row = new DockPanel();
            var glyph = Label(entry.Web == null ? "\uE7F8" : "\uE774", 13, false, accent);
            glyph.FontFamily = new FontFamily("Segoe MDL2 Assets");
            glyph.Margin = new(0, 0, 7, 0);
            row.Children.Add(glyph);
            var title = Label(entry.Title);
            title.TextWrapping = TextWrapping.Wrap;
            row.Children.Add(title);
            string label = "打开" + entry.Title;
            var button = new Button
            {
                Content = row, Tag = entry.Id, ToolTip = label, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new(2, 4, 2, 4), Margin = new(0, 2, 0, 0)
            };
            button.SetResourceReference(StyleProperty, "DockDriverAction");
            AutomationProperties.SetName(button, label);
            button.Click += (_, _) => OpenDriver?.Invoke(entry.Id);
            Children.Add(button);
            details.Add(label);
        }
    }

    private (string, string, Brush) Reading(DeviceInfo d) =>
        (d.DisplayName, !d.Connected ? "—" : d.CachedCentivolts.HasValue ? "缓存 " + d.LevelText :
            d.IsSleeping ? d.LevelText : d.IsStale ? "已过期" : d.LevelText + (d.IsChargingActive ? " ↑" : d.IsFullActive ? " ✓" : ""), StateBrush(d));

    private Brush StateBrush(DeviceInfo device)
    {
        if (device is not { Connected: true, IsStale: false, HasLevel: true, CachedCentivolts: null }) return dim;
        if (device.IsChargingActive) return charging;
        return !device.IsFullActive && device.Level <= App.Settings.LowBatteryWarn ? warning : accent;
    }

    private void Rows(IEnumerable<(string Name, string Value, Brush Color)> rows, string empty)
    {
        int count = 0;
        foreach (var (name, value, color) in rows)
        {
            details.Add(name + "  " + value);
            if (++count > (tile.Large ? 4 : 2)) continue;
            var row = new DockPanel { Margin = new(0, 2, 0, 1) };
            var right = Label(value, 12, true, color);
            right.Margin = new(4, 0, 0, 0);
            DockPanel.SetDock(right, Dock.Right);
            row.Children.Add(right);
            row.Children.Add(Label(name, 12, false, dim));
            Children.Add(row);
        }
        if (count != 0) return;
        details.Add(empty);
        Children.Add(Label(empty, 12, false, dim));
    }

    private void ShowBattery(DeviceInfo device)
    {
        bool active = device is { Connected: true } && (!device.IsStale || device.IsSleeping);
        string level = active || device is { Connected: true, CachedCentivolts: not null } ? device.LevelText : "—";
        string status = device?.StatusText ?? (tile.DeviceId == "" ? "等待设备" : "绑定设备未连接");
        if (device != null && tile.Kind == HomeKind.Battery) details.Add(device.DisplayName);
        details.Add(level + "  " + status);
        int value = active ? device.Level : -1;
        var color = StateBrush(device);
        var line = new DockPanel();
        if (tile.Face is BatteryFace.Ring or BatteryFace.Battery)
            line.Children.Add(new Gauge(tile.Face, value, color, track)
            {
                Width = tile.Face == BatteryFace.Ring ? 22 : 26, Height = 22, Margin = new(0, 0, 6, 0)
            });
        var percent = Label(level, tile.Face == BatteryFace.Number ? 29 : 21, true,
            color == accent || device?.IsSleeping == true ? ink : color);
        if (device?.IsSleeping == true) percent.Opacity = device.ValueOpacity;
        percent.Margin = new(0, 0, 8, 0);
        line.Children.Add(percent);
        if (tile.Large) line.Children.Add(Label(status, 11, false, dim));
        Children.Add(line);
        if (!tile.Large) Children.Add(Label(status, 11, false, dim));
        if (tile.Face is BatteryFace.Line or BatteryFace.Segments)
            Children.Add(new Gauge(tile.Face, value, color, track) { Height = 4, Margin = new(0, 7, 0, 0) });
    }

    private sealed class Gauge(BatteryFace face, int level, Brush fill, Brush track) : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 9 || h < 1) return;
            if (face == BatteryFace.Ring)
                BatteryRingDrawing.Draw(dc, new(w / 2, h / 2), Math.Min(w, h) * .43, level, track, fill, true);
            else if (face == BatteryFace.Battery)
            {
                dc.DrawRoundedRectangle(null, new Pen(fill, 1.4), new Rect(1, 5, w - 5, 12), 2, 2);
                dc.DrawRectangle(fill, null, new Rect(w - 2, 9, 2, 4));
                if (level > 0) dc.DrawRectangle(fill, null, new Rect(3, 7, (w - 9) * level / 100, 8));
            }
            else
            {
                int n = face == BatteryFace.Segments ? 10 : 1;
                double width = (w + 2) / n - 2;
                if (width <= 0) return;
                for (int i = 0; i < n; i++)
                {
                    double x = i * (width + 2);
                    dc.DrawRoundedRectangle(track, null, new Rect(x, 0, width, h), 1, 1);
                    double fraction = Math.Clamp(level * n / 100d - i, 0, 1);
                    if (fraction > 0) dc.DrawRoundedRectangle(fill, null, new Rect(x, 0, width * fraction, h), 1, 1);
                }
            }
        }
    }
}
