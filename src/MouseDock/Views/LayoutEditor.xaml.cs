using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using MouseDock.Controls;
using MouseDock.Models;
using MouseDock.Services;

namespace MouseDock.Views;

public partial class LayoutEditor : UserControl
{
    private readonly Stack<(List<HomeTile> Tiles, HomeTile Selected, bool Restore)> history = new();
    private bool restoreDefaults;
    private List<HomeTile> draft;
    private HomeTile selected;
    private readonly Action close;
    private Brush BrushFor(string key) => (Brush)Resources[key];

    internal LayoutEditor(Action close)
    {
        this.close = close;
        InitializeComponent();
        HomePalette.Apply(this);
        Unloaded += (_, _) => CancelDrag();
        draft = HomeLayout.IncludeDevices(App.Settings.Home.Tiles, App.Battery.VisibleDevices);
        selected = Present().FirstOrDefault(t => !t.Hidden) ?? Present().FirstOrDefault();
        Draw();
    }

    private IEnumerable<HomeTile> Present() => draft.Where(t =>
        t.Kind != HomeKind.Device || HomeLayout.Find(App.Battery.VisibleDevices, t.DeviceId) != null);

    internal void ApplyPalette()
    {
        CancelDrag();
        HomePalette.Apply(this);
        Draw();
        if (Catalog.Visibility == Visibility.Visible) ShowCatalog(null, null);
    }

    internal void RefreshReadings()
    {
        if (pressed != null) return;
        var devices = App.Battery.VisibleDevices;
        var tiles = HomeLayout.IncludeDevices(draft, devices);
        if (tiles.Count != draft.Count) draft = tiles;
        if (!Present().SequenceEqual(Board.Children.Cast<Button>().Select(b => (HomeTile)b.Tag)))
            Draw();
        else
            foreach (Button card in Board.Children)
            {
                var face = (HomeCard)((Grid)card.Content).Children[0];
                face.Refresh();
                card.ToolTip = face.Summary + (((HomeTile)card.Tag).Hidden ? "\n已在首页隐藏" : "");
                AutomationProperties.SetName(card, face.Summary);
            }
        if (Catalog.Visibility == Visibility.Visible) UpdateBatteryPreviews();
    }

    private void Remember()
    {
        if (history.Count >= 60)
        {
            var recent = history.Take(59).Reverse().ToArray();
            history.Clear();
            foreach (var item in recent) history.Push(item);
        }
        history.Push((new(draft), selected, restoreDefaults));
        restoreDefaults = false;
    }

    internal event Action<double> HeightRequested;

    internal void RequestHeight() => HeightRequested?.Invoke(Catalog.Visibility == Visibility.Visible
        ? 370 : 182 + Math.Clamp(Board.RowDefinitions.Count, 1, 3) * 106);

    private void Draw(bool reveal = false)
    {
        Board.ArrangeCards(Present().Select(tile => ((FrameworkElement)Preview(tile), tile.Large)).ToList());
        Empty.Visibility = Board.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!Present().Contains(selected)) selected = Present().FirstOrDefault();
        RequestHeight();
        UpdateSelection(reveal);
    }

    private Button Preview(HomeTile tile)
    {
        var content = new Grid();
        var face = new HomeCard(tile, true);
        content.Children.Add(face);
        // 透明命中区比六个圆点大，卡片其余位置只负责选中。
        var dots = new UniformGrid { Rows = 3, Columns = 2, Width = 12, Height = 18, IsHitTestVisible = false };
        for (int i = 0; i < 6; i++)
            dots.Children.Add(new System.Windows.Shapes.Ellipse { Width = 3.2, Height = 3.2, Fill = BrushFor("Dim") });
        var handle = new Border
        {
            Child = dots, Background = Brushes.Transparent, Width = 30, Height = 30, Margin = new(0, -6, -6, 0),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Cursor = Cursors.SizeAll, ToolTip = "按住拖动排序 · Ctrl + 方向键"
        };
        AutomationProperties.SetName(handle, "拖动排序");
        content.Children.Add(handle);
        var button = new Button
        {
            Tag = tile, Content = content, Padding = new Thickness(8, 9, 8, 9),
            Background = BrushFor("Card"), HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch, MinHeight = 94,
            Opacity = tile.Hidden ? .53 : 1, ToolTip = face.Summary + (tile.Hidden ? "\n已在首页隐藏" : "")
        };
        AutomationProperties.SetName(button, face.Summary);
        button.Click += (_, _) => { button.Focus(); selected = tile; UpdateSelection(); };
        button.GotKeyboardFocus += (_, _) => { selected = tile; UpdateSelection(); };
        handle.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (pressed != null || !button.CaptureMouse()) return;
            BeginDrag(button, e.GetPosition(Scroll));
            e.Handled = true;
        };
        button.PreviewMouseMove += (_, e) =>
        {
            if (pressed != button) return;
            if (e.LeftButton == MouseButtonState.Pressed) DragTo(e.GetPosition(Scroll));
            else CancelDrag();
            e.Handled = true;
        };
        button.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (pressed != button) return;
            FinishDrag(true);
            e.Handled = true;
        };
        button.LostMouseCapture += (_, _) => { if (pressed == button) CancelDrag(); };
        return button;
    }

    internal void MoveTo(HomeTile destination)
    {
        int index = draft.IndexOf(destination);
        if (index < 0 || destination == selected || selected == null) return;
        Remember();
        draft.Remove(selected);
        draft.Insert(index, selected);
        Draw(true);
    }

    private void UpdateSelection(bool reveal = false)
    {
        foreach (Button b in Board.Children)
        {
            bool active = (HomeTile)b.Tag == selected;
            b.BorderBrush = BrushFor(active ? "Accent" : "Outline");
            b.BorderThickness = new Thickness(active ? 2 : 1);
            b.Padding = active ? new Thickness(8, 9, 8, 9) : new Thickness(9, 10, 9, 10);
            b.Background = BrushFor("Card");
            if (active && reveal) { b.Focus(); b.BringIntoView(); }
        }
        Strip.Visibility = selected == null ? Visibility.Collapsed : Visibility.Visible;
        Undo.IsEnabled = history.Count != 0;
        if (selected == null) return;
        StyleButton.IsEnabled = selected.CanStyle;
        StyleText.Text = selected.CanStyle ? "样式" : "固定";
        StyleGlyph.Text = selected.CanStyle ? selected.Face switch
        {
            BatteryFace.Line => "\uE921", BatteryFace.Ring => "\uEA3A", BatteryFace.Number => "\uE8D2",
            BatteryFace.Segments => "\uECA5", _ => "\uE83F"
        } : "";
        StyleArrow.Visibility = selected.CanStyle ? Visibility.Visible : Visibility.Collapsed;
        StyleButton.ToolTip = selected.CanStyle ? HomeCard.Styles[(int)selected.Face] : null;
        Small.Background = selected.Large ? Brushes.Transparent : BrushFor("Tint");
        Large.Background = selected.Large ? BrushFor("Tint") : Brushes.Transparent;
        Small.FontWeight = selected.Large ? FontWeights.Normal : FontWeights.Bold;
        Large.FontWeight = selected.Large ? FontWeights.Bold : FontWeights.Normal;
        RemoveText.Text = selected.Kind != HomeKind.Device ? "移除" : selected.Hidden ? "显示" : "隐藏";
        RemoveGlyph.Text = selected.Kind != HomeKind.Device ? "\uE74D" : selected.Hidden ? "\uE7B3" : "\uED1A";
        AutomationProperties.SetName(Remove, RemoveText.Text);
    }

    private void Replace(HomeTile tile)
    {
        if (tile == selected) return;
        Remember();
        draft[draft.IndexOf(selected)] = tile;
        selected = tile;
        Draw(true);
    }

    private void ResizeTile(object sender, RoutedEventArgs e) => Replace(selected with { Large = sender == Large });

    private void ToggleTile(object sender, RoutedEventArgs e)
    {
        if (selected.Kind == HomeKind.Device) { Replace(selected with { Hidden = !selected.Hidden }); return; }
        Remember();
        int index = draft.IndexOf(selected);
        draft.RemoveAt(index);
        selected = draft.ElementAtOrDefault(Math.Min(index, draft.Count - 1));
        Draw(true);
    }

    private void ChooseStyle(object sender, RoutedEventArgs e)
    {
        var menu = App.CreateThemedMenu(StyleButton, true);
        menu.Placement = PlacementMode.Bottom;
        StyleButton.ContextMenu = menu;
        menu.Closed += (_, _) => StyleButton.ClearValue(ContextMenuProperty);
        foreach (var style in Enum.GetValues<BatteryFace>())
        {
            var option = App.MenuAction(HomeCard.Styles[(int)style], () => Replace(selected with { Face = style }));
            option.IsChecked = selected.Face == style;
            menu.Items.Add(option);
        }
        menu.IsOpen = true;
    }

    private void UndoChange(object sender, RoutedEventArgs e)
    {
        if (!history.TryPop(out var state)) return;
        (draft, selected, restoreDefaults) = state;
        Draw(true);
    }

    private void Restore(object sender, RoutedEventArgs e)
    {
        Remember();
        draft = HomeLayout.IncludeDevices([], App.Battery.VisibleDevices);
        restoreDefaults = true;
        selected = draft.FirstOrDefault();
        HideCatalog(sender, e);
        Draw(true);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (pressed != null) CancelDrag();
            else if (Catalog.IsVisible) HideCatalog(sender, e);
            else close();
            e.Handled = true;
        }
        if (pressed != null || !Editor.IsVisible || Keyboard.Modifiers != ModifierKeys.Control) return;
        if (e.Key == Key.Z) { UndoChange(sender, e); e.Handled = true; }
        if (selected != null && e.Key is Key.Up or Key.Left or Key.Down or Key.Right)
        {
            var items = Present().ToList();
            int index = items.IndexOf(selected) + (e.Key is Key.Up or Key.Left ? -1 : 1);
            if (index >= 0 && index < items.Count) MoveTo(items[index]);
            e.Handled = true;
        }
    }

    private void UpdateBatteryPreviews()
    {
        if (Choices.Children.Count == 0 || Choices.Children[0] is not DockPanel row) return;
        row.Children[0] = Miniature(HomeKind.Battery);
    }

    private FrameworkElement Miniature(HomeKind kind)
    {
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var device = kind == HomeKind.Battery ? App.Battery.VisibleDevices.FirstOrDefault() : null;
        bool fresh = device is { Connected: true, IsStale: false, HasLevel: true, CachedCentivolts: null };
        if (kind == HomeKind.Overview)
        {
            for (int i = 0; i < 3; i++) panel.Children.Add(new Border
            {
                Height = 2, Margin = new(0, 2, i * 3, 1), CornerRadius = new(1), Background = BrushFor("Accent")
            });
        }
        else
        {
            var icon = new TextBlock
            {
                Text = kind switch { HomeKind.Battery => fresh ? device.LevelText : "—", HomeKind.Low => "\uE945", HomeKind.Drivers => "\uE734",
                    HomeKind.Timeline => "\uE81C", _ => "" },
                FontFamily = new FontFamily(kind == HomeKind.Battery ? "Segoe UI" : "Segoe MDL2 Assets"),
                FontWeight = FontWeights.SemiBold, FontSize = kind == HomeKind.Battery ? 11 : 14,
                Foreground = BrushFor("Accent"), HorizontalAlignment = HorizontalAlignment.Center
            };
            panel.Children.Add(new Viewbox { Child = icon, StretchDirection = StretchDirection.DownOnly });
            if (fresh)
            {
                const double width = 30;
                panel.Children.Add(new Border
                {
                    Background = BrushFor("Outline"), Height = 2, Margin = new(0, 2, 0, 0),
                    Child = new Border { Width = width * device.LevelFraction, HorizontalAlignment = HorizontalAlignment.Left,
                        Background = BrushFor("Accent"), CornerRadius = new(1) }
                });
            }
        }
        return new Border { Width = 40, Height = 34, CornerRadius = new(8), Margin = new(0, 0, 8, 0),
            Padding = new(5, 0, 5, 0), Background = BrushFor("Wash"), Child = panel };
    }

    internal void ShowCatalog(object sender, RoutedEventArgs e)
    {
        CancelDrag();
        Choices.Children.Clear();
        foreach (var kind in Enum.GetValues<HomeKind>().Where(k => k != HomeKind.Device))
        {
            var tile = new HomeTile(kind);
            bool added = draft.Any(t => t.Kind == kind);
            var row = new DockPanel { Height = 49 };
            row.Children.Add(Miniature(kind));
            var label = new DockPanel { Margin = new(3, 0, 2, 0) };
            if (added)
            {
                var check = new TextBlock { Text = "✓  已添加", VerticalAlignment = VerticalAlignment.Center,
                    Foreground = BrushFor("Dim"), Margin = new(0, 0, 6, 0), FontSize = 12 };
                DockPanel.SetDock(check, Dock.Right);
                label.Children.Add(check);
            }
            else
            {
                var add = new Button { Content = "＋ 添加", Tag = kind, VerticalAlignment = VerticalAlignment.Center,
                    Foreground = BrushFor("Accent"), Background = BrushFor("Tint"), Padding = new(6, 5, 6, 5) };
                AutomationProperties.SetName(add, "添加" + tile.Title);
                add.Click += (_, _) =>
                {
                    Remember();
                    draft.Add(tile);
                    selected = tile;
                    HideCatalog(sender, e);
                    Draw(true);
                };
                DockPanel.SetDock(add, Dock.Right);
                label.Children.Add(add);
            }
            label.Children.Add(new TextBlock { Text = tile.Title, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new Border { BorderThickness = new(0, 0, 0, 1), BorderBrush = BrushFor("Outline"), Child = label });
            Choices.Children.Add(row);
        }
        Editor.Visibility = Visibility.Collapsed;
        Catalog.Visibility = Visibility.Visible;
        RequestHeight();
        Back.Focus();
    }

    private void HideCatalog(object sender, RoutedEventArgs e)
    {
        Catalog.Visibility = Visibility.Collapsed;
        RequestHeight();
        Choices.Children.Clear();
        Editor.Visibility = Visibility.Visible;
        OpenCatalog.Focus();
    }

    private void CancelEdit(object sender, RoutedEventArgs e) => close();

    private void Commit(object sender, RoutedEventArgs e)
    {
        if (history.Count == 0) { close(); return; }
        var home = App.Settings.Home.Clone();
        home.Tiles = restoreDefaults ? [] : [.. draft];
        if (!home.Tiles.Any(t => t.Kind == HomeKind.Timeline)) home.History.Clear();
        home.Observe(App.Battery.VisibleDevices, DateTimeOffset.Now);
        var previous = App.Settings.Home;
        App.Settings.Home = home;
        if (!SettingsStore.TrySave(App.Settings))
        {
            App.Settings.Home = previous;
            Error.Visibility = Visibility.Visible;
            return;
        }
        close();
    }
}

internal static class HomePalette
{
    internal static void Apply(Control window)
    {
        var theme = App.Theme;
        var page = theme.BgTop;
        var basis = Palette.InterfaceAccent(theme, App.Settings);
        var tint = Palette.Mix(theme.Surface, basis, .10);
        var wash = Palette.Mix(tint, basis, .09);
        var accent = ColorContrast.Legible(basis, [page, theme.Surface, tint, wash]);
        window.Resources["Accent"] = new SolidColorBrush(accent);
        window.Resources["OnAccent"] = new SolidColorBrush(ColorContrast.Ratio(Colors.White, accent) >= 4.5 ? Colors.White : Colors.Black);
        window.Resources["Ink"] = window.Foreground = new SolidColorBrush(theme.Text);
        window.Resources["Dim"] = new SolidColorBrush(ColorContrast.Legible(theme.TextDim, [page]));
        window.Resources["Page"] = new SolidColorBrush(page);
        window.Resources["Raised"] = new SolidColorBrush(theme.IsLight ? Palette.Mix(theme.Surface, accent, .10) : Palette.ElevatedSurface(theme));
        window.Resources["Card"] = new SolidColorBrush(theme.Surface);
        window.Resources["Outline"] = new SolidColorBrush(theme.Border.A > 0 ? theme.Border : Palette.Mix(theme.Surface, theme.Text, .19));
        window.Resources["Tint"] = new SolidColorBrush(tint);
        window.Resources["Wash"] = new SolidColorBrush(Color.FromArgb(23, accent.R, accent.G, accent.B));
    }
}
