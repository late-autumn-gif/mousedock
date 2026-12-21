using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Services.Detection;

namespace MouseDock.Controls;

public sealed class ZowieDpiButton : Button
{
    private const string Hint = "测 DPI · 按住移 5 cm";
    private ZowieDpiCapture capture;
    private DispatcherTimer timeout;
    private DeviceInfo mouse;
    private Window window;
    private bool keyboard;
    private long started;
    private Key held;
    private string key;

    public ZowieDpiButton()
    {
        Content = Hint;
        ToolTip = "用尺子沿水平或竖直方向移动 5 厘米，松开查看本次估算。也可聚焦后按住空格键操作。";
        DataContextChanged += (_, _) => Reset();
        IsVisibleChanged += (_, _) => { if (!IsVisible) Reset(); };
        Unloaded += (_, _) => Reset();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (capture == null)
        {
            Focus();
            Start(Key.None);
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (!keyboard) Finish();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && capture != null) { Reset(); e.Handled = true; return; }
        if (e.Key is Key.Space or Key.Return)
        {
            e.Handled = true;
            if (!e.IsRepeat && capture == null) Start(e.Key);
            return;
        }
        base.OnKeyDown(e);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.Key is Key.Space or Key.Return)
        {
            e.Handled = true;
            if (keyboard && held == e.Key) Finish();
            return;
        }
        base.OnKeyUp(e);
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        if (capture != null) Reset();
        base.OnLostKeyboardFocus(e);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        if (capture != null && !keyboard) Reset();
        base.OnLostMouseCapture(e);
    }

    private void Start(Key trigger)
    {
        Reset();
        if (!IsVisible || DataContext is not DeviceInfo { CanMeasureZowieDpi: true } target ||
            Window.GetWindow(this) is not { IsActive: true } owner ||
            PresentationSource.FromVisual(this) is not HwndSource source || HidDiscovery.IsSafeMode) return;
        key = target.ZowieMouseKey;
        mouse = target;
        mouse.PropertyChanged += DeviceChanged;
        window = owner;
        window.Deactivated += Cancel;
        keyboard = trigger != Key.None;
        held = trigger;
        capture = new ZowieDpiCapture(source, key, Stop);
        if (!capture.Begin() || !keyboard && !CaptureMouse())
        {
            Stop("输入占用，稍后重试");
            return;
        }
        started = Environment.TickCount64;
        Content = "直移 5 cm 后松开";
        ScheduleTimeout(12);
    }

    private void DeviceChanged(object sender, PropertyChangedEventArgs e)
    {
        if (mouse == null || !mouse.CanMeasureZowieDpi || mouse.ZowieMouseKey != key ||
            e.PropertyName == nameof(DeviceInfo.Name)) Reset();
    }

    private void Cancel(object sender, EventArgs e) => Reset();

    private void Finish()
    {
        if (capture == null) return;
        if (Environment.TickCount64 - started > 12000 || window?.IsActive != true ||
            mouse?.CanMeasureZowieDpi != true || key != mouse.ZowieMouseKey || HidDiscovery.IsSafeMode)
        {
            Reset();
            return;
        }
        var result = capture.Result();
        Stop(result is { } r ? $"{r.Axis} ≈{r.Dpi} DPI · 测量" : "请沿直线重测", result.HasValue ? 30 : 4);
    }

    private void ScheduleTimeout(int seconds)
    {
        timeout ??= new DispatcherTimer(DispatcherPriority.Normal, Dispatcher);
        timeout.Stop();
        timeout.Interval = TimeSpan.FromSeconds(seconds);
        timeout.Tick -= Cancel;
        timeout.Tick += Cancel;
        timeout.Start();
    }

    private void Stop(string text) => Stop(text, 4);

    private void Stop(string text, int seconds)
    {
        Release();
        Content = text;
        ScheduleTimeout(seconds);
    }

    private void Release()
    {
        capture?.Dispose();
        capture = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (window != null) window.Deactivated -= Cancel;
        window = null;
    }

    private void Reset()
    {
        Release();
        timeout?.Stop();
        if (mouse != null) mouse.PropertyChanged -= DeviceChanged;
        mouse = null;
        key = null;
        Content = Hint;
    }
}
