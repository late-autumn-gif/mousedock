using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using MouseDock.Controls;
using MouseDock.Services;
using MouseDock.Models;

namespace MouseDock.Views
{
    public sealed class ScreenEdgeWindow : Window
    {
        private readonly StackPanel _devices = new StackPanel { Margin = new Thickness(4, 0, 4, 0) };
        private readonly DispatcherTimer _anchorTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        private DeviceInfo[] _renderedDevices = Array.Empty<DeviceInfo>();
        private (string Style, Color Foreground, string Battery, int Low, string Appearance) _presentation;

        public ScreenEdgeWindow()
        {
            Title = "MouseDock 屏幕右侧电量";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = App.Settings.AlwaysOnTop;
            Width = 48;
            Height = 64;
            Content = new Viewbox { Stretch = Stretch.Uniform, Child = _devices };
            SourceInitialized += (_, __) => { TaskbarAnchor.Configure(this); App.ApplyWindowBehavior(); };
            Loaded += (_, __) => { UpdateDevices(); UpdateAnchor(); };
            IsVisibleChanged += (_, __) =>
            {
                if (IsVisible) { _anchorTimer.Start(); UpdateAnchor(); }
                else _anchorTimer.Stop();
            };
            _anchorTimer.Tick += (_, __) => UpdateAnchor();
            App.Battery.Refreshed += OnRefreshed;
            MouseWheel += (_, e) =>
            {
                if (e.Delta == 0) return;
                double current = ScreenEdgePlacement.NormalizeSizePercent(App.Settings.EdgeSizePercent);
                double next = ScreenEdgePlacement.NormalizeSizePercent(current + e.Delta / 120d * 5);
                if (next != current)
                {
                    App.Settings.EdgeSizePercent = next;
                    UpdateAnchor();
                    App.SettingsView?.SyncEdgeSize();
                    App.SaveSettings();
                }
                e.Handled = true;
            };
            MouseRightButtonUp += (_, e) => { e.Handled = true; App.ShowQuickMenu(this); };
            MouseLeftButtonDown += (_, e) =>
            {
                if (e.ClickCount == 2) App.ShowSettings(this);
                e.Handled = true;
            };
            Closed += (_, __) => { _anchorTimer.Stop(); App.Battery.Refreshed -= OnRefreshed; };
            UpdateDevices();
        }

        private void OnRefreshed(object sender, EventArgs args) => UpdateDevices();

        public static Color ResolveGlyphColor(string value)
        {
            try
            {
                var color = (Color)ColorConverter.ConvertFromString(value);
                return Color.FromRgb(color.R, color.G, color.B);
            }
            catch { return Colors.WhiteSmoke; }
        }

        internal static bool HasCustomColor(AppSettings settings) =>
            settings.EdgeGlyphColorCustomized || (!string.IsNullOrWhiteSpace(settings.EdgeGlyphColor) &&
                !string.Equals(settings.EdgeGlyphColor, "#F5F5F5", StringComparison.OrdinalIgnoreCase));

        public static Color ResolveForeground(AppSettings settings, ThemePreset theme) =>
            HasCustomColor(settings) || !settings.IconFollowTheme
                ? ResolveGlyphColor(settings.EdgeGlyphColor) : theme.Text;

        public static Brush ResolveBatteryBrush(AppSettings settings, ThemePreset theme) =>
            HasCustomColor(settings) ? new SolidColorBrush(ResolveGlyphColor(settings.EdgeGlyphColor)) :
                settings.IconFollowTheme ? new SolidColorBrush(theme.Accent) : null;

        public static DeviceBatteryBadge CreateRingBadge(DeviceInfo device, AppSettings settings, ThemePreset theme) =>
            CreateRingBadge(device, settings, new SolidColorBrush(ResolveForeground(settings, theme)),
                ResolveBatteryBrush(settings, theme));

        internal static DeviceBatteryBadge CreateRingBadge(DeviceInfo device, AppSettings settings, Brush foreground, Brush battery)
        {
            var badge = new DeviceBatteryBadge(device, foreground, true, true, settings.LowBatteryWarn,
                compact: false, continuousRing: settings.ContinuousBatteryRing);
            badge.Ring.BatteryBrush = battery;
            return badge;
        }

        public void UpdateDevices()
        {
            var style = App.Settings.SurfaceMode == "taskbar" && App.Settings.TaskbarStyle == "character"
                ? "character" : TaskbarBatteryStrip.NormalizeStyle(App.Settings.EdgeStyle);
            var devices = App.Battery.VisibleDevices.Take(style == "character" ? BatteryService.DisplayDeviceLimit : 5).ToArray();
            var color = ResolveForeground(App.Settings, App.Theme);
            var battery = ResolveBatteryBrush(App.Settings, App.Theme);
            var presentation = (style, color, battery?.ToString() ?? "", App.Settings.LowBatteryWarn,
                TaskbarBatteryStrip.AppearanceKey(App.Settings, App.Theme));
            if (presentation != _presentation || !_renderedDevices.SequenceEqual(devices))
            {
                _devices.Children.Clear();
                var foreground = new SolidColorBrush(color);
                if (style == "ring")
                    foreach (var device in devices)
                    {
                        var badge = CreateRingBadge(device, App.Settings, App.Theme);
                        badge.Margin = new Thickness(0, 4, 0, 4);
                        _devices.Children.Add(badge);
                    }
                else if (devices.Length > 0)
                    _devices.Children.Add(new TaskbarBatteryStrip(devices, style, true, true,
                        foreground, App.Settings.LowBatteryWarn, "", "",
                        battery, App.Settings, App.Theme, screenEdge: true));
                var halo = new DropShadowEffect
                {
                    Color = ColorContrast.Ratio(color, Colors.Black) > ColorContrast.Ratio(color, Colors.White) ? Colors.Black : Colors.White,
                    ShadowDepth = 0, BlurRadius = 4, Opacity = .9
                };
                halo.Freeze();
                foreach (UIElement item in _devices.Children) item.Effect = halo;
                _renderedDevices = devices;
                _presentation = presentation;
            }
            UpdateAnchor();
        }

        public void UpdateAnchor()
        {
            if (!IsVisible) return;
            if (_devices.Children.Count == 0) { Opacity = 0; IsHitTestVisible = false; return; }
            _devices.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            ScreenEdgeAnchor.Update(this, _devices.DesiredSize);
        }
    }
}
