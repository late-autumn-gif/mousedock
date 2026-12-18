using System;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Services.Detection;

namespace MouseDock.Views;

/// <summary>
/// Reusable DPI editor. The full layout is hosted by DpiWindow; the compact
/// layout is docked under a device card and keeps every control inside a small tile.
/// </summary>
internal sealed class DpiEditor : UserControl
{
    private readonly DpiService service;
    private readonly DeviceInfo device;
    private readonly bool compact;
    private readonly SolidColorBrush ink = new(), dim = new(), accent = new(), surface = new(), border = new(),
        selected = new(), hover = new(), chip = new(), background = new();
    private TextBlock note, stageTitle;
    private Button refresh, customToggle;
    private Border customPanel;
    private DpiSnapshot snapshot;
    private CancellationTokenSource operation;
    private bool busy, closed, updatingValue, suppressStageSwitch;
    private int generation;

    private sealed record StageChoice(int Index, string Label, string ShortLabel);

    internal TextBlock subtitle { get; private set; }
    internal TextBlock CurrentText { get; } = new()
    {
        FontWeight = FontWeights.SemiBold,
        TextTrimming = TextTrimming.CharacterEllipsis,
        TextWrapping = TextWrapping.NoWrap
    };
    internal TextBlock StatusText { get; } = new()
    {
        TextTrimming = TextTrimming.CharacterEllipsis,
        TextWrapping = TextWrapping.NoWrap
    };
    internal ListBox StageSelector { get; } = new();
    internal TextBox ValueEditor { get; } = new();
    internal Slider ValueSlider { get; } = new();
    internal Button SaveButton { get; private set; }
    internal Button SwitchButton { get; private set; }
    internal Button RefreshButton => refresh;
    internal SolidColorBrush WindowBackground => background;

    internal DpiEditor(DpiService service, DeviceInfo device, ThemePreset theme, bool compact = false)
    {
        this.service = service;
        this.device = device;
        this.compact = compact;
        FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");

        var body = new StackPanel { Margin = new Thickness(compact ? 0 : 22) };
        Content = new ScrollViewer
        {
            Content = body,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = compact ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto
        };
        Resources["DpiInk"] = ink;
        Resources["DpiTextDim"] = dim;
        Resources["DpiAccent"] = accent;
        Resources["DpiSurface"] = surface;
        Resources["DpiBorder"] = border;
        Resources["DpiSelected"] = selected;
        Resources["DpiHover"] = hover;
        Resources["DpiChip"] = chip;

        if (compact) BuildCompact(body);
        else BuildFull(body);

        StageSelector.SelectionChanged += async (_, e) =>
        {
            SelectStage();
            if (!compact || suppressStageSwitch || busy || snapshot is null || snapshot.CurrentOnly ||
                !snapshot.Writable || e.AddedItems.Count == 0) return;
            // A compact stage chip is a direct switch; the full window keeps its explicit save/switch actions.
            var choice = (StageChoice)e.AddedItems[0];
            if (choice.Index == snapshot.Active) return;
            await SubmitAsync(true);
        };

        AutomationProperties.SetName(StageSelector, "DPI 档位");
        AutomationProperties.SetName(ValueEditor, "所选 DPI 数值");
        AutomationProperties.SetName(ValueSlider, "DPI 调节滑块");
        ApplyTheme(theme);
        RenderSnapshot(null);
        device.PropertyChanged += DeviceChanged;
    }

    private void BuildFull(StackPanel body)
    {
        var heading = new Grid();
        heading.ColumnDefinitions.Add(new());
        heading.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var name = Label(device.DisplayName, 18, true);
        name.Margin = new Thickness(0, 0, 10, 0);
        heading.Children.Add(name);
        refresh = Command("\uE72C", "重新读取");
        Grid.SetColumn(refresh, 1);
        heading.Children.Add(refresh);
        body.Children.Add(heading);

        body.Children.Add(Label("DPI", 12));
        var current = new StackPanel { Margin = new Thickness(0, 18, 0, 18) };
        CurrentText.FontSize = 28;
        CurrentText.Margin = new Thickness(0, 5, 0, 0);
        current.Children.Add(Label("当前 DPI", 12));
        current.Children.Add(CurrentText);
        subtitle = Label("", 12);
        subtitle.Margin = new Thickness(0, 6, 0, 0);
        current.Children.Add(subtitle);
        body.Children.Add(current);

        body.Children.Add(new Border { Height = 1, Background = border, Margin = new Thickness(0, 0, 0, 16) });
        stageTitle = Label("档位", 13, true);
        body.Children.Add(stageTitle);
        ConfigureStages();
        body.Children.Add(StageSelector);

        var input = CreateInputRow();
        input.Margin = new Thickness(0, 10, 0, 0);
        body.Children.Add(input);
        ValueSlider.Minimum = 200;
        ValueSlider.Maximum = 50000;
        ValueSlider.SmallChange = 1;
        ValueSlider.TickFrequency = 1;
        ValueSlider.Height = 22;
        ConfigureSlider();
        body.Children.Add(ValueSlider);

        note = Label("", 11);
        note.Margin = new Thickness(0, 6, 0, 0);
        body.Children.Add(note);

        var commands = CreateCommands();
        commands.Margin = new Thickness(0, 16, 0, 0);
        body.Children.Add(commands);

        customToggle = null;
        customPanel = null;
        StatusText.FontSize = 12;
        StatusText.Margin = new Thickness(0, 8, 0, 0);
        StatusText.Foreground = dim;
        body.Children.Add(StatusText);
    }

    private void BuildCompact(StackPanel body)
    {
        // One small identity chip replaces the wrapped device name. The full name
        // appears only in a delayed tooltip after the pointer settles.
        var top = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        top.ColumnDefinitions.Add(new());
        top.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var identity = new Border
        {
            Background = hover,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(6, 2, 6, 2),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = $"{device.DisplayName} · DPI 设置"
        };
        ToolTipService.SetInitialShowDelay(identity, 500);
        identity.Child = new TextBlock
        {
            Text = "DPI",
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = accent
        };
        top.Children.Add(identity);

        refresh = Command("\uE72C", "重新读取 DPI", iconOnly: true);
        refresh.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(refresh, 1);
        top.Children.Add(refresh);
        body.Children.Add(top);

        CurrentText.FontSize = 18;
        CurrentText.Margin = new Thickness(0, 1, 0, 0);
        var current = new StackPanel();
        current.Children.Add(CurrentText);
        subtitle = Label("", 10);
        subtitle.Margin = new Thickness(0, 1, 0, 0);
        current.Children.Add(subtitle);
        body.Children.Add(current);

        var stageHeader = new Grid { Margin = new Thickness(0, 5, 0, 3) };
        stageHeader.ColumnDefinitions.Add(new());
        stageHeader.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        stageTitle = Label("档位", 10, true);
        stageTitle.VerticalAlignment = VerticalAlignment.Center;
        stageHeader.Children.Add(stageTitle);
        customToggle = Link("自定义 ▾");
        customToggle.Margin = new Thickness(4, 0, 0, 0);
        customToggle.VerticalAlignment = VerticalAlignment.Center;
        customToggle.Click += (_, _) => SetCustomOpen(customPanel.Visibility != Visibility.Visible);
        Grid.SetColumn(customToggle, 1);
        stageHeader.Children.Add(customToggle);
        body.Children.Add(stageHeader);

        ConfigureStages();
        StageSelector.Margin = new Thickness(0);
        body.Children.Add(StageSelector);

        customPanel = new Border
        {
            Visibility = Visibility.Collapsed,
            Background = hover,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(6),
            Margin = new Thickness(0, 3, 0, 0)
        };
        var customBody = new StackPanel();
        customBody.Children.Add(CreateInputRow());
        ConfigureSlider();
        ValueSlider.Height = 18;
        ValueSlider.Margin = new Thickness(0, 2, 0, 0);
        customBody.Children.Add(ValueSlider);
        var commands = CreateCommands();
        commands.Margin = new Thickness(0, 4, 0, 0);
        customBody.Children.Add(commands);
        customPanel.Child = customBody;
        body.Children.Add(customPanel);

        note = Label("", 10);
        note.Margin = new Thickness(0, 3, 0, 0);
        body.Children.Add(note);

        StatusText.FontSize = 10;
        StatusText.Margin = new Thickness(0, 3, 0, 0);
        StatusText.Foreground = dim;
        body.Children.Add(StatusText);
    }

    private Grid CreateInputRow()
    {
        var input = new Grid();
        input.ColumnDefinitions.Add(new() { Width = new GridLength(compact ? 72 : 150) });
        input.ColumnDefinitions.Add(new());
        ValueEditor.FontSize = compact ? 14 : 22;
        ValueEditor.MinWidth = compact ? 68 : 120;
        ValueEditor.Height = compact ? 26 : double.NaN;
        ValueEditor.Padding = compact ? new Thickness(5, 2, 5, 2) : new Thickness(2);
        ValueEditor.VerticalContentAlignment = VerticalAlignment.Center;
        ValueEditor.Foreground = ink;
        ValueEditor.Background = surface;
        ValueEditor.BorderBrush = border;
        ValueEditor.BorderThickness = new Thickness(1);
        ValueEditor.PreviewTextInput += (_, e) => e.Handled = e.Text.Any(c => c < '0' || c > '9');
        ValueEditor.TextChanged += (_, __) =>
        {
            if (updatingValue || !int.TryParse(ValueEditor.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int value)) return;
            updatingValue = true;
            ValueSlider.Value = Math.Clamp(value, ValueSlider.Minimum, ValueSlider.Maximum);
            updatingValue = false;
        };
        ValueEditor.KeyDown += async (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; await SubmitAsync(false); } };
        input.Children.Add(ValueEditor);
        var units = Label(compact ? "DPI" : "DPI  ·  X / Y", compact ? 10 : 12);
        units.Margin = new Thickness(compact ? 7 : 12, 0, 0, 0);
        units.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(units, 1);
        input.Children.Add(units);
        return input;
    }

    private void ConfigureSlider()
    {
        ValueSlider.VerticalAlignment = VerticalAlignment.Center;
        ValueSlider.ValueChanged += (_, e) =>
        {
            if (updatingValue) return;
            updatingValue = true;
            ValueEditor.Text = Math.Round(e.NewValue).ToString(CultureInfo.InvariantCulture);
            updatingValue = false;
        };
    }

    private Grid CreateCommands()
    {
        var commands = new Grid();
        commands.ColumnDefinitions.Add(new());
        commands.ColumnDefinitions.Add(new());
        SaveButton = Command("\uE74E", compact ? "保存数值" : "保存此档数值", compact: compact);
        SaveButton.Margin = new Thickness(0, 0, 4, 0);
        SwitchButton = Command("\uE768", compact ? "切换档位" : "切换到此档", compact: compact);
        SwitchButton.Margin = new Thickness(4, 0, 0, 0);
        Grid.SetColumn(SwitchButton, 1);
        commands.Children.Add(SaveButton);
        commands.Children.Add(SwitchButton);
        SaveButton.Click += async (_, __) => await SubmitAsync(false);
        SwitchButton.Click += async (_, __) => await SubmitAsync(true);
        return commands;
    }

    private void ConfigureStages()
    {
        StageSelector.Background = compact ? Brushes.Transparent : background;
        StageSelector.Foreground = ink;
        StageSelector.BorderThickness = new Thickness(0);
        StageSelector.Padding = new Thickness(0);
        StageSelector.SelectionMode = SelectionMode.Single;
        StageSelector.Focusable = false;
        ScrollViewer.SetHorizontalScrollBarVisibility(StageSelector, ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(StageSelector, ScrollBarVisibility.Disabled);

        if (compact)
        {
            StageSelector.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(WrapPanel)));
            var chip = new FrameworkElementFactory(typeof(Border));
            chip.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            chip.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            chip.SetBinding(Border.BackgroundProperty, new Binding(nameof(Control.Background))
            {
                RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(ListBoxItem), 1)
            });
            chip.SetBinding(Border.BorderBrushProperty, new Binding(nameof(Control.BorderBrush))
            {
                RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(ListBoxItem), 1)
            });
            chip.SetValue(Border.PaddingProperty, new Thickness(2));
            var text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetBinding(TextBlock.TextProperty, new Binding(nameof(StageChoice.ShortLabel)));
            text.SetBinding(AutomationProperties.NameProperty, new Binding(nameof(StageChoice.Label)));
            text.SetValue(TextBlock.FontSizeProperty, 10d);
            text.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
            text.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Center);
            text.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
            text.SetValue(TextBlock.ForegroundProperty, new DynamicResourceExtension("DpiInk"));
            chip.AppendChild(text);
            StageSelector.ItemTemplate = new DataTemplate { VisualTree = chip };

            var itemStyle = new Style(typeof(ListBoxItem));
            itemStyle.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("DpiChip")));
            itemStyle.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("DpiInk")));
            itemStyle.Setters.Add(new Setter(Control.BorderBrushProperty, new DynamicResourceExtension("DpiBorder")));
            itemStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
            itemStyle.Setters.Add(new Setter(FrameworkElement.WidthProperty, 48d));
            itemStyle.Setters.Add(new Setter(FrameworkElement.HeightProperty, 26d));
            itemStyle.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0, 0, 3, 3)));
            itemStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
            itemStyle.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
            var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hoverTrigger.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("DpiHover")));
            itemStyle.Triggers.Add(hoverTrigger);
            var selectedTrigger = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
            selectedTrigger.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("DpiSelected")));
            selectedTrigger.Setters.Add(new Setter(Control.BorderBrushProperty, new DynamicResourceExtension("DpiAccent")));
            itemStyle.Triggers.Add(selectedTrigger);
            StageSelector.ItemContainerStyle = itemStyle;
            return;
        }

        var panelFactory = new FrameworkElementFactory(typeof(UniformGrid));
        panelFactory.SetValue(UniformGrid.ColumnsProperty, 4);
        StageSelector.ItemsPanel = new ItemsPanelTemplate(panelFactory);
        var rowFactory = new FrameworkElementFactory(typeof(TextBlock));
        rowFactory.SetBinding(TextBlock.TextProperty, new Binding(nameof(StageChoice.Label)));
        rowFactory.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Center);
        rowFactory.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        rowFactory.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
        StageSelector.ItemTemplate = new DataTemplate { VisualTree = rowFactory };
        var fullStyle = new Style(typeof(ListBoxItem));
        fullStyle.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("DpiSurface")));
        fullStyle.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("DpiInk")));
        fullStyle.Setters.Add(new Setter(Control.BorderBrushProperty, new DynamicResourceExtension("DpiBorder")));
        fullStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
        fullStyle.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0, 0, 5, 5)));
        fullStyle.Setters.Add(new Setter(FrameworkElement.HeightProperty, 64d));
        fullStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        fullStyle.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
        var fullSelected = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
        fullSelected.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("DpiSelected")));
        fullSelected.Setters.Add(new Setter(Control.BorderBrushProperty, new DynamicResourceExtension("DpiAccent")));
        fullStyle.Triggers.Add(fullSelected);
        StageSelector.ItemContainerStyle = fullStyle;
    }

    private TextBlock Label(string value, double size, bool bold = false) => new()
    {
        Text = value, FontSize = size,
        Foreground = size <= 12 ? dim : ink,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        TextTrimming = TextTrimming.CharacterEllipsis,
        TextWrapping = TextWrapping.NoWrap,
        VerticalAlignment = VerticalAlignment.Center
    };

    private Button Command(string icon, string label, bool compact = false, bool iconOnly = false)
    {
        UIElement content;
        if (iconOnly)
        {
            content = new TextBlock
            {
                Text = icon, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 14,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
        }
        else
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            panel.Children.Add(new TextBlock
            {
                Text = icon, FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = compact ? 11 : 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0)
            });
            panel.Children.Add(new TextBlock
            {
                Text = label, FontSize = compact ? 10 : 12, VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            content = panel;
        }
        var button = new Button
        {
            Content = content,
            Padding = iconOnly ? new Thickness(0) : compact ? new Thickness(5, 3, 5, 3) : new Thickness(8, 6, 8, 6),
            MinWidth = iconOnly ? 24 : compact ? 0 : 0,
            MinHeight = iconOnly ? 24 : compact ? 26 : 32,
            Foreground = ink, Background = surface, BorderBrush = border,
            BorderThickness = new Thickness(1), Cursor = Cursors.Hand, ToolTip = label
        };
        ToolTipService.SetInitialShowDelay(button, 500);
        return button;
    }

    private Button Link(string label)
    {
        var button = new Button
        {
            Content = label, FontSize = 10, Foreground = dim, Background = Brushes.Transparent,
            BorderThickness = new Thickness(0), Padding = new Thickness(2, 1, 2, 1),
            MinHeight = 20, Cursor = Cursors.Hand, ToolTip = label
        };
        ToolTipService.SetInitialShowDelay(button, 500);
        return button;
    }

    private void SetCustomOpen(bool open)
    {
        if (customPanel == null) return;
        customPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        customToggle.Content = open ? "收起" : "自定义 ▾";
        customToggle.ToolTip = open ? "收起自定义数值" : "展开自定义数值";
    }

    internal void ApplyTheme(ThemePreset theme)
    {
        Tint(ink, theme.Text);
        Tint(dim, theme.TextDim);
        Tint(accent, theme.Accent);
        Tint(background, theme.BgTop);
        Tint(surface, theme.Surface == default ? (theme.IsLight ? Colors.White : Color.FromRgb(37, 39, 43)) : theme.Surface);
        Tint(border, theme.Border == default ? (theme.IsLight ? Color.FromRgb(210, 213, 218) : Color.FromRgb(76, 79, 85)) : theme.Border);
        Tint(selected, Color.FromArgb(theme.IsLight ? (byte)45 : (byte)65, theme.Accent.R, theme.Accent.G, theme.Accent.B));
        Tint(hover, Color.FromArgb(theme.IsLight ? (byte)26 : (byte)38, theme.Accent.R, theme.Accent.G, theme.Accent.B));
        Tint(chip, Color.FromArgb(theme.IsLight ? (byte)14 : (byte)20, theme.Text.R, theme.Text.G, theme.Text.B));
    }

    // A binding keeps shared brushes mutable when WPF seals a style or renders the editor.
    private static void Tint(SolidColorBrush brush, Color color) =>
        BindingOperations.SetBinding(brush, SolidColorBrush.ColorProperty, new Binding { Source = color });

    private void DeviceChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(DeviceInfo.Connected) or nameof(DeviceInfo.RecognitionEnabled))) return;
        if (device.Connected && device.RecognitionEnabled) return;
        Dispatcher.InvokeAsync(() =>
        {
            generation++;
            operation?.Cancel();
            service.Invalidate(device.Id);
            busy = false;
            RenderSnapshot(null);
            StatusText.Text = "设备已断开或停止识别";
        });
    }

    internal void RenderSnapshot(DpiSnapshot state, int? selectedStage = null)
    {
        snapshot = state;
        // A confirmed read updates the card immediately instead of waiting for the next scan.
        if (state != null && state.Current.X > 0) device.Dpi = state.Current.X;
        CurrentText.Text = state?.Current.Label ?? "DPI 未确认";
        bool currentOnly = state?.CurrentOnly == true;
        subtitle.Text = state == null ? "" : state.ScanOnly
            ? $"扫描于 {state.CapturedAt.LocalDateTime:HH:mm:ss} · 只读"
            : currentOnly ? "" : state.Context.StartsWith("live:")
                ? state.Note
                : $"当前第 {state.Active + 1} 档 · {state.Stages.Count} 档" +
                    (state.Writable ? "" : state.Family == DpiFamily.ModernMhub ? " · 实时读取，档位切换见设备卡片" : " · 只读");
        stageTitle.Visibility = StageSelector.Visibility = SwitchButton.Visibility = currentOnly ? Visibility.Collapsed : Visibility.Visible;
        string saveLabel = currentOnly ? "保存 DPI" :
            state?.Family == DpiFamily.ValkyrieLegacy64 ? "保存并切到此档" : compact ? "保存数值" : "保存此档数值";
        ((TextBlock)((StackPanel)SaveButton.Content).Children[1]).Text = saveLabel;
        SaveButton.ToolTip = saveLabel;
        Grid.SetColumnSpan(SaveButton, currentOnly ? 2 : 1);
        note.Text = state?.Note ?? "";
        suppressStageSwitch = true;
        StageSelector.ItemsSource = currentOnly ? null : state?.Stages.Select((row, index) => new StageChoice(index,
            $"第 {index + 1} 档{(index == state.Active ? " · 使用中" : "")}\n{(row.X == row.Y ? row.X.ToString() : row.X + "/" + row.Y)}",
            row.X == row.Y ? row.X.ToString(CultureInfo.InvariantCulture) :
                row.X.ToString(CultureInfo.InvariantCulture) + "/" + row.Y.ToString(CultureInfo.InvariantCulture))).ToArray();
        StageSelector.SelectedIndex = state == null || currentOnly ? -1
            : selectedStage.HasValue && selectedStage.Value >= 0 && selectedStage.Value < state.Stages.Count ? selectedStage.Value : state.Active;
        suppressStageSwitch = false;
        ValueSlider.Minimum = state?.Minimum ?? 200;
        ValueSlider.Maximum = state?.Maximum ?? 50000;
        ValueSlider.TickFrequency = Math.Max(1, state?.Step ?? 1);
        ValueSlider.SmallChange = Math.Max(1, state?.Step ?? 1);
        if (compact && customPanel != null)
            SetCustomOpen(currentOnly && state?.Writable == true);
        SelectStage();
        UpdateEnabled();
    }

    private void SelectStage()
    {
        int index = snapshot?.CurrentOnly == true ? 0 : StageSelector.SelectedIndex;
        ValueEditor.Text = snapshot != null && index >= 0 && index < snapshot.Stages.Count
            ? snapshot.Stages[index].X.ToString(CultureInfo.InvariantCulture) : "";
    }

    private void UpdateEnabled()
    {
        refresh.IsEnabled = !busy && device.Connected && device.RecognitionEnabled;
        StageSelector.IsEnabled = !busy && snapshot != null;
        ValueEditor.IsEnabled = ValueSlider.IsEnabled = SaveButton.IsEnabled = !busy && snapshot?.Writable == true;
        SwitchButton.IsEnabled = SaveButton.IsEnabled && snapshot?.CurrentOnly == false;
        if (customToggle == null) return;
        customToggle.Visibility = snapshot?.Writable == true ? Visibility.Visible : Visibility.Collapsed;
        customToggle.IsEnabled = !busy && snapshot?.Writable == true;
    }

    internal Task RefreshAsync() => ExecuteAsync(false, false);
    internal Task SubmitAsync(bool switching) => ExecuteAsync(true, switching);

    private async Task ExecuteAsync(bool writing, bool switching)
    {
        if (busy || closed || writing && snapshot?.Writable != true) return;
        int stage = snapshot?.CurrentOnly == true ? 0 : StageSelector.SelectedIndex;
        int? value = null;
        if (writing)
        {
            if (!switching)
            {
                if (!int.TryParse(ValueEditor.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed))
                { StatusText.Text = "请输入整数 DPI"; return; }
                value = parsed;
            }
            try { snapshot.Target(stage, value); }
            catch (Exception e) { StatusText.Text = e.Message; return; }
        }
        busy = true;
        UpdateEnabled();
        StatusText.Text = writing ? switching ? "正在切换档位并回读…" : "正在保存并回读确认…" : "正在读取…";
        operation?.Dispose();
        operation = new CancellationTokenSource();
        int request = ++generation;
        try
        {
            var work = writing
                ? service.ApplyAsync(snapshot, stage, value, operation.Token)
                : service.ReadAsync(device, operation.Token);
            var state = await work.ConfigureAwait(false);
            await Dispatcher.InvokeAsync(() =>
            {
                if (closed || request != generation) return;
                RenderSnapshot(state, writing ? stage : null);
                StatusText.Text = writing
                    ? switching ? compact ? "已切换档位" : "已切换档位 · 回读确认成功"
                        : compact ? "已保存" : "已保存 · 回读确认成功"
                    : state.ScanOnly ? compact ? "已显示扫描读数" : "已显示最近扫描的只读读数"
                        : compact ? "已读取" : "已从设备读取";
            });
        }
        catch (Exception e)
        {
            await Dispatcher.InvokeAsync(() =>
            {
                if (closed || request != generation) return;
                RenderSnapshot(null);
                StatusText.Text = e.Message;
            });
        }
        finally
        {
            await Dispatcher.InvokeAsync(() =>
            { if (!closed && request == generation) { busy = false; UpdateEnabled(); } });
        }
    }

    internal void Dispose()
    {
        if (closed) return;
        closed = true;
        generation++;
        operation?.Cancel();
        operation?.Dispose();
        service.Invalidate(device.Id);
        device.PropertyChanged -= DeviceChanged;
    }
}
