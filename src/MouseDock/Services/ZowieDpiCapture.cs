using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;
using MouseDock.Services.Detection;
using static MouseDock.Services.DesktopPetRawInput;

namespace MouseDock.Services;

// 以尺上的 50 mm 为基准。只保留本次的累计位移，不取系统光标坐标或屏幕缩放。
internal sealed class ZowieDpiStroke
{
    private long x, y, travelX, travelY;
    internal bool Add(int dx, int dy)
    {
        x += dx;
        y += dy;
        travelX += Math.Abs((long)dx);
        travelY += Math.Abs((long)dy);
        return travelX <= 100000 && travelY <= 100000;
    }

    internal (string Axis, int Dpi)? Estimate()
    {
        bool horizontal = Math.Abs(x) >= Math.Abs(y);
        long along = Math.Abs(horizontal ? x : y);
        long across = Math.Abs(horizontal ? y : x);
        long travel = horizontal ? travelX : travelY;
        long drift = horizontal ? travelY : travelX;
        // 斜行、明显折返、往复摇动和空点都不能换算出有效的单轴 DPI。
        if (along < 90 || across * 10 > along || travel * 100 > along * 105 || drift * 4 > along) return null;
        int dpi = (int)Math.Round(along * 25.4 / 50);
        return dpi is >= 50 and <= 42000 ? (horizontal ? "X" : "Y", dpi) : null;
    }
}

internal sealed class ZowieDpiCapture : IDisposable
{
    private const int Input = 0xFF, DeviceChange = 0xFE;
    private const uint Notify = 0x2000, Remove = 1;
    private static readonly uint DeviceSize = (uint)Marshal.SizeOf<RawInputDevice>();
    private static readonly uint HeaderSize = (uint)Marshal.SizeOf<RawInputHeader>();
    private static readonly uint PacketSize = (uint)Marshal.SizeOf<RawInput>();
    private readonly HwndSource source;
    private readonly HwndSourceHook receive;
    private readonly string key;
    private readonly Action<string> abort;
    private readonly ZowieDpiStroke stroke = new();
    private IntPtr device;
    private bool active;

    internal ZowieDpiCapture(HwndSource source, string key, Action<string> abort)
    {
        this.source = source;
        this.key = key;
        this.abort = abort;
        receive = Receive;
    }

    // 每个进程每类设备只有一个注册目标。已由桌宠等窗口占用时不抢占，退出时也只注销自己。
    private static bool RegistrationMatches(IntPtr? owner)
    {
        var entries = new RawInputDevice[16];
        uint count = (uint)entries.Length;
        uint n = GetRegisteredRawInputDevices(entries, ref count, DeviceSize);
        if (n > entries.Length) return false;
        var mice = entries.Take((int)n).Where(e => e.UsagePage == 1 && e.Usage is 0 or 2).ToArray();
        // 部分系统枚举时省略 DEVNOTIFY。仍须核对窗口、用途及无后台输入标志。
        return owner.HasValue
            ? mice is [{ Usage: 2, Flags: 0 or Notify }] && mice[0].Target == owner.Value
            : mice.Length == 0;
    }

    internal bool Begin()
    {
        if (active || source == null || source.IsDisposed || source.Handle == IntPtr.Zero || string.IsNullOrEmpty(key) ||
            HidDiscovery.IsSafeMode || !RegistrationMatches(null)) return false;
        // 仅前台窗口，无 INPUTSINK、NOLEGACY 或设备写入。
        source.AddHook(receive);
        active = RegisterRawInputDevices([new(1, 2, Notify, source.Handle)], 1, DeviceSize);
        if (!active) source.RemoveHook(receive);
        return active;
    }

    private static string PathKey(IntPtr handle)
    {
        uint count = 1024;
        var name = new StringBuilder((int)count);
        uint copied = GetRawInputDeviceInfoW(handle, 0x20000007, name, ref count);
        return copied is > 0 and < 1024 ? ZowieProtocol.MousePathKey(name.ToString()) : null;
    }

    private IntPtr Receive(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (!active) return IntPtr.Zero;
        if (message == DeviceChange) abort("设备变化，请重测");
        if (message != Input || wParam != IntPtr.Zero) return IntPtr.Zero;
        uint size = PacketSize;
        uint copied = GetRawInputData(lParam, 0x10000003, out RawInput data, ref size, HeaderSize);
        if (copied == PacketSize && data.Header.Type != 0) return IntPtr.Zero;
        if (copied != PacketSize || data.Header.Size != PacketSize || data.Header.Device == IntPtr.Zero ||
            (data.Body.MotionFlags & ~8) != 0 || HidDiscovery.IsSafeMode)
            abort("输入无效，请重测");
        else if (data.Body.DeltaX != 0 || data.Body.DeltaY != 0)
        {
            if (device == IntPtr.Zero && PathKey(data.Header.Device) == key) device = data.Header.Device;
            if (device != data.Header.Device) abort("请只移动这只鼠标");
            else if (!stroke.Add(data.Body.DeltaX, data.Body.DeltaY)) abort("距离过长，请重测");
        }
        // WM_INPUT 仍由原窗口过程清理，不拦截鼠标事件。
        return IntPtr.Zero;
    }

    internal (string Axis, int Dpi)? Result() =>
        active && device != IntPtr.Zero && PathKey(device) == key && RegistrationMatches(source.Handle)
            ? stroke.Estimate() : null;

    public void Dispose()
    {
        if (!active) return;
        active = false;
        if (source.IsDisposed) return;
        source.RemoveHook(receive);
        if (RegistrationMatches(source.Handle))
            RegisterRawInputDevices([new(1, 2, Remove, IntPtr.Zero)], 1, DeviceSize);
    }

    [DllImport("user32.dll")]
    private static extern uint GetRegisteredRawInputDevices([Out] RawInputDevice[] entries, ref uint count, uint size);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint GetRawInputDeviceInfoW(IntPtr device, uint command, StringBuilder name, ref uint count);
}
