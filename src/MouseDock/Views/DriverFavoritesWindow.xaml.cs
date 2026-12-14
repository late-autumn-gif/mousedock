using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MouseDock.Services;

namespace MouseDock.Views;

public partial class DriverFavoritesWindow : Window
{
    private readonly Func<string, bool, bool> save;
    private Dictionary<string, string> installed;
    private DriverLauncher.Candidate pending;
    private Button previous;
    private bool expanded;

    internal DriverFavoritesWindow(Func<string, bool, bool> change)
    {
        InitializeComponent();
        HomePalette.Apply(this);
        save = change;
        Loaded += Rescan;
        App.Battery.Refreshed += OnDevices;
        Closed += (_, _) => App.Battery.Refreshed -= OnDevices;
    }

    private void OnDevices(object sender, EventArgs e)
    {
        if (installed != null && pending == null) Render();
    }

    private async void Rescan(object sender, RoutedEventArgs e)
    {
        Scan.IsEnabled = false;
        Summary.Text = "正在检测已安装的驱动…";
        var apps = await Task.Run(DriverLauncher.Installed).ConfigureAwait(false);
        await Dispatcher.InvokeAsync(() =>
        {
            if (!IsLoaded) return;
            installed = apps;
            Scan.IsEnabled = true;
            Render(true);
        });
    }

    private List<DriverLauncher.Candidate> current;
    private void Render(bool force = false)
    {
        var candidates = DriverLauncher.Discover(App.Battery.Devices, installed, App.Settings.Home.Drivers);
        if (!force && current != null && current.SequenceEqual(candidates)) return;
        current = candidates;
        Rows.Children.Clear();
        Summary.Text = $"已检测到 {installed.Count} 个客户端 · {candidates.Count(c => c.Driver.Web != null && c.Models != "")} 个相关网页驱动";
        void Section(string text, IEnumerable<DriverLauncher.Candidate> group)
        {
            if (!group.Any()) return;
            Rows.Children.Add(new TextBlock { Text = text, Foreground = (Brush)Resources["Dim"], FontSize = 12,
                FontWeight = FontWeights.SemiBold, Margin = new(0, 11, 0, 7) });
            foreach (var candidate in group) Rows.Children.Add(Row(candidate));
        }
        Section("根据设备型号推荐", candidates.Where(c => c.Models.Length > 0));
        Section("其他收藏", candidates.Where(c => c.Models.Length == 0 && c.Favorite));
        Section("已安装的驱动", candidates.Where(c => c.Models.Length == 0 && !c.Favorite));
        var other = DriverLauncher.Catalog.Where(d => d.Web != null && !candidates.Any(c => c.Driver == d)).ToArray();
        if (other.Length == 0) return;
        var more = new Button { Content = expanded ? "收起其他网页驱动  ∧" : "浏览其他网页驱动  ∨",
            Foreground = (Brush)Resources["Accent"], Margin = new(0, 8, 0, 8) };
        more.Click += (_, _) => { expanded = !expanded; Render(true); };
        Rows.Children.Add(more);
        if (expanded)
            foreach (var entry in other) Rows.Children.Add(Row(new(entry, "", true, false)));
    }

    private Button Row(DriverLauncher.Candidate candidate)
    {
        var entry = candidate.Driver;
        string detail = !candidate.Available ? "未找到客户端" : candidate.Models.Length > 0 ? candidate.Models :
            entry.Web == null ? entry.Exe : new Uri(entry.Web).Host;
        var panel = new DockPanel();
        var action = new TextBlock { Text = candidate.Favorite ? "✓ 已收藏" : "＋ 添加", FontSize = 12,
            Foreground = (Brush)Resources[candidate.Favorite ? "Dim" : "Accent"], VerticalAlignment = VerticalAlignment.Center,
            Margin = new(10, 0, 0, 0), FontWeight = FontWeights.SemiBold };
        DockPanel.SetDock(action, Dock.Right);
        panel.Children.Add(action);
        var glyph = new Border { Width = 35, Height = 35, CornerRadius = new(10), Background = (Brush)Resources["Wash"],
            Margin = new(0, 0, 10, 0), Child = new TextBlock { FontFamily = new FontFamily("Segoe MDL2 Assets"),
                Text = entry.Web == null ? "\uE7F8" : "\uE774", FontSize = 16, Foreground = (Brush)Resources["Accent"],
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center } };
        panel.Children.Add(glyph);
        var labels = new StackPanel();
        labels.Children.Add(new TextBlock { Text = entry.Name + " · " + entry.Source, FontSize = 13,
            TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeights.SemiBold });
        labels.Children.Add(new TextBlock { Text = detail, Margin = new(0, 3, 0, 0), FontSize = 11.5,
            Foreground = (Brush)Resources["Dim"], TextTrimming = TextTrimming.CharacterEllipsis });
        panel.Children.Add(labels);
        var row = new Button { Content = panel, Tag = entry.Id, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Background = (Brush)Resources["Card"], Margin = new(0, 0, 0, 5), Padding = new(11, 9, 12, 9),
            ToolTip = entry.Name + " · " + detail + (candidate.Favorite ? "\n点击移除收藏" : "") };
        AutomationProperties.SetName(row, (candidate.Favorite ? "移除" : "收藏") + entry.Name + entry.Source);
        row.Click += (_, _) =>
        {
            previous = row;
            pending = candidate;
            Question.Text = candidate.Favorite ? "从驱动收藏中移除？" : "添加到驱动收藏？";
            SelectedName.Text = entry.Name + " · " + entry.Source;
            Location.Text = entry.Web ?? installed.GetValueOrDefault(entry.Id) ?? "未找到客户端";
            Confirm.Content = candidate.Favorite ? "移除" : "添加";
            Confirmation.Visibility = Visibility.Visible;
            Browser.IsEnabled = false;
            Cancel.Focus();
        };
        return row;
    }

    private void ConfirmChange(object sender, RoutedEventArgs e)
    {
        if (pending == null) return;
        if (!save(pending.Driver.Id, !pending.Favorite)) { Error.Visibility = Visibility.Visible; return; }
        Dismiss(sender, e);
        Render(true);
    }

    private void Dismiss(object sender, RoutedEventArgs e)
    {
        pending = null;
        Error.Visibility = Confirmation.Visibility = Visibility.Collapsed;
        Browser.IsEnabled = true;
        previous?.Focus();
    }

    private void MoveWindow(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void CloseBrowser(object sender, RoutedEventArgs e) => Close();

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        if (pending == null) Close();
        else Dismiss(sender, e);
        e.Handled = true;
    }
}
