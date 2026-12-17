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

public partial class LayoutEditorWindow : Window
{
    private readonly Stack<(List<HomeTile> Tiles, HomeTile Selected, bool Restore)> history = new();
    private bool restoreDefaults;
    private List<HomeTile> draft;
    private HomeTile selected;
    private Button pressed, target;
    private Point origin;
    private bool dragging;
    private Brush BrushFor(string key) => (Brush)Resources[key];

    internal LayoutEditorWindow()
    {
        InitializeComponent();
        HomePalette.Apply(this);
        draft = HomeLayout.IncludeDevices(App.Settings.Home.Tiles, App.Battery.VisibleDevices);
        selected = Present().FirstOrDefault(t => !t.Hidden) ?? Present().FirstOrDefault();
        Draw();
    }

    private IEnumerable<HomeTile> Present() => draft.Where(t =>
        t.Kind != HomeKind.Device || HomeLayout.Find(App.Battery.VisibleDevices, t.DeviceId) != null);

    private void MoveWindow(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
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

    private void Draw(bool reveal = false)
    {
        Board.ArrangeCards(Present().Select(tile => ((FrameworkElement)Preview(tile), tile.Large)).ToList());
        FitHeight();
        Empty.Visibility = Board.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!Present().Contains(selected)) selected = Present().FirstOrDefault();
        UpdateSelection(reveal);
    }

    private void FitHeight()
    {
        Height = Catalog.Visibility == Visibility.Visible ? 139 + Choices.Children.Count * 49 : 194 + 96 * Math.Clamp(Board.RowDefinitions.Count, 1, 3);
        if (Error.Visibility == Visibility.Visible) Height += 30;
    }

    private Button Preview(HomeTile tile)
    {
        var content = new Grid();
        var face = new HomeCard(tile, true);
        content.Children.Add(face);
        content.Children.Add(new TextBlock
        {
            Text = "⠿", FontFamily = new FontFamily("Segoe UI Symbol"), FontSize = 16,
            Foreground = BrushFor("Dim"), HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top, Cursor = Cursors.SizeAll, ToolTip = "拖动排序 · Ctrl + 方向键"
        });
        var button = new Button
        {
            Tag = tile, Content = content, Padding = new Thickness(10, 8, 10, 9),
            Background = BrushFor("Card"), HorizontalContentAlignment = HorizontalAlignment.Stretch,
            MinHeight = 88, Opacity = tile.Hidden ? .53 : 1, ToolTip = face.Summary + (tile.Hidden ? "\n已在首页隐藏" : "")
        };
        AutomationProperties.SetName(button, face.Summary);
        button.Click += (_, _) => { button.Focus(); selected = tile; UpdateSelection(); };
        button.GotKeyboardFocus += (_, _) => { selected = tile; UpdateSelection(); };
        button.PreviewMouseLeftButtonDown += (_, e) =>
        {
            selected = tile;
            UpdateSelection();
            pressed = button;
            origin = e.GetPosition(Scroll);
            button.Focus();
            button.CaptureMouse();
            e.Handled = true;
        };
        button.PreviewMouseMove += OnCardMove;
        button.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (pressed != button) return;
            var destination = target?.Tag as HomeTile;
            button.ReleaseMouseCapture();
            if (destination != null) MoveTo(destination);
            e.Handled = true;
        };
        button.LostMouseCapture += (_, _) =>
        {
            pressed = target = null;
            dragging = false;
            button.Cursor = Cursors.Hand;
            UpdateSelection();
        };
        return button;
    }

    private void OnCardMove(object sender, MouseEventArgs e)
    {
        if (pressed != sender || e.LeftButton != MouseButtonState.Pressed) return;
        var point = e.GetPosition(Scroll);
        if (!dragging && !DockWindow.CardDragMoved(point - origin)) return;
        dragging = true;
        pressed.Cursor = Cursors.SizeAll;
        if (point.Y < 15) Scroll.LineUp();
        if (point.Y > Scroll.ActualHeight - 15) Scroll.LineDown();
        var next = Board.Children.OfType<Button>().FirstOrDefault(b => b != pressed &&
            new Rect(b.RenderSize).Contains(e.GetPosition(b)));
        if (next == target) return;
        target = next;
        UpdateSelection();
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
            b.BorderBrush = BrushFor(active || b == target ? "Accent" : "Outline");
            b.BorderThickness = new Thickness(active ? 2 : 1);
            b.Background = BrushFor(b == target ? "Tint" : "Card");
            if (active && reveal) { b.Focus(); b.BringIntoView(); }
        }
        Strip.Visibility = selected == null ? Visibility.Collapsed : Visibility.Visible;
        Undo.IsEnabled = history.Count != 0;
        if (selected == null) return;
        StyleButton.IsEnabled = selected.CanStyle;
        StyleText.Text = selected.CanStyle ? "样式" : "固定样式";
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
        RemoveText.Text = selected.Kind != HomeKind.Device ? "移除" : selected.Hidden ? "在首页显示" : "在首页隐藏";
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
            if (Catalog.IsVisible) HideCatalog(sender, e);
            else Close();
            e.Handled = true;
        }
        if (!Editor.IsVisible || Keyboard.Modifiers != ModifierKeys.Control) return;
        if (e.Key == Key.Z) { UndoChange(sender, e); e.Handled = true; }
        if (selected != null && e.Key is Key.Up or Key.Left or Key.Down or Key.Right)
        {
            var items = Present().ToList();
            int index = items.IndexOf(selected) + (e.Key is Key.Up or Key.Left ? -1 : 1);
            if (index >= 0 && index < items.Count) MoveTo(items[index]);
            e.Handled = true;
        }
    }

    private FrameworkElement Miniature(HomeKind kind, bool wide)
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
                double width = wide ? 37 : 24;
                panel.Children.Add(new Border
                {
                    Background = BrushFor("Outline"), Height = 2, Margin = new(0, 2, 0, 0),
                    Child = new Border { Width = width * device.LevelFraction, HorizontalAlignment = HorizontalAlignment.Left,
                        Background = BrushFor("Accent"), CornerRadius = new(1) }
                });
            }
        }
        return new Border { Width = wide ? 47 : 34, Height = 31, CornerRadius = new(5), Margin = new(0, 0, 5, 0),
            Padding = new(5, 0, 5, 0), Background = BrushFor("Wash"), Child = panel };
    }

    internal void ShowCatalog(object sender, RoutedEventArgs e)
    {
        Choices.Children.Clear();
        foreach (var kind in Enum.GetValues<HomeKind>().Where(k => k != HomeKind.Device))
        {
            var tile = new HomeTile(kind);
            bool added = draft.Any(t => t.Kind == kind);
            var row = new DockPanel { Height = 49 };
            row.Children.Add(Miniature(kind, false));
            row.Children.Add(Miniature(kind, true));
            var label = new DockPanel { Margin = new(10, 0, 6, 0) };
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
                    Foreground = BrushFor("Accent"), Background = BrushFor("Tint"), Padding = new(11, 5, 11, 5) };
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
            label.Children.Add(new TextBlock { Text = tile.Title, FontSize = 14, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new Border { BorderThickness = new(0, 0, 0, 1), BorderBrush = BrushFor("Outline"), Child = label });
            Choices.Children.Add(row);
        }
        Editor.Visibility = Visibility.Collapsed;
        Catalog.Visibility = Visibility.Visible;
        FitHeight();
        Back.Focus();
    }

    private void HideCatalog(object sender, RoutedEventArgs e)
    {
        Catalog.Visibility = Visibility.Collapsed;
        Editor.Visibility = Visibility.Visible;
        FitHeight();
        OpenCatalog.Focus();
    }

    private void CancelEdit(object sender, RoutedEventArgs e) => Close();

    private void Commit(object sender, RoutedEventArgs e)
    {
        if (history.Count == 0) { Close(); return; }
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
            FitHeight();
            return;
        }
        App.Dock?.RefreshDevices();
        Close();
    }
}

internal static class HomePalette
{
    internal static void Apply(Window window)
    {
        var theme = App.Theme;
        var page = theme.BgTop;
        var accent = ColorContrast.Legible(theme.Accent, [page, theme.Surface], 4.5);
        window.Resources["Accent"] = new SolidColorBrush(accent);
        window.Resources["OnAccent"] = new SolidColorBrush(ColorContrast.Ratio(Colors.White, accent) >= 4.5 ? Colors.White : Colors.Black);
        window.Resources["Ink"] = window.Foreground = new SolidColorBrush(theme.Text);
        window.Resources["Dim"] = new SolidColorBrush(ColorContrast.Legible(theme.TextDim, [page]));
        window.Resources["Page"] = new SolidColorBrush(page);
        window.Resources["Card"] = new SolidColorBrush(theme.Surface);
        window.Resources["Outline"] = new SolidColorBrush(theme.Border.A > 0 ? theme.Border : Palette.Mix(theme.Surface, theme.Text, .19));
        window.Resources["Tint"] = new SolidColorBrush(Palette.Mix(theme.Surface, accent, .16));
        window.Resources["Wash"] = new SolidColorBrush(Color.FromArgb(23, accent.R, accent.G, accent.B));
    }
}
