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
    private Button refresh;
    internal DpiStageDetails Details { get; private set; }
    private DpiSnapshot snapshot;
    private CancellationTokenSource operation;
    private bool busy, closed, updatingValue, suppressStageSwitch;
    private int generation;

    private sealed record StageChoice(int Index, string Label, string ShortLabel)
    {
        public double WheelFontSize => ShortLabel.Length switch { <= 5 => 15, <= 8 => 13, <= 11 => 11, _ => 9 };
    }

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
    internal ListBox StageSelector { get; }
    internal DpiWheel Wheel { get; }
    internal TextBox ValueEditor { get; private set; }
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

        if (compact)
        {
            Wheel = new DpiWheel();
            Details = new DpiStageDetails();
            ValueEditor = Details.Input;
        }
        else ValueEditor = new TextBox();
        StageSelector = Wheel?.Stages ?? new ListBox();
        if (compact) BuildCompact(body);
        else BuildFull(body);

        StageSelector.SelectionChanged += async (_, e) =>
        {
            SelectStage();
            if (!compact || suppressStageSwitch || busy || snapshot is null || snapshot.CurrentOnly ||
                !snapshot.Writable || e.AddedItems.Count == 0) return;
            // 轮盘仅在预选结束后改变选中项，普通编辑器仍需显式提交。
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

        StatusText.FontSize = 12;
        StatusText.Margin = new Thickness(0, 8, 0, 0);
        StatusText.Foreground = dim;
        body.Children.Add(StatusText);
    }

    private TextBlock stageAnchor;
    private readonly TranslateTransform stageOffset = new();

    internal void AlignStagesTo(TextBlock anchor)
    {
        if (!compact || anchor == null) return;
        stageAnchor = anchor;
        Wheel.RenderTransform = stageOffset;
        Wheel.LayoutUpdated += PositionStages;
    }

    private void PositionStages(object sender, EventArgs e)
    {
        if (!Wheel.IsVisible || stageAnchor?.IsVisible != true || Wheel.ActualWidth <= 0 ||
            Wheel.Parent is not Grid body || stageAnchor.FindCommonVisualAncestor(body) == null) return;

        // 以实际数值为中心，不包含箭头。只偏移档位列，断连提示和自定义控件仍可使用整行。
        double center = stageAnchor.TranslatePoint(new Point(stageAnchor.ActualWidth / 2, 0), body).X;
        double left = VisualTreeHelper.GetOffset(Wheel).X;
        double target = Math.Clamp(center - Wheel.ActualWidth + DpiWheelPanel.CenterInset, 0, Math.Max(0, body.ActualWidth - Wheel.ActualWidth));
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double shift = Math.Round((target - left) * scale) / scale;
        if (stageOffset.X != shift) stageOffset.X = shift;
    }

    private void BuildCompact(StackPanel body)
    {
        refresh = Command("\uE72C", "重新读取 DPI", iconOnly: true);
        subtitle = Label("", 10);
        stageTitle = Label("档位", 10);
        SaveButton = Details.Apply;
        SaveButton.Click += async (_, _) => await SubmitAsync(false);
        SwitchButton = new Button();
        ConfigureInput();
        ConfigureSlider();
        Wheel.PreviewChanged += index =>
        {
            Details.ShowStage(index, busy);
            if (snapshot != null)
                ValueEditor.IsEnabled = SaveButton.IsEnabled =
                    !closed && !busy && snapshot.CanEditValue && index == snapshot.Active;
        };

        var picker = new Grid();
        picker.RowDefinitions.Add(new() { Height = GridLength.Auto });
        picker.RowDefinitions.Add(new() { Height = GridLength.Auto });
        picker.Children.Add(Details);
        picker.Children.Add(Wheel);
        picker.SizeChanged += (_, _) => ArrangePicker(picker);
        body.Children.Add(picker);
        note = Label("", 10);
        StatusText.Visibility = Visibility.Collapsed;
        StatusText.HorizontalAlignment = HorizontalAlignment.Center;
        StatusText.TextWrapping = TextWrapping.Wrap;
        StatusText.Margin = new Thickness(2, 2, 2, 0);
        body.Children.Add(StatusText);
        StatusText.FontSize = 11;
        StatusText.Foreground = dim;
    }

    private void ArrangePicker(Grid picker)
    {
        bool stack = picker.ActualWidth < 228 && Wheel.Visibility == Visibility.Visible;
        Grid.SetRow(Wheel, stack ? 1 : 0);
        Details.HorizontalAlignment = stack ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
        Details.Width = stack ? double.NaN : Math.Min(144, Math.Max(0, picker.ActualWidth - (Wheel.Visibility == Visibility.Visible ? 120 : 12)));
        Details.Margin = stack ? new Thickness(0, 4, 0, 7) : new Thickness(10, 6, 0, 6);
        Details.Custom.Margin = new Thickness(0, Details.Overview.Visibility != Visibility.Visible ? 0 : stack ? 8 : 16, 0, 0);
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
        ConfigureInput();
        input.Children.Add(ValueEditor);
        var units = Label(compact ? "DPI" : "DPI  ·  X / Y", compact ? 10 : 12);
        units.Margin = new Thickness(compact ? 7 : 12, 0, 0, 0);
        units.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(units, 1);
        input.Children.Add(units);
        return input;
    }

    private void ConfigureInput()
    {
        ValueEditor.PreviewTextInput += (_, e) => e.Handled = e.Text.Any(c => c < '0' || c > '9');
        ValueEditor.TextChanged += (_, __) =>
        {
            if (compact && !busy && snapshot?.Writable == true) StatusText.Visibility = Visibility.Collapsed;
            if (updatingValue || !int.TryParse(ValueEditor.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int value)) return;
            updatingValue = true;
            ValueSlider.Value = Math.Clamp(value, ValueSlider.Minimum, ValueSlider.Maximum);
            updatingValue = false;
        };
        ValueEditor.KeyDown += async (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; await SubmitAsync(false); } };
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

    internal void ApplyTheme(ThemePreset theme)
    {
        Details?.UpdateField();
        Tint(ink, theme.Text);
        Tint(dim, theme.TextDim);
        Tint(accent, compact ? ColorContrast.Legible(theme.Accent, [theme.BgTop, theme.BgBottom, theme.Surface]) : theme.Accent);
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
        if (state != null && state.Current.X > 0)
        {
            if (state.CardState != null) device.DpiSettings = state.CardState;
            device.DpiCapturedAt = state.CapturedAt;
            device.Dpi = state.Current.X;
        }
        CurrentText.Text = state?.Current.Label ?? "DPI 未确认";
        bool currentOnly = state?.CurrentOnly == true;
        subtitle.Text = state == null ? "" : state.ScanOnly
            ? $"扫描于 {state.CapturedAt.LocalDateTime:HH:mm:ss} · 只读"
            : currentOnly ? "" : state.Context.StartsWith("live:")
                ? state.Note
                : $"当前第 {state.Active + 1} 档 · {state.Stages.Count} 档" +
                    (state.Writable ? "" : state.Family == DpiFamily.ModernMhub ? " · 实时读取，只读" : " · 只读");
        stageTitle.Visibility = StageSelector.Visibility = SwitchButton.Visibility = currentOnly ? Visibility.Collapsed : Visibility.Visible;
        string saveLabel = currentOnly ? "保存 DPI" :
            state?.Family == DpiFamily.ValkyrieLegacy64 ? "保存并切到此档" : compact ? "保存数值" : "保存此档数值";
        if (!compact)
        {
            ((TextBlock)((StackPanel)SaveButton.Content).Children[1]).Text = saveLabel;
            SaveButton.ToolTip = saveLabel;
        }
        Grid.SetColumnSpan(SaveButton, currentOnly ? 2 : 1);
        note.Text = state?.Note ?? "";
        suppressStageSwitch = true;
        StageSelector.ItemsSource = currentOnly ? null : state?.Stages.Select((row, index) =>
        {
            // 重复数值仍对应独立的硬件档位。优先使用设备明确提供的槽位编号。
            int number = state.CardState?.HardwareStages is { } slots && index < slots.Length ? slots[index] : index + 1;
            string value = row.X == row.Y ? row.X.ToString(CultureInfo.InvariantCulture) : $"{row.X}/{row.Y}";
            string shortLabel = state.Stages.Count(other => other == row) > 1 ? $"{value} · {number}档" : value;
            return new StageChoice(index, $"第 {number} 档{(index == state.Active ? " · 使用中" : "")}\n{value}", shortLabel);
        }).ToArray();
        StageSelector.SelectedIndex = state == null || currentOnly ? -1
            : selectedStage.HasValue && selectedStage.Value >= 0 && selectedStage.Value < state.Stages.Count ? selectedStage.Value : state.Active;
        if (Wheel != null)
        {
            Wheel.Visibility = currentOnly || state == null ? Visibility.Collapsed : Visibility.Visible;
            Wheel.Reset();
        }
        suppressStageSwitch = false;
        ValueSlider.Minimum = state?.Minimum ?? 200;
        ValueSlider.Maximum = state?.Maximum ?? 50000;
        ValueSlider.TickFrequency = Math.Max(1, state?.Step ?? 1);
        ValueSlider.SmallChange = Math.Max(1, state?.Step ?? 1);
        if (compact)
        {
            Details.Bind(state);
            ArrangePicker((Grid)Wheel.Parent);
        }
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
        StageSelector.IsEnabled = !busy && !closed && device.Connected && device.RecognitionEnabled && snapshot != null && (!compact || snapshot.Writable);
        if (compact)
        {
            Wheel.Rail.IsEnabled = StageSelector.IsEnabled;
            if (busy) Wheel.Reset();
            StatusText.Visibility = busy || snapshot == null || !snapshot.Writable ? Visibility.Visible : Visibility.Collapsed;
        }
        bool enabled = !busy && !closed && snapshot?.Writable == true && device.Connected && device.RecognitionEnabled;
        ValueEditor.IsEnabled = ValueSlider.IsEnabled = SaveButton.IsEnabled = enabled && snapshot.CanEditValue;
        SwitchButton.IsEnabled = enabled && !snapshot.CurrentOnly;
        if (compact && snapshot != null) Details.ShowStage(Wheel.PreviewIndex, busy);
    }

    internal Task RefreshAsync() => ExecuteAsync(false, false);
    internal Task SubmitAsync(bool switching) => ExecuteAsync(true, switching);

    private async Task ExecuteAsync(bool writing, bool switching)
    {
        if (busy || closed || writing && (snapshot?.Writable != true || !device.Connected || !device.RecognitionEnabled)) return;
        if (compact && writing && !switching && (!snapshot.CanEditValue ||
            !snapshot.CurrentOnly && Wheel.PreviewIndex != snapshot.Active)) return;
        void Error(string message)
        {
            StatusText.Text = message;
            StatusText.Visibility = Visibility.Visible;
        }
        int stage = snapshot?.CurrentOnly == true ? 0 : StageSelector.SelectedIndex;
        int? value = null;
        if (writing)
        {
            if (!switching)
            {
                if (!int.TryParse(ValueEditor.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed))
                { Error("请输入整数 DPI"); return; }
                value = parsed;
            }
            try { snapshot.Target(stage, value); }
            catch (Exception e) { Error(e.Message); return; }
            if (compact && value.HasValue && snapshot.Current.X == value && snapshot.Current.Y == value)
            {
                Error("当前已是此数值");
                return;
            }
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
                StatusText.Text = compact && !state.Writable
                    ? state.ScanOnly ? $"扫描于 {state.CapturedAt.LocalDateTime:HH:mm:ss} · 只读" : "只读"
                    : writing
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
        if (Wheel != null)
        {
            StageSelector.IsEnabled = false;
            Wheel.LayoutUpdated -= PositionStages;
            Wheel.Reset();
        }
        stageAnchor = null;
        device.PropertyChanged -= DeviceChanged;
    }
}
