using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using MouseDock.Controls;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Services.Detection;
using NAudio.CoreAudioApi;

namespace MouseDock.Views
{
    public partial class DockWindow : Window
    {
        private readonly Brush _themeBackground;
        private readonly Func<WindowsAudioRouting.AudioInventory> _readAudioInventory;
        private readonly bool _watchAudioEndpoints;
        public static readonly DependencyProperty AccentColorProperty = DependencyProperty.Register(
            nameof(AccentColor), typeof(Color), typeof(DockWindow), new PropertyMetadata(Color.FromRgb(0xB4, 0x9C, 0xFF)));

        public static readonly DependencyProperty Accent2ColorProperty = DependencyProperty.Register(
            nameof(Accent2Color), typeof(Color), typeof(DockWindow), new PropertyMetadata(Color.FromRgb(0xF0, 0xA6, 0xD0)));

        public static readonly DependencyProperty GlyphBrushProperty = DependencyProperty.Register(
            nameof(GlyphBrush), typeof(Brush), typeof(DockWindow), new PropertyMetadata(Brushes.Gainsboro));

        public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
            nameof(TrackBrush), typeof(Brush), typeof(DockWindow),
            new PropertyMetadata(new SolidColorBrush(Color.FromArgb(0x1A, 255, 255, 255))));

        public static readonly DependencyProperty LowBatteryThresholdProperty = DependencyProperty.Register(
            nameof(LowBatteryThreshold), typeof(int), typeof(DockWindow), new PropertyMetadata(20));

        public static readonly DependencyProperty WellBrushProperty = DependencyProperty.Register(
            nameof(WellBrush), typeof(Brush), typeof(DockWindow),
            new PropertyMetadata(new SolidColorBrush(Color.FromArgb(0x08, 255, 255, 255))));

        public static readonly DependencyProperty WellEdgeBrushProperty = DependencyProperty.Register(
            nameof(WellEdgeBrush), typeof(Brush), typeof(DockWindow),
            new PropertyMetadata(new SolidColorBrush(Color.FromArgb(0x0E, 255, 255, 255))));

        public Color AccentColor { get => (Color)GetValue(AccentColorProperty); set => SetValue(AccentColorProperty, value); }
        public Color Accent2Color { get => (Color)GetValue(Accent2ColorProperty); set => SetValue(Accent2ColorProperty, value); }
        public Brush GlyphBrush { get => (Brush)GetValue(GlyphBrushProperty); set => SetValue(GlyphBrushProperty, value); }
        public Brush TrackBrush { get => (Brush)GetValue(TrackBrushProperty); set => SetValue(TrackBrushProperty, value); }
        public Brush WellBrush { get => (Brush)GetValue(WellBrushProperty); set => SetValue(WellBrushProperty, value); }
        public Brush WellEdgeBrush { get => (Brush)GetValue(WellEdgeBrushProperty); set => SetValue(WellEdgeBrushProperty, value); }
        public int LowBatteryThreshold { get => (int)GetValue(LowBatteryThresholdProperty); set => SetValue(LowBatteryThresholdProperty, value); }

        public DockWindow() : this(new WallpaperEngineSource().ReadAsync) { }

        internal DockWindow(Func<WallpaperMonitor, CancellationToken, Task<WallpaperContent>> readWallpaper,
            Func<WindowsAudioRouting.AudioInventory> readAudioInventory = null,
            Func<DataFlow, WindowsAudioRouting.Endpoint, AudioActionResult> applyAudioEndpoint = null,
            Func<DevicePreferences, string, DetectedDevice> readLegacyDpi = null)
        {
            _watchAudioEndpoints = readAudioInventory == null;
            _readAudioInventory = readAudioInventory ?? ReadAudioInventory;
            _applyAudioEndpoint = applyAudioEndpoint ?? WindowsAudioRouting.SwitchEndpoint;
            _readLegacyDpi = readLegacyDpi ?? ((preferences, id) => HidDiscovery.ReadOrChangeMouseDpi(preferences, id));
            InitializeComponent();
            _themeBackground = Root.Background;
            ApplyReadability(App.Theme);
            InitializeWallpaper(readWallpaper);
            InitializeCardResize();
            LowBatteryThreshold = App.Settings.LowBatteryWarn;
            App.Battery.Refreshed += (_, __) => RefreshDevices();
            App.Battery.SourceChanged += (_, __) => RefreshDevices();
            App.Battery.ScanSettled += (_, _) => SetRefreshBusy(false);
            IsVisibleChanged += (_, _) =>
            {
                UpdateRefreshSpinner();
                if (!IsVisible) { CloseAudioDeviceMenu(); EndEdit(); }
            };
            RefreshDevices();
            Loaded += OnLoaded;
            Activated += (_, _) =>
            {
                if (_watchAudioEndpoints && _audioEndpointListener == null && !_switchingAudio)
                    InvalidateAudioInventory();
                QueueAudioSelectionRefresh();
            };
            Closed += (_, _) =>
            {
                _audioClosed = true;
                CloseAudioDeviceMenu();
                _audioEndpointListener?.Dispose();
            };
            UpdateLayout();
        }

        private Window _legacyDpiWindow;
        private readonly Func<DevicePreferences, string, DetectedDevice> _readLegacyDpi;
        private async void OnDpiClick(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (sender is not Button { DataContext: DeviceInfo device }) return;
            if (App.SupportsDpi(device)) { App.ShowDpi(device); return; }
            _legacyDpiWindow?.Close();
            var theme = App.Theme;
            var actionStyle = (Style)FindResource("DpiAction");
            var hoverBrush = new SolidColorBrush(Palette.Mix(theme.Surface, theme.Text, .12));
            var activeBrush = new SolidColorBrush(ColorContrast.Ratio(theme.Accent, theme.Surface) >= 4.5 ? theme.Accent : theme.Text);
            var body = new StackPanel { Margin = new Thickness(22) };
            var status = new TextBlock { Text = device.DpiLabel, FontSize = 24, Margin = new Thickness(0,12,0,16) };
            body.Children.Add(new TextBlock { Text = device.DisplayName + " · DPI 设置", FontSize = 16, TextWrapping = TextWrapping.Wrap });
            body.Children.Add(status);
            var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,0,0,12) };
            body.Children.Add(hint);
            var choices = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3 };
            body.Children.Add(choices);
            var state = device.DpiSettings;

            void ShowDpiStages(MouseDpiState snapshot)
            {
                choices.Children.Clear();
                bool writable = !App.Settings.SafeMode && device.CanChangeDpi && snapshot != null;
                string profile = snapshot?.Protocol == MouseDpiProtocol.Mhub ? $"配置 {snapshot.Profile + 1} · {snapshot.Count} 档 · " : "";
                hint.Text = profile + (writable ? "选择设备已有的 DPI 档位" : "当前档位不可更改");
                if (snapshot == null) return;
                for (int index = 0; index < snapshot.Count; index++)
                {
                    int target = index;
                    var choice = new Button
                    {
                        Content = snapshot.OptionLabel(index), IsEnabled = writable, Style = actionStyle,
                        BorderBrush = hoverBrush, Margin = new Thickness(4), Padding = new Thickness(5, 8, 5, 8)
                    };
                    SetActiveStage(choice, index == snapshot.Index);
                    choice.Click += async (_, _) =>
                    {
                        if (App.Settings.SafeMode || !device.CanChangeDpi ||
                            (snapshot.Protocol != MouseDpiProtocol.Mhub && !ReferenceEquals(device.DpiSettings, snapshot)) ||
                            !App.Battery.Devices.Contains(device))
                        { status.Text = "设备状态已变化，请重新打开设置"; return; }
                        if (target == snapshot.Index) return;
                        choices.IsEnabled = false;
                        status.Text = "正在确认 DPI…";
                        try
                        {
                            var preferences = App.Battery.Preferences;
                            var result = await Task.Run(() => HidDiscovery.ReadOrChangeMouseDpi(preferences, device.Id, new(snapshot, target)));
                            if (result != null)
                            {
                                device.Dpi = result.Dpi;
                                device.DpiSettings = result.DpiSettings;
                                ShowDpiStages(result.DpiSettings);
                            }
                            status.Text = result == null ? "未能确认更改，请刷新后重试" : device.DpiLabel;
                        }
                        catch (Exception) { status.Text = "未能确认更改，请刷新后重试"; }
                        finally { choices.IsEnabled = true; App.Battery.Poll(); }
                    };
                    choices.Children.Add(choice);
                }
            }
            var close = new Button
            {
                Content = "关闭", Style = actionStyle, BorderBrush = hoverBrush,
                Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 16, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Right
            };
            body.Children.Add(close);
            _legacyDpiWindow = new Window { Title = device.DisplayName + " · DPI 设置", Owner = this, Width = 430, SizeToContent = SizeToContent.Height, MaxHeight = Math.Max(300, SystemParameters.WorkArea.Height - 40), WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = new SolidColorBrush(theme.Surface), Foreground = new SolidColorBrush(theme.Text), Content = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, FontFamily = FontFamily };
            var popup = _legacyDpiWindow;
            close.Click += (_, _) => popup.Close();
            popup.Closed += (_, _) => { if (ReferenceEquals(_legacyDpiWindow, popup)) _legacyDpiWindow = null; };
            bool refreshMhub = state?.Protocol == MouseDpiProtocol.Mhub && device.Connected &&
                device.RecognitionEnabled && !App.Settings.SafeMode;
            if (refreshMhub) hint.Text = "正在读取鼠标当前配置…";
            else ShowDpiStages(state);
            popup.Show();

            if (refreshMhub)
            {
                DetectedDevice result = null;
                try
                {
                    var preferences = App.Battery.Preferences;
                    string instanceId = device.Id;
                    result = await Task.Run(() => _readLegacyDpi(preferences, instanceId));
                }
                catch (Exception) { }
                await Dispatcher.InvokeAsync(() =>
                {
                    if (!ReferenceEquals(_legacyDpiWindow, popup)) return;
                    if (result?.DpiSettings is { Protocol: MouseDpiProtocol.Mhub } fresh &&
                        device.Connected && device.RecognitionEnabled && !App.Settings.SafeMode &&
                        App.Battery.Devices.Contains(device))
                    {
                        device.Dpi = result.Dpi;
                        device.DpiSettings = fresh;
                        status.Text = device.DpiLabel;
                        ShowDpiStages(fresh);
                    }
                    else
                    {
                        status.Text = "DPI —";
                        hint.Text = "未能读取当前配置，请唤醒鼠标后重新打开";
                    }
                });
            }

            void SetActiveStage(Button button, bool active)
            {
                if (active) button.Foreground = activeBrush;
                else button.ClearValue(ForegroundProperty);
                button.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
                System.Windows.Automation.AutomationProperties.SetItemStatus(button, active ? "当前 DPI 档位" : "");
            }
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            var slide = new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            RootTranslate.BeginAnimation(TranslateTransform.YProperty, slide);
            LoadSavedDrivers();
        }

        private double _backgroundOpacity = 1;

        internal void ApplyBackgroundOpacity(double opacity)
        {
            _backgroundOpacity = opacity;
            if (NeedsGlyphEdge != (Readability.GlyphEdge != null)) ApplyReadability(App.Theme);
            PictureBackground.SetOpacity(Root, opacity);
        }

        /// <summary>设置窗口背景图；空路径回到预设外观。</summary>
        public void ApplyBackground(string path)
        {
            hasPicture = !string.IsNullOrWhiteSpace(path);
            ApplyTheme(App.Theme, false);
            PictureBackground.Apply(Root, path, _themeBackground, App.Settings, App.Theme);
            PictureBackground.SetOpacity(Root, _backgroundOpacity);
            UpdateWallpaperActivation();
            if (_bareDensity) ApplyBareBackground();
            else PaintWallpaper();
        }

        /// <summary>卡片窗样式：standard 标准 / compact 紧凑 / bare 极简（去底色去圆角阴影）。</summary>
        public void ApplyDensity(string style)
        {
            style = (style ?? "standard").ToLowerInvariant();
            _bareDensity = style == "bare";
            _defaultCardWidth = style == "compact" ? 288 : 316;
            if (SizeToContent != SizeToContent.Manual) Root.Width = _defaultCardWidth;
            switch (style)
            {
                case "compact":
                    Root.Padding = new Thickness(9, 7, 9, 6);
                    Root.CornerRadius = new CornerRadius(12);
                    Root.BorderThickness = new Thickness(0);
                    RootShadow.Opacity = 0.22;
                    break;
                case "bare":
                    Root.Padding = new Thickness(10, 8, 10, 7);
                    Root.CornerRadius = new CornerRadius(0);
                    Root.BorderThickness = new Thickness(0);
                    RootShadow.Opacity = 0;
                    UpdateWallpaperActivation();
                    ApplyReadability(App.Theme);
                    ApplyBareBackground();
                    return;
                default:
                    Root.Padding = new Thickness(15, 12, 15, 10);
                    Root.CornerRadius = new CornerRadius(16);
                    Root.BorderThickness = new Thickness(1);
                    RootShadow.Opacity = 0.26;
                    break;
            }
            ApplyBackground(App.Settings.DockBackground);
        }

        private void ApplyBareBackground()
        {
            var brush = new SolidColorBrush(App.Theme.Surface);
            PictureBackground.SetWallpaper(Root, null, surfaceOverride: brush);
            Root.Background = brush;
            PictureBackground.SetOpacity(Root, _backgroundOpacity);
        }

        public void ApplyTheme(ThemePreset theme, bool animate)
        {
            ApplyReadability(theme);
            EditorView?.ApplyPalette();
            LowBatteryThreshold = App.Settings.LowBatteryWarn;
            AccentColor = theme.Accent;
            if (HomeScroll.Visibility == Visibility.Visible)
            {
                _homeCards.Clear();
                RefreshDevices();
            }
            Accent2Color = theme.Accent2;
            Root.BorderBrush = new SolidColorBrush(theme.Border.A == 0 ? Palette.Mix(theme.Surface, theme.Text, .15) : theme.Border);
            ThemeNameText.Text = theme.Name;

            var accentBrush = new SolidColorBrush(theme.Accent);
            accentBrush.Freeze();
            LiveDot.Fill = accentBrush;

            RootShadow.Color = theme.IsLight ? Color.FromRgb(0x8B, 0x93, 0xA6) : Colors.Black;
            RootShadow.Opacity = theme.IsLight ? 0.12 : 0.26;

            var dim = theme.IsLight ? Color.FromArgb(0x14, 0, 0, 0) : Color.FromArgb(0x12, 255, 255, 255);
            SourceChip.Background = new SolidColorBrush(dim);
            GearButton.Background = new SolidColorBrush(theme.IsLight
                ? Color.FromArgb(0x18, 0, 0, 0)
                : Color.FromArgb(0x14, 255, 255, 255));

            if (animate)
            {
                var dur = TimeSpan.FromMilliseconds(260);
                BgTopStop.BeginAnimation(System.Windows.Media.GradientStop.ColorProperty,
                    new ColorAnimation(theme.BgTop, dur) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                BgBottomStop.BeginAnimation(System.Windows.Media.GradientStop.ColorProperty,
                    new ColorAnimation(theme.BgBottom, dur) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                LogoStop1.BeginAnimation(System.Windows.Media.GradientStop.ColorProperty, new ColorAnimation(theme.Accent, dur));
                LogoStop2.BeginAnimation(System.Windows.Media.GradientStop.ColorProperty, new ColorAnimation(theme.Accent2, dur));
            }
            else
            {
                BgTopStop.BeginAnimation(GradientStop.ColorProperty, null);
                BgBottomStop.BeginAnimation(GradientStop.ColorProperty, null);
                LogoStop1.BeginAnimation(GradientStop.ColorProperty, null);
                LogoStop2.BeginAnimation(GradientStop.ColorProperty, null);
                BgTopStop.Color = theme.BgTop;
                BgBottomStop.Color = theme.BgBottom;
                LogoStop1.Color = theme.Accent;
                LogoStop2.Color = theme.Accent2;
            }
        }

        private const int WM_DEVICECHANGE = 0x0219;

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern uint RegisterWindowMessage(string name);
        private static readonly uint TaskbarCreated = RegisterWindowMessage("TaskbarCreated");

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_APPWINDOW = 0x00040000;

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            try
            {
                // 桌件形态：不占任务栏、不进 Alt+Tab —— 就没有「关掉任务栏按钮 = 关掉面板」这回事
                IntPtr hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
                SetWindowLong(hwnd, GWL_EXSTYLE, (ex | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW);

                var source = (System.Windows.Interop.HwndSource)PresentationSource.FromVisual(this);
                source?.AddHook(DeviceChangeHook);
            }
            catch { }
        }

        private IntPtr DeviceChangeHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_DEVICECHANGE)
            {
                App.ScheduleDeviceRefresh();
                if (_watchAudioEndpoints && _audioEndpointListener == null) InvalidateAudioInventory();
            }
            if (TaskbarCreated != 0 && msg == TaskbarCreated) App.RestoreTrayIcon();
            return IntPtr.Zero;
        }

        public void RefreshDevices()
        {
            
            if (EditorView != null)
            {
                App.Settings.Home.Observe(App.Battery.VisibleDevices, DateTimeOffset.Now);
                EditorView.RefreshReadings();
                return;
            }
            int displayed = RefreshHome();
            string label = App.Battery.Source?.Label ?? "自动检测";
            FooterText.Text = _refreshBusy ? "正在扫描已连接的设备…" : $"{displayed} 台设备";
            PinButton.ToolTip = App.Settings.AlwaysOnTop ? "取消始终置顶" : "始终置顶";
            PinButton.Background = App.Settings.AlwaysOnTop ? TrackBrush : Brushes.Transparent;
            SourceText.Text = $"{label} · {displayed} 台显示";
            if (LiveDot.Fill is not SolidColorBrush dot || dot.Color != App.Theme.Accent)
                LiveDot.Fill = new SolidColorBrush(App.Theme.Accent);
        }


        private void OnPinClick(object sender, RoutedEventArgs e)
        {
            App.Settings.AlwaysOnTop = !App.Settings.AlwaysOnTop;
            App.ApplyWindowBehavior();
            App.SaveSettings();
            PinButton.ToolTip = App.Settings.AlwaysOnTop ? "取消始终置顶" : "始终置顶";
            PinButton.Background = App.Settings.AlwaysOnTop ? TrackBrush : Brushes.Transparent;
        }
        private void OnRefreshDevicesClick(object sender, RoutedEventArgs e)
        {
            if (_refreshBusy) return;
            SetRefreshBusy(true);
            FooterText.Text = "正在扫描已连接的设备…";
            App.RescanDevices();
        }

        private bool _refreshBusy;

        private void SetRefreshBusy(bool busy)
        {
            if (_refreshBusy == busy) return;
            _refreshBusy = busy;
            System.Windows.Automation.AutomationProperties.SetItemStatus(RefreshDevicesButton, busy ? "正在扫描" : "");
            if (!busy) RefreshDevices();
            UpdateRefreshSpinner();
        }

        private void UpdateRefreshSpinner()
        {
            if (RefreshSpinner == null) return;
            RefreshGlyph.Visibility = _refreshBusy ? Visibility.Collapsed : Visibility.Visible;
            RefreshSpinner.Visibility = _refreshBusy ? Visibility.Visible : Visibility.Collapsed;
            RefreshRotation.BeginAnimation(RotateTransform.AngleProperty, null);
            if (_refreshBusy && IsVisible && SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast)
                RefreshRotation.BeginAnimation(RotateTransform.AngleProperty,
                    new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(790)) { RepeatBehavior = RepeatBehavior.Forever });
        }

        private void OnSettingsClick(object sender, RoutedEventArgs e) => App.ShowSettings(this);
        private void OnHideClick(object sender, RoutedEventArgs e) => Hide();
        internal bool CanDragCardFrom(DependencyObject source)
        {
            for (var node = source; node != null; node = VisualTreeHelper.GetParent(node))
            {
                if (node is System.Windows.Controls.Primitives.ButtonBase or FluidSelectionGrid { DragThumb: true } or TextBox or
                    System.Windows.Controls.Primitives.Selector or System.Windows.Controls.Primitives.ScrollBar)
                    return false;
                if (ReferenceEquals(node, Root)) return true;
            }
            return false;
        }

        internal static bool CardDragMoved(Vector delta) =>
            Math.Abs(delta.X) >= SystemParameters.MinimumHorizontalDragDistance ||
            Math.Abs(delta.Y) >= SystemParameters.MinimumVerticalDragDistance;

        private void OnCardPointerDown(object sender, MouseButtonEventArgs e)
        {
            if (EditorView != null || e.ChangedButton != MouseButton.Left || !CanDragCardFrom(e.OriginalSource as DependencyObject)) return;
            e.Handled = true;
            Activate();
            var start = new Point(Left, Top);
            try
            {
                // Enter the native move loop on button-down, before queued mouse-up events.
                DragMove();
            }
            catch (InvalidOperationException) { return; }

            if (CardDragMoved(new Point(Left, Top) - start) && ReferenceEquals(App.Dock, this))
                App.SaveWindowPositions();
        }

        private void OnGearClick(object sender, MouseButtonEventArgs e)
        {
            // 齿轮必须在按下阶段就拦下来，否则会被窗口的 DragMove 吃
            e.Handled = true;
            App.ShowSettings(this);
        }

        private bool _switchingAudio;
        private bool _audioClosed;
        private IDisposable _audioEndpointListener;
        private Task<WindowsAudioRouting.AudioInventory> _audioInventory;
        private int _audioSelectionRevision;

        private readonly System.Collections.Generic.HashSet<FluidSelectionGrid> _audioSwitches = new();

        private void OnAudioSwitchLoaded(object sender, RoutedEventArgs e)
        {
            if (sender is not FluidSelectionGrid grid) return;
            _audioSwitches.Add(grid);
            grid.IsEnabled = !_switchingAudio;
            if (grid.SelectedStop == null && grid.Children.OfType<Button>().FirstOrDefault() is { } first)
                SelectAudioDirection(grid, first);
            QueueAudioSelectionRefresh();
        }

        private void OnAudioSwitchUnloaded(object sender, RoutedEventArgs e)
        {
            if (sender is not FluidSelectionGrid grid) return;
            _audioSwitches.Remove(grid);
            if (_audioDeviceMenu?.PlacementTarget == grid) CloseAudioDeviceMenu();
        }

        private void OnAudioSwitchVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (e.NewValue is true) QueueAudioSelectionRefresh();
        }

        private void OnAudioSwitchDataContextChanged(object sender, DependencyPropertyChangedEventArgs e) =>
            QueueAudioSelectionRefresh();

        private bool _audioRefreshQueued;

        private void InvalidateAudioInventory()
        {
            if (_audioClosed) return;
            _audioInventory = null;
            _audioSelectionRevision++;
            QueueAudioSelectionRefresh();
        }

        private async Task<WindowsAudioRouting.AudioInventory> GetAudioInventoryAsync()
        {
            if (_audioClosed) return null;
            // 共用同一轮枚举，过期的任务完成后使用更新的快照。
            var pending = _audioInventory ??= Task.Run(_readAudioInventory);
            if (pending.IsCompletedSuccessfully) return pending.Result;
            var inventory = await pending.ConfigureAwait(false);
            return await Dispatcher.InvokeAsync(() =>
            {
                if (_audioClosed) return Task.FromResult<WindowsAudioRouting.AudioInventory>(null);
                return pending == _audioInventory ? Task.FromResult(inventory) : GetAudioInventoryAsync();
            }).Task.Unwrap();
        }

        private void QueueAudioSelectionRefresh()
        {
            if (_audioClosed || _audioRefreshQueued || _switchingAudio || _audioSwitches.Count == 0) return;
            _audioRefreshQueued = true;
            // 等模板完成绑定。Core Audio 的回调只向 Dispatcher 投递，不进行 COM 调用。
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(async () =>
            {
                _audioRefreshQueued = false;
                if (_audioClosed || _switchingAudio || !_audioSwitches.Any(grid => grid.IsVisible)) return;
                if (_watchAudioEndpoints)
                {
                    _audioEndpointListener ??= WindowsAudioRouting.WatchEndpoints(
                        () => Dispatcher.BeginInvoke(InvalidateAudioInventory));
                }
                int revision = ++_audioSelectionRevision;
                var inventory = await GetAudioInventoryAsync();
                await Dispatcher.InvokeAsync(() =>
                {
                    if (_audioClosed || inventory == null || revision != _audioSelectionRevision) return;
                    foreach (var grid in _audioSwitches.Where(grid => grid.IsVisible))
                    {
                        ShowAudioSelection(grid, inventory);
                        UpdateAudioDeviceMenu(grid, inventory);
                    }
                });
            }));
        }

        internal static TextBlock AudioStatusFor(FluidSelectionGrid grid) => grid.Tag as TextBlock;

        private static WindowsAudioRouting.AudioInventory ReadAudioInventory() => new(
            WindowsAudioRouting.List(DataFlow.Render),
            WindowsAudioRouting.List(DataFlow.Capture));

        private void OnContextMenu(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (EditorView == null) App.ShowQuickMenu(this);
        }

    }

    public sealed class PercentageWarningConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            if (values[0] is not int level || values[2] is not Brush normal) return DependencyProperty.UnsetValue;
            int threshold = values[1] is int value ? value : App.Settings?.LowBatteryWarn ?? 20;
            bool charging = values.Length > 3 && values[3] is true;
            bool full = values.Length > 4 && values[4] is true;
            if (values.Length > 5 && values[5] is DockWindow.ReadabilityBrushes ink)
            {
                if (full) return normal;
                if (charging && level >= 0) return ink.Charging;
                if (AppearanceColors.IsLowBattery(level, threshold)) return ink.LowBattery;
                return normal;
            }
            return AppearanceColors.BatteryState(normal, level, threshold, charging, full, text: true);
        }

        internal static void Bind(TextBlock text, Brush normal, int threshold)
        {
            var binding = new MultiBinding { Converter = new PercentageWarningConverter() };
            binding.Bindings.Add(new Binding(nameof(DeviceInfo.Level)));
            binding.Bindings.Add(new Binding { Source = threshold });
            binding.Bindings.Add(new Binding { Source = normal });
            binding.Bindings.Add(new Binding(nameof(DeviceInfo.IsChargingActive)));
            binding.Bindings.Add(new Binding(nameof(DeviceInfo.IsFullActive)));
            text.SetBinding(TextBlock.ForegroundProperty, binding);
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
