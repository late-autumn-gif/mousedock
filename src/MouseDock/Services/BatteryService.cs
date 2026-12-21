using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Threading;
using MouseDock.Models;

namespace MouseDock.Services
{
    /// <summary>数据源抽象：任何能提供「设备名 + 电量」的东西都可以接进来。</summary>
    public interface IBatterySource
    {
        string Key { get; }
        string Label { get; }
        IEnumerable<DeviceInfo> Read();
    }

    /// <summary>演示源：无需任何硬件，数值会缓慢漂移，用来复刻视频里的动态效果。</summary>
    public sealed class DemoBatterySource : IBatterySource
    {
        public string Key => "demo";
        public string Label => "演示数据";

        private readonly List<DeviceInfo> _devices = new List<DeviceInfo>
        {
            new DeviceInfo { Id = "demo-gpw2",  Name = "Logitech GPW2",      Kind = DeviceKind.Mouse,    Level = 86 },
            new DeviceInfo { Id = "demo-cloud", Name = "Cloud III Wireless", Kind = DeviceKind.Headset,  Level = 64 },
            new DeviceInfo { Id = "demo-vt3s",  Name = "Rapoo VT3S V2",      Kind = DeviceKind.Mouse,    Level = 86 },
            new DeviceInfo { Id = "demo-atk",   Name = "ATK A9 Air+",        Kind = DeviceKind.Mouse,    Level = 65 },
            new DeviceInfo { Id = "demo-rog",   Name = "ROG 夜魔",            Kind = DeviceKind.Keyboard, Level = 71 }
        };

        private readonly Random _rng = new Random(20261022);

        public IEnumerable<DeviceInfo> Read()
        {
            foreach (var d in _devices)
            {
                if (d.Charging)
                {
                    d.Level += _rng.Next(0, 2);
                    if (d.Level >= 100) d.Charging = false;
                }
                else
                {
                    if (_rng.NextDouble() < 0.35) d.Level -= 1;
                    if (d.Level <= 18) d.Charging = true;
                }
                d.Connected = true;
            }
            return _devices;
        }
    }

    /// <summary>JSON 源：外部脚本写文件，本体读取。方便接 HID++/BLE 读取器。</summary>
    public sealed class JsonBatterySource : IBatterySource
    {
        public string Key => "json";
        public string Label => "外部 JSON";

        private readonly string _path;
        private readonly List<DeviceInfo> _cache = new List<DeviceInfo>();

        public JsonBatterySource(string path) => _path = path;

        private sealed class Dto
        {
            public string id { get; set; }
            public string name { get; set; }
            public string kind { get; set; }
            public int level { get; set; }
            public bool charging { get; set; }
            public bool connected { get; set; } = true;
        }

        public IEnumerable<DeviceInfo> Read()
        {
            try
            {
                if (!File.Exists(_path)) return _cache;
                var dtos = JsonSerializer.Deserialize<List<Dto>>(File.ReadAllText(_path),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (dtos == null) return _cache;

                foreach (var dto in dtos)
                {
                    var id = string.IsNullOrWhiteSpace(dto.id) ? dto.name : dto.id;
                    var dev = _cache.FirstOrDefault(x => x.Id == id);
                    if (dev == null)
                    {
                        dev = new DeviceInfo { Id = id, Source = "json" };
                        _cache.Add(dev);
                    }
                    dev.Name = dto.name ?? dev.Name;
                    dev.Kind = ParseKind(dto.kind);
                    dev.Level = dto.level;
                    dev.Charging = dto.charging;
                    dev.Connected = dto.connected;
                }
            }
            catch { /* 文件半写入时忽略这一轮 */ }
            return _cache;
        }

        private static DeviceKind ParseKind(string k)
        {
            if (string.IsNullOrWhiteSpace(k)) return DeviceKind.Other;
            return k.Trim().ToLowerInvariant() switch
            {
                "mouse" or "鼠标" => DeviceKind.Mouse,
                "headset" or "耳机" => DeviceKind.Headset,
                "keyboard" or "键盘" => DeviceKind.Keyboard,
                "controller" or "手柄" => DeviceKind.Controller,
                _ => DeviceKind.Other
            };
        }
    }

    /// <summary>
    /// 实验性 HID 源：枚举 HID 设备，凡是暴露了 Battery Strength（Usage Page 0x06 / Usage 0x20）
    /// 的，直接读特性报告拿百分比。没有该能力的设备（多数 2.4G 接收器）会被跳过。
    /// </summary>
    public sealed class HidBatterySource : IBatterySource
    {
        public string Key => "hid";
        public string Label => "HID 电池（实验）";

        private const uint DIGCF_PRESENT = 0x02;
        private const uint DIGCF_DEVICEINTERFACE = 0x10;
        private const uint GENERIC_READ = 0x80000000;
        private const uint GENERIC_WRITE = 0x40000000;
        private const uint FILE_SHARE_READ = 0x01;
        private const uint FILE_SHARE_WRITE = 0x02;
        private const uint OPEN_EXISTING = 3;

        private static readonly Guid GUID_DEVINTERFACE_HID = new Guid("4D1E55B2-F16F-11CF-88CB-001111000030");

        [StructLayout(LayoutKind.Sequential)]
        private struct SP_DEVICE_INTERFACE_DATA
        {
            public int cbSize;
            public Guid InterfaceClassGuid;
            public int Flags;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HIDD_ATTRIBUTES
        {
            public int Size;
            public ushort VendorID;
            public ushort ProductID;
            public ushort VersionNumber;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HIDP_CAPS
        {
            public ushort Usage;
            public ushort UsagePage;
            public ushort InputReportByteLength;
            public ushort OutputReportByteLength;
            public ushort FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
            public ushort[] Reserved;
            public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices;
            public ushort NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices;
            public ushort NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
        }

        [DllImport("hid.dll")] private static extern bool HidD_GetAttributes(IntPtr h, ref HIDD_ATTRIBUTES a);
        [DllImport("hid.dll")] private static extern bool HidD_GetPreparsedData(IntPtr h, out IntPtr data);
        [DllImport("hid.dll")] private static extern bool HidD_FreePreparsedData(IntPtr data);
        [DllImport("hid.dll")] private static extern int HidP_GetCaps(IntPtr data, ref HIDP_CAPS caps);
        [DllImport("hid.dll")] private static extern bool HidD_GetFeature(IntPtr h, byte[] buffer, int length);
        [DllImport("hid.dll", CharSet = CharSet.Unicode)] private static extern bool HidD_GetProductString(IntPtr h, byte[] buffer, int length);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SetupDiGetClassDevs(ref Guid guid, IntPtr enumerator, IntPtr hwndParent, uint flags);
        [DllImport("setupapi.dll")]
        private static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr devInfo, ref Guid guid, uint index, ref SP_DEVICE_INTERFACE_DATA data);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
        private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA data, IntPtr detail, int size, out int required, IntPtr devInfo);
        [DllImport("setupapi.dll")]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);

        private readonly List<DeviceInfo> _cache = new List<DeviceInfo>();

        public IEnumerable<DeviceInfo> Read()
        {
            var list = new List<DeviceInfo>();
            Enumerate(list);
            return list;
        }

        private void Enumerate(List<DeviceInfo> result)
        {
            IntPtr set = IntPtr.Zero;
            try
            {
                var guid = GUID_DEVINTERFACE_HID;
                set = SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
                if (set == IntPtr.Zero || set == new IntPtr(-1)) return;

                var did = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
                for (uint i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref did); i++)
                {
                    const int detailSize = 1024;
                    IntPtr detail = Marshal.AllocHGlobal(detailSize);
                    try
                    {
                        Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                        if (!SetupDiGetDeviceInterfaceDetail(set, ref did, detail, detailSize, out _, IntPtr.Zero)) continue;
                        string path = Marshal.PtrToStringUni(new IntPtr(detail.ToInt64() + 4));
                        if (string.IsNullOrEmpty(path)) continue;

                        TryReadDevice(path, result);
                    }
                    finally { Marshal.FreeHGlobal(detail); }
                }
            }
            catch { /* 任何 P/Invoke 异常都不应影响界面 */ }
            finally
            {
                if (set != IntPtr.Zero && set != new IntPtr(-1)) SetupDiDestroyDeviceInfoList(set);
            }
        }

        private void TryReadDevice(string path, List<DeviceInfo> result)
        {
            IntPtr h = CreateFile(path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
                IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
            if (h == IntPtr.Zero || h == new IntPtr(-1)) return;
            try
            {
                var attr = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf<HIDD_ATTRIBUTES>() };
                if (!HidD_GetAttributes(h, ref attr)) return;

                string name = ProductName(h) ?? $"0x{attr.VendorID:X4}:0x{attr.ProductID:X4}";

                if (!HidD_GetPreparsedData(h, out IntPtr pre)) return;
                HIDP_CAPS caps = default;
                try { HidP_GetCaps(pre, ref caps); } finally { HidD_FreePreparsedData(pre); }

                // Usage Page: 0x06 Generic Device Controls / Usage 0x20 Battery Strength
                bool hasBatteryUsage = caps.FeatureReportByteLength > 0 &&
                                       ((caps.UsagePage == 0x06 && caps.Usage == 0x20) || caps.UsagePage == 0x84);

                if (!hasBatteryUsage) return;

                var buffer = new byte[Math.Max(2, (int)caps.FeatureReportByteLength)];
                if (!HidD_GetFeature(h, buffer, buffer.Length)) return;
                int level = buffer.Length > 1 ? buffer[1] : buffer[0];
                if (level <= 0 || level > 100) return;

                string id = $"hid-{attr.VendorID:X4}-{attr.ProductID:X4}";
                var dev = _cache.FirstOrDefault(x => x.Id == id);
                if (dev == null)
                {
                    dev = new DeviceInfo { Id = id, Source = "hid", Kind = GuessKind(name) };
                    _cache.Add(dev);
                }
                dev.Name = name;
                dev.Level = level;
                dev.Connected = true;
                result.Add(dev);
            }
            finally { CloseHandle(h); }
        }

        private static string ProductName(IntPtr h)
        {
            var buf = new byte[256];
            if (!HidD_GetProductString(h, buf, buf.Length)) return null;
            string s = System.Text.Encoding.Unicode.GetString(buf).TrimEnd('\0').Trim();
            return string.IsNullOrWhiteSpace(s) ? null : s;
        }

        private static DeviceKind GuessKind(string name)
        {
            string n = name.ToLowerInvariant();
            if (n.Contains("mouse") || n.Contains("鼠标")) return DeviceKind.Mouse;
            if (n.Contains("keyboard") || n.Contains("键盘")) return DeviceKind.Keyboard;
            if (n.Contains("headset") || n.Contains("耳机") || n.Contains("audio")) return DeviceKind.Headset;
            if (n.Contains("gamepad") || n.Contains("controller") || n.Contains("手柄")) return DeviceKind.Controller;
            return DeviceKind.Other;
        }
    }

    /// <summary>定时轮询数据源，把结果同步进一个可绑定的集合。</summary>
    public sealed class BatteryService : IDisposable
    {
        private readonly DispatcherTimer _timer;
        private readonly DispatcherTimer _sc580Timer;
        private const int Sc580ConfirmationCount = 5;
        private const long Sc580ConfirmationWindowMs = 5000;
        private const long Sc580ConfirmationStepMs = Sc580ConfirmationWindowMs / (Sc580ConfirmationCount - 1);
        private readonly Dictionary<string, (string Transport, string Detail, long First, int Count)> _sc580Zeros = new();
        private long _sc580NextDue;
        private IBatterySource _source;
        private readonly List<DeviceInfo> _mirror = new List<DeviceInfo>();
        private readonly Dictionary<string, int> _misses = new Dictionary<string, int>();
        private readonly Dictionary<string, int> _absent = new Dictionary<string, int>();
        private readonly Dictionary<string, (int Level, bool Estimated, DateTime At)> _lastKnown = new Dictionary<string, (int, bool, DateTime)>();
        private int _refreshSeconds = 5;
        private DevicePreferences _preferences;
        private bool _applyingPreferences;
        private bool _refreshRequested;
        private bool _disposed;
        private readonly HashSet<string> _pendingCacheReset = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public ObservableCollection<DeviceInfo> Devices { get; } = new ObservableCollection<DeviceInfo>();
        public const int DisplayDeviceLimit = 6;
        public ObservableCollection<DeviceInfo> VisibleDevices { get; } = new ObservableCollection<DeviceInfo>();
        internal DevicePreferences Preferences => _preferences;
        public event EventHandler PreferencesChanged;

        public event EventHandler Refreshed;
        internal event EventHandler ScanSettled;
        internal event Action<DeviceInfo> ChargeCompleted;
        private readonly HashSet<(string Id, string Transport, string Detail)> _chargingSessions = new();

        private void UpdateChargeSessions(IEnumerable<DeviceInfo> devices)
        {
            var active = devices.Where(d => d.Connected && d.RecognitionEnabled).ToArray();
            var keys = active.Select(d => (d.Id, d.Transport, d.Detail)).ToHashSet();
            _chargingSessions.IntersectWith(keys);
            foreach (var device in active)
            {
                var key = (device.Id, device.Transport, device.Detail);
                if (device.IsFullActive && _chargingSessions.Remove(key))
                    ChargeCompleted?.Invoke(device);
                else if (device.IsChargingActive)
                    _chargingSessions.Add(key);
            }
        }
        public event EventHandler SourceChanged;
        public IBatterySource Source => _source;

        public BatteryService(AppSettings settings) : this(settings, null, true) { }

        internal BatteryService(AppSettings settings, IBatterySource source, bool start)
        {
            _preferences = new DevicePreferences(settings);
            _source = source ?? CreateSource(settings, _preferences);
            _refreshSeconds = Math.Max(5, settings.RefreshSeconds);
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(_refreshSeconds) };
            _timer.Tick += (_, __) => Poll();
            _powerTimer.Tick += RefreshPower;
            _sc580Timer = new DispatcherTimer();
            _sc580Timer.Tick += (_, __) =>
            {
                _sc580Timer.Stop();
                if (Environment.TickCount64 < _sc580NextDue)
                {
                    ScheduleSc580Confirmation();
                    return;
                }
                Poll();
            };
            if (start) { _timer.Start(); Poll(); }
        }

        public void Configure(AppSettings settings)
        {
            string key = settings.Provider ?? "auto";
            bool changedSettings = !_preferences.IsFor(settings);
            if (changedSettings) _preferences = new DevicePreferences(settings);
            if (changedSettings || _source == null || _source.Key != key)
            {
                _source = CreateSource(settings, _preferences);
                _sc580Zeros.Clear();
                _sc580Timer.Stop();
                foreach (var d in Devices) d.PropertyChanged -= OnDeviceChanged;
                _mirror.Clear();
                Devices.Clear();
                VisibleDevices.Clear();
                SourceChanged?.Invoke(this, EventArgs.Empty);
            }
            _refreshSeconds = Math.Max(5, settings.RefreshSeconds);
            _timer.Interval = TimeSpan.FromSeconds(_refreshSeconds);
            Poll();
        }

        private static IBatterySource CreateSource(AppSettings settings, DevicePreferences preferences)
        {
            switch ((settings.Provider ?? "auto").ToLowerInvariant())
            {
                case "demo":
                    return new DemoBatterySource();
                case "json":
                    return new JsonBatterySource(string.IsNullOrWhiteSpace(settings.JsonPath)
                        ? Path.Combine(SettingsStore.Dir, "devices.json")
                        : settings.JsonPath);
                case "hid":
                    return new HidBatterySource();
                default:
                    return new Detection.AutoDetectSource(preferences);
            }
        }

        public void Poll() => _ = PollAsync();

        private bool _polling;
        private readonly DispatcherTimer _powerTimer = new() { Interval = TimeSpan.FromMilliseconds(225) };
        private readonly Dictionary<string, (long Due, int Failures)> _powerRetry = new();
        private int _scanVersion;
        private bool _readingPower;
        private bool _hidComplete;
        private readonly HashSet<string> _newerPower = new();

        private bool CanRefreshPower(DeviceInfo d) =>
            (d.Detail == "391D:2A05" || d.Detail is "3837:1018" or "3837:4031" &&
                string.Equals(d.RawName?.Trim(), Detection.VendorProtocol.A7V3ProProduct, StringComparison.OrdinalIgnoreCase)) &&
            d.Connected && d.RecognitionEnabled && _absent.GetValueOrDefault(d.Id) == 0;

        private void SchedulePower()
        {
            if (_disposed || !_timer.IsEnabled || _source is not Detection.AutoDetectSource ||
                Detection.HidDiscovery.IsSafeMode || !Devices.Any(CanRefreshPower)) return;
            _powerTimer.Start();
        }

        private async void RefreshPower(object sender, EventArgs e)
        {
            if (_disposed || _readingPower || (_polling && !_hidComplete) || Detection.HidDiscovery.IsSafeMode) return;
            long now = Environment.TickCount64;
            var candidates = Devices.Where(d => CanRefreshPower(d) && now >= _powerRetry.GetValueOrDefault(d.Id).Due)
                .OrderBy(d => d.Detail != "391D:2A05")
                .Select(d => (Device: d, d.Id, d.Detail)).ToArray();
            if (candidates.Length == 0) return;
            int scan = _scanVersion;
            var preferences = _preferences;
            int generation = preferences.Generation;
            _readingPower = true;
            try
            {
                foreach (var (device, id, detail) in candidates)
                {
                    if (_disposed || scan != _scanVersion || generation != preferences.Generation) return;
                    Detection.HidDiscovery.PowerReading? sample;
                    try
                    {
                        sample = await System.Threading.Tasks.Task.Run(() =>
                            Detection.HidDiscovery.RefreshPower(id, detail, preferences));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ExternalException)
                    {
                        sample = null;
                    }
                    // 全量刷新、取消识别或设置变化后，旧回调不能覆盖新一轮数据。
                    if (_disposed || scan != _scanVersion || generation != preferences.Generation ||
                        Detection.HidDiscovery.IsSafeMode || !CanRefreshPower(device)) return;
                    if (sample is not { } reading || !reading.Sleeping && (reading.Stale || reading.Level < 0))
                    {
                        int failures = Math.Min(5, _powerRetry.GetValueOrDefault(id).Failures + 1);
                        // 两轮短暂超时在真机上可自行恢复。持续无应答才降级并延长间隔。
                        _powerRetry[id] = (failures < 3 ? 0 : Environment.TickCount64 + (125 << failures), failures);
                        if (failures < 3) continue;
                        reading = new(-1, false, true, false);
                    }
                    else _powerRetry.Remove(id);
                    if (_polling) _newerPower.Add(id);
                    if (!ApplyPowerReading(device, reading)) continue;
                    if (!device.IsStale && device.HasLevel)
                        _lastKnown[id] = (device.Level, false, DateTime.UtcNow);
                    RefreshVisible();
                }
            }
            finally { _readingPower = false; }
        }

        internal static bool ApplyPowerReading(DeviceInfo device, Detection.HidDiscovery.PowerReading reading)
        {
            int level = reading.Level >= 0 ? reading.Level : device.Level;
            bool stale = level >= 0 && (reading.Stale || reading.Sleeping || reading.Level < 0);
            bool charging = !stale && reading.Level >= 0 && reading.Charging;
            if (device.Level == level && device.IsStale == stale && device.IsSleeping == reading.Sleeping &&
                device.Charging == charging) return false;
            device.Level = level;
            device.Charging = charging;
            device.IsStale = stale;
            device.IsSleeping = reading.Sleeping;
            device.PeripheralConfirmed = level >= 0 && !stale;
            device.Note = reading.Sleeping ? "VGN F7 键盘休眠中" : stale ? "上次有效电量，待刷新" :
                level < 0 ? "未取得可靠电量" : device.Detail == "391D:2A05" ? "VGN F7 接收器上报" : "MHUB 0900 双帧确认";
            return true;
        }

        /// <summary>探测要访问 P/Invoke 与 WinRT，放到线程池跑，避免卡住 UI。</summary>
        public async System.Threading.Tasks.Task PollAsync()
        {
            if (_disposed) return;
            if (_polling) { _refreshRequested = true; return; }
            _powerTimer.Stop();
            _scanVersion++;
            _hidComplete = false;
            _newerPower.Clear();
            _polling = true;
            try { await PollCoreAsync(); }
            finally
            {
                _polling = false;
                _newerPower.Clear();
                if (_refreshRequested && !_disposed)
                {
                    _refreshRequested = false;
                    _ = _timer.Dispatcher.BeginInvoke(new Action(Poll));
                }
                else if (!_disposed) ScanSettled?.Invoke(this, EventArgs.Empty);
            }
        }

        // 只提前更新同一物理设备已核实的状态。设备增删、历史、充满提醒和 DPI 留给完整快照。
        internal void ApplyEarlyPower(IEnumerable<DeviceInfo> readings)
        {
            bool changed = false;
            foreach (var reading in readings)
            {
                var device = _mirror.FirstOrDefault(d => d.Id == reading.Id);
                if (device == null || !device.Connected || !device.RecognitionEnabled || !reading.Connected ||
                    device.Detail != reading.Detail || device.Transport != reading.Transport || reading.IsStale ||
                    reading.IsSleeping || reading.Sc580ZeroCandidate.HasValue ||
                    (!reading.HasLevel && !reading.HasZowieUsbVoltage) || device.IsZowieMouse != reading.IsZowieMouse ||
                    !_preferences.CanRead(DevicePreferences.Keys(device)) ||
                    (device.Charging == reading.Charging && device.ChargeFull == reading.ChargeFull &&
                     !device.IsStale && !device.IsSleeping && device.Level == reading.Level &&
                     (!device.IsZowieMouse || device.Millivolts == reading.Millivolts &&
                      device.ZowieChargeMode == reading.ZowieChargeMode && !device.CachedCentivolts.HasValue))) continue;
                if (device.IsZowieMouse)
                {
                    // 新鲜的百分比或直连电压不能与上一次接收器的缓存档位并存。
                    device.CachedCentivolts = null;
                    device.BatteryBand = "";
                }
                device.Level = reading.Level;
                device.IsBatteryEstimated = reading.IsBatteryEstimated;
                device.Millivolts = reading.Millivolts;
                device.ZowieChargeMode = reading.ZowieChargeMode;
                device.Charging = reading.Charging;
                device.ChargeFull = reading.ChargeFull;
                device.IsSleeping = device.IsStale = false;
                device.Note = reading.Note;
                changed = true;
            }
            if (changed) RefreshVisible();
        }

        private async System.Threading.Tasks.Task PollCoreAsync()
        {
            var source = _source;
            int generation = _preferences.Generation;
            int version = _scanVersion;
            string[] reset = _pendingCacheReset.ToArray();
            _pendingCacheReset.Clear();
            List<DeviceInfo> snapshot = null;
            long scanStarted = Environment.TickCount64;
            try
            {
                snapshot = await System.Threading.Tasks.Task.Run(() =>
                {
                    foreach (string id in reset) Detection.HidDiscovery.InvalidateDeviceHints(id);
                    IEnumerable<DeviceInfo> read = source is Detection.AutoDetectSource auto
                        ? auto.Read(hid =>
                        {
                            var early = new Detection.AutoDetectSource().UpdateFromDetection(hid)
                                .Where(d => d.Connected && !d.IsStale && !d.Sc580ZeroCandidate.HasValue &&
                                    (d.HasLevel || d.HasZowieUsbVoltage || d.IsChargingActive || d.IsFullActive)).ToList();
                            if (early.Count == 0 && !hid.Any(d => d.IsSleeping)) return;
                            _ = _timer.Dispatcher.BeginInvoke(new Action(() =>
                            {
                                if (!_disposed && _polling && version == _scanVersion && generation == _preferences.Generation &&
                                    ReferenceEquals(source, _source) && !Detection.HidDiscovery.IsSafeMode)
                                {
                                    ApplyEarlyPower(early);
                                    _hidComplete = true;
                                    SchedulePower();
                                }
                            }));
                        }) : source.Read();
                    return read?.Select(d => new DeviceInfo
                    {
                        RawName = d.RawName, ConfirmedModel = d.ConfirmedModel, InterfaceDiscovered = d.InterfaceDiscovered, ReceiverDiscovered = d.ReceiverDiscovered, PeripheralConfirmed = d.PeripheralConfirmed, HandledByLabel = d.HandledByLabel, Dpi = d.Dpi,
                        DpiCapturedAt = d.Dpi > 0 && !d.IsStale ? DateTimeOffset.UtcNow : default,
                        Id = d.Id, Name = d.Name, Kind = d.Kind, Source = d.Source,
                        Transport = d.Transport, Detail = d.Detail, Note = d.Note, DpiSettings = d.DpiSettings,
                        Connected = d.Connected, Level = d.Level, Sc580ZeroCandidate = d.Sc580ZeroCandidate, IsBatteryEstimated = d.IsBatteryEstimated, BatteryBand = d.BatteryBand, Charging = d.Charging, ChargeFull = d.ChargeFull,
                        Selected = d.Selected, IsStale = d.IsStale, IsSleeping = d.IsSleeping,
                        CachedCentivolts = d.CachedCentivolts,
                        ZowieMouseKey = d.RecognitionEnabled && d.Connected ? d.ZowieMouseKey : null,
                        ZowieMouseFirmware = d.ZowieMouseFirmware,
                        ZowieReceivedPackets = d.RecognitionEnabled && d.Connected && d.ZowieReceivedPackets,
                        ZowieChargeMode = d.RecognitionEnabled && d.Connected && !d.IsStale ? d.ZowieChargeMode : null,
                        Millivolts = d.RecognitionEnabled && d.Connected && !d.IsStale ? d.Millivolts : null,
                        DetectionIds = d.DetectionIds?.ToArray()
                    }).ToList();
                });
            }
            catch { }
            if (_disposed || !ReferenceEquals(source, _source)) return;
            if (generation != _preferences.Generation) { _refreshRequested = true; return; }
            if (snapshot == null)
            {
                _sc580Zeros.Clear();
                _sc580Timer.Stop();
                return;
            }

            bool migratedPreferences = _preferences.MigrateLegacyIds(snapshot);
            foreach (var incoming in snapshot)
            {
                _preferences.Apply(incoming);
                if (!incoming.RecognitionEnabled) { incoming.Level = -1; incoming.IsBatteryEstimated = false; incoming.BatteryBand = ""; incoming.Charging = false; incoming.ChargeFull = false; incoming.IsStale = false; incoming.IsSleeping = false; incoming.Dpi = -1; incoming.DpiSettings = null; }
                bool confirmedSc580Zero = ApplySc580ZeroConfirmation(incoming, scanStarted);
                var existing = _mirror.FirstOrDefault(x => x.Id == incoming.Id);
                // 蓝牙枚举期间到达的较新电量，不能被本轮较早的 HID 快照改回去。
                if (existing != null && incoming.RecognitionEnabled && incoming.Connected &&
                    _newerPower.Contains(incoming.Id) && incoming.Detail == existing.Detail &&
                    incoming.Transport == existing.Transport)
                {
                    incoming.Level = existing.Level;
                    incoming.Charging = existing.Charging;
                    incoming.IsStale = existing.IsStale;
                    incoming.IsSleeping = existing.IsSleeping;
                    incoming.PeripheralConfirmed = existing.PeripheralConfirmed;
                    incoming.Note = existing.Note;
                }
                if (!incoming.Connected)
                {
                    if (existing != null)
                    {
                        existing.Connected = false;
                        existing.Dpi = -1;
                        existing.DpiCapturedAt = default;
                        existing.PropertyChanged -= OnDeviceChanged;
                        _mirror.Remove(existing);
                        Devices.Remove(existing);
                    }
                    _misses.Remove(incoming.Id);
                    _absent.Remove(incoming.Id);
                    continue;
                }

                // 同一物理设备暂时只剩接收器名称时，保留上一次可确认的显示名称。
                if (incoming.RecognitionEnabled && existing != null &&
                    (incoming.Level < 0 || incoming.IsStale) &&
                    incoming.Transport == existing.Transport && incoming.Detail == existing.Detail &&
                    string.IsNullOrWhiteSpace(incoming.ConfirmedModel) &&
                    (!string.IsNullOrWhiteSpace(existing.ConfirmedModel) ||
                     (existing.Level >= 0 && incoming.Name?.Contains("接收器", StringComparison.Ordinal) == true &&
                      existing.Name?.Contains("接收器", StringComparison.Ordinal) == false)))
                {
                    incoming.Name = existing.Name;
                    incoming.Kind = existing.Kind;
                    incoming.ConfirmedModel = existing.ConfirmedModel;
                }

                // 这条满电回包已经被读取器降级，不能再从历史缓存补回 100%。
                bool rejectedFull = incoming.Level < 0 && incoming.HandledByLabel == nameof(Detection.HandledBy.ExtraKeyboard) &&
                    incoming.Detail == "41E4:2001" &&
                    incoming.Note?.Contains(Detection.KeyboardExpansionMchoseBy.UnconfirmedFullDiagnostic, StringComparison.Ordinal) == true;
                if (rejectedFull && _lastKnown.TryGetValue(incoming.Id, out var previousFull) && previousFull.Level == 100)
                    _lastKnown.Remove(incoming.Id);

                // 设备还在，只是这一次没读到（厂商通道忙/设备刚唤醒）：
                // 保留上一次的有效读数，避免百分比闪成「—」；连续 6 次读不到再清零
                if (!incoming.IsZowieMouse && incoming.RecognitionEnabled && existing != null && incoming.Level < 0 && string.IsNullOrEmpty(incoming.BatteryBand) &&
                    existing.Level >= 0 && !(rejectedFull && existing.Level == 100) && !incoming.ChargeFull && !incoming.Charging)
                {
                    // 设备休眠 / 通道忙：一直沿用上一次成功的读数，只标记为「旧值」，
                    // 这样鼠标静止十秒、几分钟都不会突然变成 —
                    int misses;
                    _misses.TryGetValue(incoming.Id, out misses);
                    misses++;
                    _misses[incoming.Id] = misses;
                    incoming.Level = existing.Level;
                    incoming.IsBatteryEstimated = existing.IsBatteryEstimated;
                    incoming.Charging = !incoming.IsSleeping && existing.Charging;
                    incoming.IsStale = true; // Cached charge flags must not keep a live charging animation running.
                }
                else if (!string.IsNullOrEmpty(incoming.BatteryBand) && !incoming.IsStale)
                {
                    _misses[incoming.Id] = 0;
                    _lastKnown.Remove(incoming.Id);
                }
                else if (incoming.Level >= 0 && !incoming.IsStale)
                {
                    _misses[incoming.Id] = 0;
                    incoming.IsStale = false;
                    if (confirmedSc580Zero || incoming.IsZowieMouse) _lastKnown.Remove(incoming.Id);
                    else _lastKnown[incoming.Id] = (incoming.Level, incoming.IsBatteryEstimated, DateTime.UtcNow);
                }

                _absent[incoming.Id] = 0;
                if (incoming.IsStale && incoming.Level >= 0)
                    incoming.Note = "上次有效电量，待刷新（不是实时读数）。" + incoming.Note;

                if (existing == null)
                {
                    // 短暂掉线后重新出现：如果几分钟内读过，先用旧值顶上，避免界面闪成 —
                    if (!incoming.IsZowieMouse && incoming.RecognitionEnabled && incoming.Level < 0 && string.IsNullOrEmpty(incoming.BatteryBand) && !incoming.Charging && !incoming.ChargeFull && _lastKnown.TryGetValue(incoming.Id, out var last)
                        && (DateTime.UtcNow - last.At).TotalMinutes < 10)
                    {
                        incoming.Level = last.Level;
                        incoming.IsBatteryEstimated = last.Estimated;
                        incoming.IsStale = true;
                    }
                    _mirror.Add(incoming);
                    incoming.PropertyChanged += OnDeviceChanged;
                    Devices.Add(incoming);
                    continue;
                }
                if (!ReferenceEquals(existing, incoming))
                {
                    existing.Name = incoming.Name;
                    existing.Kind = incoming.Kind;
                    existing.Level = incoming.Level;
                    existing.IsBatteryEstimated = incoming.IsBatteryEstimated;
                    existing.CachedCentivolts = incoming.CachedCentivolts;
                    existing.ZowieMouseFirmware = incoming.ZowieMouseFirmware;
                    existing.ZowieReceivedPackets = incoming.ZowieReceivedPackets;
                    existing.ZowieChargeMode = incoming.RecognitionEnabled && incoming.Connected && !incoming.IsStale ? incoming.ZowieChargeMode : null;
                    existing.Millivolts = incoming.RecognitionEnabled && !incoming.IsStale ? incoming.Millivolts : null;
                    existing.BatteryBand = incoming.BatteryBand;
                    existing.Dpi = incoming.Dpi;
                    existing.DpiSettings = incoming.DpiSettings;
                    existing.Charging = incoming.Charging;
                    existing.ChargeFull = incoming.ChargeFull;
                    existing.Connected = incoming.Connected;
                    existing.Transport = incoming.Transport;
                    existing.Detail = incoming.Detail;
                    existing.Note = incoming.Note;
                    existing.IsStale = incoming.IsStale;
                    existing.IsSleeping = incoming.IsSleeping;
                    existing.Dpi = incoming.Dpi;
                    existing.DpiCapturedAt = incoming.DpiCapturedAt;
                    existing.RawName = incoming.RawName; existing.ConfirmedModel = incoming.ConfirmedModel;
                    existing.InterfaceDiscovered = incoming.InterfaceDiscovered; existing.ReceiverDiscovered = incoming.ReceiverDiscovered; existing.PeripheralConfirmed = incoming.PeripheralConfirmed;
                    existing.DetectionIds = incoming.DetectionIds;
                    existing.ZowieMouseKey = incoming.RecognitionEnabled ? incoming.ZowieMouseKey : null;
                    ApplyPreferences(existing);
                }
            }

            // 只保留本轮快照里还存在的设备：拔掉/断开的立即从界面移除
            var alive = new HashSet<string>(snapshot.Select(d => d.Id));
            foreach (var id in _sc580Zeros.Keys.Where(id => !alive.Contains(id)).ToArray())
                _sc580Zeros.Remove(id);
            ScheduleSc580Confirmation();
            for (int i = Devices.Count - 1; i >= 0; i--)
            {
                if (alive.Contains(Devices[i].Id)) continue;

                // 单轮没出现不算拔掉（USB 枚举偶发失败），连续 3 轮（约 15 秒）才移除
                int missTimes;
                _absent.TryGetValue(Devices[i].Id, out missTimes);
                missTimes++;
                _absent[Devices[i].Id] = missTimes;
                if (missTimes < 3)
                {
                    if (Devices[i].IsZowieMouse)
                    {
                        // 重新配对后可能仍是同一接收器，不能沿用上一只鼠标的读数。
                        Devices[i].Level = -1;
                        Devices[i].Charging = Devices[i].ChargeFull = false;
                        Devices[i].PeripheralConfirmed = false;
                        ClearZowieDpi(Devices[i]);
                        Devices[i].IsStale = false;
                    }
                    Devices[i].IsSleeping = false;
                    Devices[i].Millivolts = null;
                    Devices[i].ZowieChargeMode = null;
                    if (Devices[i].CachedCentivolts.HasValue)
                    {
                        Devices[i].CachedCentivolts = null;
                        Devices[i].ZowieMouseFirmware = null;
                        Devices[i].ZowieReceivedPackets = false;
                        Devices[i].BatteryBand = "";
                    }
                    if (Devices[i].HasLevel) Devices[i].IsStale = true;
                    continue;
                }
                Devices[i].Connected = false;
                Devices[i].Dpi = -1;
                Devices[i].DpiCapturedAt = default;
                _mirror.Remove(Devices[i]);
                Devices[i].PropertyChanged -= OnDeviceChanged;
                Devices.RemoveAt(i);
            }

            var target = TimeSpan.FromSeconds(Devices.Any(d => alive.Contains(d.Id) && d.IsChargingActive)
                ? Math.Min(_refreshSeconds, 8) : _refreshSeconds);
            if (_timer.Interval != target) _timer.Interval = target;

            foreach (string key in _powerRetry.Keys.ToArray())
                if (!alive.Contains(key) || Devices.Any(d => d.Id == key && (d.IsSleeping || d.HasLevel && !d.IsStale)))
                    _powerRetry.Remove(key);
            SchedulePower();
            UpdateChargeSessions(Devices.Where(d => alive.Contains(d.Id)));
            RefreshVisible();
            if (migratedPreferences) PreferencesChanged?.Invoke(this, EventArgs.Empty);
        }

        private void ApplyPreferences(DeviceInfo device)
        {
            _applyingPreferences = true;
            try { _preferences.Apply(device); }
            finally { _applyingPreferences = false; }
        }

        private void OnDeviceChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (_applyingPreferences) return;
            if (e.PropertyName == nameof(DeviceInfo.Selected))
            {
                var device = (DeviceInfo)sender;
                bool refresh = device.Selected && _preferences.Enable(device);
                SaveSelection();
                if (refresh) Poll();
            }
        }

        public void SaveSelection()
        {
            _preferences.CaptureSelection(Devices);
            foreach (var d in Devices) ApplyPreferences(d);
            RefreshVisible();
            PreferencesChanged?.Invoke(this, EventArgs.Empty);
        }

        public void SetSelected(DeviceInfo device, bool selected)
        {
            device.Selected = selected;
        }

        internal string ZowieModel(DeviceInfo device) => _preferences.ZowieModel(device);

        internal bool SetZowieModel(DeviceInfo device, string model)
        {
            if (!Devices.Contains(device) || !_preferences.SetZowieModel(device, model)) return false;
            RefreshVisible();
            PreferencesChanged?.Invoke(this, EventArgs.Empty);
            return true;
        }

        internal string SetDisplayName(DeviceInfo device, string name)
        {
            if (string.IsNullOrWhiteSpace(device?.Id) || !Devices.Contains(device))
                return "此设备已断开，请在重新连接后修改名称。";
            string error = _preferences.SetDisplayName(device, name);
            if (error == null) RefreshVisible();
            return error;
        }

        public void HideDevice(DeviceInfo device)
        {
            _preferences.Hide(device);
            _applyingPreferences = true;
            try { device.Selected = false; }
            finally { _applyingPreferences = false; }
            SaveSelection();
        }

        public void CancelRecognition(DeviceInfo device)
        {
            _preferences.Disable(device);
            ClearReading(device);
            _applyingPreferences = true;
            try { device.Selected = false; }
            finally { _applyingPreferences = false; }
            SaveSelection();
            Poll();
        }

        public void Reidentify(DeviceInfo device)
        {
            _sc580Zeros.Remove(device.Id);
            ScheduleSc580Confirmation();
            ClearZowieDpi(device);
            _preferences.Enable(device, forceRefresh: true);
            foreach (string key in DevicePreferences.Keys(device)) _pendingCacheReset.Add(key);
            // Query again without deleting the last real percentage or confirmed
            // identity. An asleep device must not turn a rescan into permanent "—".
            device.Charging = false;
            device.ChargeFull = false;
            device.IsSleeping = false;
            device.IsStale = device.HasLevel;
            device.Note = device.HasLevel ? "正在重新识别；待刷新，保留上次有效电量。" : "正在重新识别；尚未取得有效电量。";
            _applyingPreferences = true;
            try { device.Selected = true; }
            finally { _applyingPreferences = false; }
            SaveSelection();
            Poll();
        }

        private static void ClearZowieDpi(DeviceInfo device)
        {
            if (!device.IsZowieMouse) return;
            device.ZowieMouseKey = null;
            device.Dpi = -1;
            device.DpiSettings = null;
            device.DpiCapturedAt = default;
        }

        private void ClearReading(DeviceInfo device)
        {
            ClearZowieDpi(device);
            _sc580Zeros.Remove(device.Id);
            ScheduleSc580Confirmation();
            _lastKnown.Remove(device.Id);
            _misses.Remove(device.Id);
            device.Level = -1;
            device.CachedCentivolts = null;
            device.ZowieMouseFirmware = null;
            device.ZowieReceivedPackets = false;
            device.Millivolts = null;
            device.ZowieChargeMode = null;
            device.BatteryBand = "";
            device.IsBatteryEstimated = false;
            device.Charging = false;
            device.ChargeFull = false;
            device.IsStale = false;
            device.IsSleeping = false;
        }

        private bool ApplySc580ZeroConfirmation(DeviceInfo incoming, long scanStarted)
        {
            bool candidate = incoming.Connected && incoming.RecognitionEnabled && !incoming.IsStale &&
                incoming.ConfirmedModel == Detection.M137FeatureProtocol.ModelForIdentity("M137") &&
                (incoming.Sc580ZeroCandidate.HasValue || incoming.Level == 0 && !incoming.IsBatteryEstimated);
            if (!candidate)
            {
                _sc580Zeros.Remove(incoming.Id);
                return false;
            }

            if (!_sc580Zeros.TryGetValue(incoming.Id, out var state) ||
                state.Transport != incoming.Transport || state.Detail != incoming.Detail)
                state = (incoming.Transport, incoming.Detail, Environment.TickCount64, 1);
            else if (incoming.Sc580ZeroCandidate is > 0)
            {
                _sc580Zeros.Remove(incoming.Id);
                incoming.Level = incoming.Sc580ZeroCandidate.Value;
                incoming.Note = "SC580 零值复核读到了新的非零电量。";
                return false;
            }
            else if (state.Count < Sc580ConfirmationCount && scanStarted - state.First >= state.Count * Sc580ConfirmationStepMs)
                state.Count++;
            _sc580Zeros[incoming.Id] = state;

            if (state.Count == Sc580ConfirmationCount)
            {
                incoming.Level = 0;
                incoming.Note = $"SC580 经过至少 {Sc580ConfirmationWindowMs / 1000} 秒的 {Sc580ConfirmationCount} 轮读取确认 0%。";
                return true;
            }

            incoming.Level = -1;
            incoming.Charging = incoming.ChargeFull = false;
            incoming.Note = $"SC580 的 0% 正在确认（{state.Count}/{Sc580ConfirmationCount}）。";
            return false;
        }

        private void ScheduleSc580Confirmation()
        {
            _sc580Timer.Stop();
            _sc580NextDue = _sc580Zeros.Values.Where(state => state.Count < Sc580ConfirmationCount)
                .Select(state => state.First + state.Count * Sc580ConfirmationStepMs).DefaultIfEmpty().Min();
            if (_sc580NextDue == 0) return;
            _sc580Timer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, _sc580NextDue - Environment.TickCount64));
            _sc580Timer.Start();
        }

        private void RefreshVisible()
        {
            var wanted = Devices.Where(d => d.IsDisplayEligible).Take(DisplayDeviceLimit).ToList();
            for (int i = VisibleDevices.Count - 1; i >= 0; i--)
                if (!wanted.Contains(VisibleDevices[i])) VisibleDevices.RemoveAt(i);
            for (int i = 0; i < wanted.Count; i++)
            {
                int at = VisibleDevices.IndexOf(wanted[i]);
                if (at < 0) VisibleDevices.Insert(i, wanted[i]);
                else if (at != i) VisibleDevices.Move(at, i);
            }
            Refreshed?.Invoke(this, EventArgs.Empty);
        }

        public void Dispose()
        {
            _disposed = true;
            _timer?.Stop();
            _powerTimer.Stop();
            _sc580Timer.Stop();
            foreach (var d in Devices) d.PropertyChanged -= OnDeviceChanged;
        }
    }
}


