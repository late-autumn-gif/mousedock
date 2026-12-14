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
        private bool _lastAlwaysOnTop;
        private bool _closingRequested, _hostLossQueued;
        private TaskbarChangeMonitor _monitor;
        private TaskbarLayoutReader _layout;
        private DeviceInfo[] _renderedDevices = Array.Empty<DeviceInfo>();
        private (string Style, bool Vertical, Color Foreground, int Low,
            string Text, string Battery, bool Follow, Color Accent, string Appearance) _presentation;
        public event EventHandler HostLost;
        public event EventHandler OverflowChanged;
        public bool UsesScreenEdge { get; private set; }
        internal const long LayoutRecoveryMilliseconds = 2000;
        internal const long SettingsLayoutGraceMilliseconds = 2 * LayoutRecoveryMilliseconds;
        private long? _layoutUnavailableSince;
        private long? _settingsOpenedAt;
        internal readonly record struct MeasuredAnchor(IntPtr Host, Rect Bounds, uint Edge, double Dpi,
            Size ContentSize, bool PinToTray, double IconOffset, Size MinimumPinSize = default);
        private (MeasuredAnchor Anchor, Rect Placement)? _lastMeasuredPlacement;
        private MeasuredAnchor? _flyoutAnchor;
        private DateTime? _flyoutClosedAt, _firstRecoveredLayout;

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
                    _settingsOpenedAt = null;
                    _lastMeasuredPlacement = null;
                    ResetFlyoutRecovery();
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
            TaskbarAnchor.TryGet(out var bounds, out uint edge, out double dpi, out var host);
            UpdatePlacement(host, bounds, edge, dpi, TaskbarAnchor.GetForegroundWindow());
        }

        internal void UpdatePlacement(IntPtr host, Rect bounds, uint edge, double dpi, IntPtr foreground)
        {
            bool alwaysOnTop = _lastAlwaysOnTop = App.Settings.AlwaysOnTop;
            bool pinToTray = App.Settings.TaskbarPinToTray;
            bool useMeasuredLayout = pinToTray || App.Settings.TaskbarFollowIcons;
            // 全屏时先让出屏幕，不依赖 Explorer 此刻的 Z 序，也不转到侧边溢出显示。
            if (!alwaysOnTop && TaskbarAnchor.IsFullscreenOnTaskbarMonitor(host, foreground))
            {
                Topmost = false;
                ResetFlyoutRecovery();
                WaitForLayout(false);
                return;
            }
            if (host == IntPtr.Zero || bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0)
            {
                ResetFlyoutRecovery();
                WaitForLayout(useMeasuredLayout && _strip?.DeviceCount > 0);
                return;
            }
            if (_vertical != (edge == 0 || edge == 2)) { UpdateDevices(); return; }
            if (_strip == null || _strip.DeviceCount == 0)
            {
                ResetFlyoutRecovery();
                WaitForLayout(false);
                return;
            }
            var contentSize = _vertical ? new Size(_strip.Height, _strip.Width) : new Size(_strip.Width, _strip.Height);
            var minimumPinSize = pinToTray && _strip.StyleName == "character"
                ? TaskbarPlacement.ScaleContent(contentSize, 50) : default;
            contentSize = TaskbarPlacement.ScaleContent(contentSize, App.Settings.TaskbarSizePercent);
            Rect placement;
            if (useMeasuredLayout)
            {
                _layout?.Request();
                double reserve = UsesScreenEdge ? 8 : 0;
                var anchor = new MeasuredAnchor(host, bounds, edge, dpi, contentSize, pinToTray,
                    pinToTray ? 0 : TaskbarPlacement.NormalizeIconOffset(App.Settings.TaskbarIconOffset), minimumPinSize);
                TaskbarLayoutSnapshot snapshot = null;
                _layout?.TryGet(bounds, edge, out snapshot, pinToTray);
                if (!TryResolveMeasuredPlacement(anchor, snapshot, reserve, TaskbarAnchor.IsShellFlyoutForeground(),
                    Environment.TickCount64, DateTime.UtcNow, out placement, out bool overflow))
                {
                    SuspendPlacement(overflow);
                    return;
                }
            }
            else
            {
                _lastMeasuredPlacement = null;
                _layoutUnavailableSince = null;
                ResetFlyoutRecovery();
                placement = TaskbarPlacement.Calculate(bounds, edge, contentSize, App.Settings.TaskbarOffset, dpi);
            }
            bool attached = TaskbarAnchor.AttachToExplorer(this, host);
            if (!attached) TaskbarAnchor.Detach(this);
            Topmost = !attached && alwaysOnTop;
            TaskbarAnchor.Move(this, placement);
            bool visible = TaskbarAnchor.EnsureOrder(this, attached, alwaysOnTop, placement, host);
            Opacity = visible ? 1 : 0;
            IsHitTestVisible = visible;
            SetOverflow(false);
        }

        internal bool TryResolveMeasuredPlacement(MeasuredAnchor anchor, TaskbarLayoutSnapshot snapshot,
            double reserve, bool shellFlyout, long now, DateTime utcNow, out Rect placement, out bool overflow)
        {
            if (_flyoutAnchor != anchor) ResetFlyoutRecovery();
            if (shellFlyout)
            {
                _flyoutAnchor = anchor;
                _flyoutClosedAt = null;
                _firstRecoveredLayout = null;
            }
            else if (_flyoutAnchor.HasValue) _flyoutClosedAt ??= utcNow;

            placement = Rect.Empty;
            if (snapshot != null && (anchor.PinToTray
                ? TaskbarPlacement.TryPinToTray(anchor.Bounds, anchor.Edge, anchor.ContentSize, anchor.Dpi,
                    snapshot.Tray, snapshot.Occupied, out placement, reserve) ||
                  (anchor.MinimumPinSize.Width > 0 && TaskbarPlacement.TryFitNearTray(snapshot, anchor.ContentSize,
                    anchor.MinimumPinSize, anchor.Dpi, reserve, out placement))
                : TaskbarPlacement.TryFollow(anchor.Bounds, anchor.Edge, anchor.ContentSize, anchor.Dpi,
                    snapshot.Icons, snapshot.Occupied, out placement, reserve, anchor.IconOffset)))
            {
                _lastMeasuredPlacement = (anchor, placement);
                _layoutUnavailableSince = null;
                if (_flyoutClosedAt is DateTime closedAt && snapshot.CapturedUtc >= closedAt)
                {
                    _firstRecoveredLayout ??= snapshot.CapturedUtc;
                    if (snapshot.CapturedUtc - _firstRecoveredLayout >= TimeSpan.FromMilliseconds(LayoutRecoveryMilliseconds))
                        ResetFlyoutRecovery();
                }
                overflow = false;
                return true;
            }

            // Missing or rejected snapshots cannot end recovery. Explorer may still be rebuilding its tree.
            _firstRecoveredLayout = null;
            overflow = ShouldUseOverflow(allowOverflow: true, _flyoutAnchor.HasValue, now,
                waitForSettingsLayout: snapshot == null);
            if (!overflow && _lastMeasuredPlacement is { } last && last.Anchor == anchor &&
                (snapshot == null || TaskbarPlacement.CanKeep(last.Placement, snapshot, anchor.PinToTray)))
            {
                placement = last.Placement;
                return true;
            }
            _lastMeasuredPlacement = null;
            return false;
        }

        private void ResetFlyoutRecovery()
        {
            _flyoutAnchor = null;
            _flyoutClosedAt = null;
            _firstRecoveredLayout = null;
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
            => SuspendPlacement(ShouldUseOverflow(allowOverflow,
                allowOverflow && TaskbarAnchor.IsShellFlyoutForeground(), Environment.TickCount64));

        private bool ShouldUseOverflow(bool allowOverflow, bool shellFlyout, long now, bool waitForSettingsLayout = false)
        {
            if (!allowOverflow || shellFlyout)
            {
                _layoutUnavailableSince = null;
                return false;
            }
            _layoutUnavailableSince ??= now;
            return now - _layoutUnavailableSince.Value >= LayoutRecoveryMilliseconds &&
                (!waitForSettingsLayout || !_settingsOpenedAt.HasValue ||
                    now - _settingsOpenedAt.Value >= SettingsLayoutGraceMilliseconds);
        }

        internal void OnSettingsOpening(long now) => _settingsOpenedAt = now;

        internal void ApplyTopmostPreference()
        {
            // 侧边窗创建时也会同步窗口偏好。未改动置顶选项时不要重入定位并取消正在显示的溢出窗。
            if (_lastAlwaysOnTop == App.Settings.AlwaysOnTop) return;
            _lastAlwaysOnTop = App.Settings.AlwaysOnTop;
            if (!_lastAlwaysOnTop)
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
