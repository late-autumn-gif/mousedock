using System;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using MouseDock.Controls;
using MouseDock.Services;
using MouseDock.Models;

namespace MouseDock.Views
{
    public sealed class TaskbarWindow : Window
    {
        private TaskbarBatteryStrip _strip;
        private readonly Viewbox _viewport = new Viewbox { Stretch = Stretch.Uniform };
        private readonly DispatcherTimer _anchorTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        private bool _vertical;
        private bool _closingRequested, _hostLossQueued;
        private TaskbarChangeMonitor _monitor;
        private TaskbarLayoutReader _layout;
        private DeviceInfo[] _renderedDevices = Array.Empty<DeviceInfo>();
        private (string Style, bool Vertical, Color Foreground, int Low,
            string Text, string Battery, bool Follow, Color Accent, string Appearance) _presentation;
        public event EventHandler HostLost;
        public event EventHandler OverflowChanged;
        public bool UsesScreenEdge { get; private set; }
        private long? _layoutUnavailableSince;
        internal readonly record struct MeasuredAnchor(IntPtr Host, Rect Bounds, uint Edge, double Dpi,
            Size ContentSize, bool PinToTray, double IconOffset);
        private (MeasuredAnchor Anchor, Rect Placement)? _lastMeasuredPlacement;

        public TaskbarWindow()
        {
            Title = "MouseDock 任务栏电量";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = false;
            Width = 40;
            Height = 40;
            Content = _viewport;
            SourceInitialized += (_, __) =>
            {
                TaskbarAnchor.Configure(this);
                _layout = new TaskbarLayoutReader(Dispatcher, UpdateAnchor);
                _monitor = new TaskbarChangeMonitor(Dispatcher, UpdateAnchor);
                var source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
                if (source != null) source.Disposed += (_, __) => OnHostDisposed();
            };
            Loaded += (_, __) => { UpdateDevices(); UpdateAnchor(); };
            IsVisibleChanged += (_, __) =>
            {
                if (IsVisible)
                {
                    _anchorTimer.Start();
                    UpdateAnchor();
                }
                else
                {
                    _anchorTimer.Stop();
                    _layoutUnavailableSince = null;
                    _lastMeasuredPlacement = null;
                    if (!App.Settings.AlwaysOnTop) TaskbarAnchor.ClearOverlayTopmost(this);
                    SetOverflow(false);
                }
            };
            _anchorTimer.Tick += (_, __) => UpdateAnchor();
            App.Battery.Refreshed += OnRefreshed;
            MouseRightButtonUp += (_, e) => { e.Handled = true; App.ShowQuickMenu(this); };
            MouseLeftButtonDown += (_, e) =>
            {
                if (e.ClickCount == 2) App.ShowSettings(this);
                e.Handled = true;
            };
            MouseWheel += (_, e) =>
            {
                if (e.Delta == 0) return;
                double current = TaskbarPlacement.NormalizeSizePercent(App.Settings.TaskbarSizePercent);
                double next = TaskbarPlacement.NormalizeSizePercent(current + e.Delta / 120d * 5);
                if (next != current)
                {
                    App.Settings.TaskbarSizePercent = next;
                    UpdateAnchor();
                    App.SettingsView?.SyncTaskbarSize();
                    App.SaveSettings();
                }
                e.Handled = true;
            };
            Closed += (_, __) =>
            {
                _anchorTimer.Stop();
                _monitor?.Dispose();
                _layout?.Dispose();
                SetOverflow(false);
                App.Battery.Refreshed -= OnRefreshed;
            };
            UpdateDevices();
        }

        private void OnRefreshed(object sender, EventArgs e) => UpdateDevices();

        protected override void OnClosing(CancelEventArgs e)
        {
            base.OnClosing(e);
            _closingRequested = !e.Cancel;
        }

        private void OnHostDisposed()
        {
            _anchorTimer.Stop();
            _monitor?.Dispose();
            _layout?.Dispose();
            App.Battery.Refreshed -= OnRefreshed;
            if (!_closingRequested && !_hostLossQueued && !Dispatcher.HasShutdownStarted)
            {
                _hostLossQueued = true;
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                {
                    if (!_closingRequested) HostLost?.Invoke(this, EventArgs.Empty);
                }));
            }
        }

        internal static bool IsVerticalTaskbar()
        {
            TaskbarAnchor.TryGet(out _, out uint edge, out _);
            return edge is 0 or 2;
        }

        internal static Color SystemForeground()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                if (key?.GetValue("SystemUsesLightTheme") is 1) return Colors.Black;
            }
            catch { }
            return Colors.WhiteSmoke;
        }

        public void UpdateDevices()
        {
            _vertical = IsVerticalTaskbar();
            var devices = App.Battery.VisibleDevices.ToArray();
            if (App.Settings.TaskbarStyle == "character" && CharacterAssignments.Ensure(App.Settings, devices))
                App.SaveSettings();
            var foreground = SystemForeground();
            var presentation = (App.Settings.TaskbarStyle, _vertical,
                foreground, App.Settings.LowBatteryWarn, App.Settings.TaskbarTextColor,
                App.Settings.TaskbarBatteryColor, App.Settings.IconFollowTheme, App.Theme.Accent,
                TaskbarBatteryStrip.AppearanceKey(App.Settings, App.Theme));
            if (_strip == null || presentation != _presentation || !_renderedDevices.SequenceEqual(devices))
            {
                _strip = new TaskbarBatteryStrip(devices, App.Settings.TaskbarStyle,
                    true, _vertical, new SolidColorBrush(foreground),
                    App.Settings.LowBatteryWarn, App.Settings.TaskbarTextColor, App.Settings.TaskbarBatteryColor,
                    App.Settings.IconFollowTheme ? new SolidColorBrush(App.Theme.Accent) : null, App.Settings, App.Theme);
                _viewport.Child = _strip;
                _renderedDevices = devices;
                _presentation = presentation;
            }
            UpdateAnchor();
        }

        public void UpdateAnchor()
        {
            if (!IsVisible) return;
            bool alwaysOnTop = App.Settings.AlwaysOnTop;
            if (alwaysOnTop) TaskbarAnchor.Detach(this);
            Topmost = alwaysOnTop;
            bool pinToTray = App.Settings.TaskbarPinToTray;
            bool useMeasuredLayout = pinToTray || App.Settings.TaskbarFollowIcons;
            if (!TaskbarAnchor.TryGet(out var bounds, out uint edge, out double dpi, out var host))
            {
                WaitForLayout(useMeasuredLayout && _strip?.DeviceCount > 0);
                return;
            }
            if (_vertical != (edge == 0 || edge == 2)) { UpdateDevices(); return; }
            if (_strip == null || _strip.DeviceCount == 0)
            {
                WaitForLayout(false);
                return;
            }
            var contentSize = _vertical ? new Size(_strip.Height, _strip.Width) : new Size(_strip.Width, _strip.Height);
            contentSize = TaskbarPlacement.ScaleContent(contentSize, App.Settings.TaskbarSizePercent);
            Rect placement;
            if (useMeasuredLayout)
            {
                _layout?.Request();
                double reserve = UsesScreenEdge ? 8 : 0;
                var anchor = new MeasuredAnchor(host, bounds, edge, dpi, contentSize, pinToTray,
                    pinToTray ? 0 : TaskbarPlacement.NormalizeIconOffset(App.Settings.TaskbarIconOffset));
                if (_layout == null || !_layout.TryGet(bounds, edge, out var snapshot, pinToTray))
                {
                    if (!TryResolveMeasuredPlacement(anchor, null, TaskbarAnchor.IsShellFlyoutForeground(), reserve, out placement))
                    {
                        WaitForLayout(true);
                        return;
                    }
                }
                else if (!TryResolveMeasuredPlacement(anchor, snapshot, false, reserve, out placement))
                {
                    _layoutUnavailableSince = null;
                    SuspendPlacement(overflow: !TaskbarAnchor.IsShellFlyoutForeground());
                    return;
                }
            }
            else
            {
                _lastMeasuredPlacement = null;
                placement = TaskbarPlacement.Calculate(bounds, edge, contentSize, App.Settings.TaskbarOffset, dpi);
            }
            _layoutUnavailableSince = null;
            bool attached = !alwaysOnTop && TaskbarAnchor.AttachToTaskbar(this);
            if (!alwaysOnTop && !attached) TaskbarAnchor.Detach(this);
            TaskbarAnchor.Move(this, placement);
            bool visible = TaskbarAnchor.EnsureOrder(this, attached, alwaysOnTop, placement);
            Opacity = visible ? 1 : 0;
            IsHitTestVisible = visible;
            SetOverflow(false);
        }

        internal bool TryResolveMeasuredPlacement(MeasuredAnchor anchor, TaskbarLayoutSnapshot snapshot,
            bool shellFlyout, double reserve, out Rect placement)
        {
            if (snapshot == null)
            {
                // Explorer can temporarily stop exposing its accessibility tree while a flyout has focus.
                if (shellFlyout && _lastMeasuredPlacement is { } last && last.Anchor == anchor)
                {
                    placement = last.Placement;
                    return true;
                }
                _lastMeasuredPlacement = null;
                placement = Rect.Empty;
                return false;
            }

            bool fits = anchor.PinToTray
                ? TaskbarPlacement.TryPinToTray(anchor.Bounds, anchor.Edge, anchor.ContentSize, anchor.Dpi,
                    snapshot.Tray, snapshot.Occupied, out placement, reserve)
                : TaskbarPlacement.TryFollow(anchor.Bounds, anchor.Edge, anchor.ContentSize, anchor.Dpi,
                    snapshot.Icons, snapshot.Occupied, out placement, reserve, anchor.IconOffset);
            _lastMeasuredPlacement = fits ? (anchor, placement) : null;
            return fits;
        }

        private void SuspendPlacement(bool overflow)
        {
            _lastMeasuredPlacement = null;
            if (!Topmost) TaskbarAnchor.ClearOverlayTopmost(this);
            Opacity = 0;
            IsHitTestVisible = false;
            SetOverflow(overflow);
        }

        private void WaitForLayout(bool allowOverflow)
        {
            if (!allowOverflow || TaskbarAnchor.IsShellFlyoutForeground())
                _layoutUnavailableSince = null;
            else
                _layoutUnavailableSince ??= Environment.TickCount64;
            // Login and shell flyouts can interrupt layout discovery briefly.
            // Keep a visible fallback for prolonged Explorer failures.
            SuspendPlacement(_layoutUnavailableSince is long since && Environment.TickCount64 - since >= 1500);
        }

        internal void ApplyTopmostPreference()
        {
            if (Topmost == App.Settings.AlwaysOnTop) return;
            if (!App.Settings.AlwaysOnTop)
            {
                Topmost = false;
                TaskbarAnchor.ClearOverlayTopmost(this);
            }
            UpdateAnchor();
        }

        private void SetOverflow(bool value)
        {
            if (UsesScreenEdge == value) return;
            UsesScreenEdge = value;
            OverflowChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
