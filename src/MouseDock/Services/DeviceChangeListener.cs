using System;
using System.Windows.Interop;
using System.Windows.Threading;

namespace MouseDock.Services;

// WM_DEVICECHANGE 的节点变更广播只到顶层窗口。隐藏、无激活的接收窗口与面板模式无关。
internal sealed class DeviceChangeListener : IDisposable
{
    private readonly HwndSource source;
    private readonly DispatcherTimer pending = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private readonly BatteryService battery;
    internal IntPtr Handle => source.Handle;

    internal DeviceChangeListener(BatteryService battery)
    {
        this.battery = battery;
        source = new HwndSource(new HwndSourceParameters("MouseDock device events")
        {
            WindowStyle = unchecked((int)0x80000000), // WS_POPUP，不设置 WS_VISIBLE
            ExtendedWindowStyle = 0x08000080, // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
            Width = 0, Height = 0
        });
        source.AddHook(OnMessage);
        pending.Tick += Refresh;
    }

    private IntPtr OnMessage(IntPtr hwnd, int message, IntPtr code, IntPtr data, ref bool handled)
    {
        // 从第一条通知起算，后续同一批接口不能一再推迟刷新。
        if (message == 0x0219 && code.ToInt64() is 7 or 0x8000 or 0x8004 && !pending.IsEnabled)
            pending.Start();
        return IntPtr.Zero;
    }

    private void Refresh(object sender, EventArgs args)
    {
        pending.Stop();
        battery.Poll();
    }

    public void Dispose()
    {
        pending.Stop();
        pending.Tick -= Refresh;
        source.RemoveHook(OnMessage);
        source.Dispose();
    }
}
