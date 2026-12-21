using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace MouseDock.Services.Detection;

public static partial class HidDiscovery
{
    private const string StandardBatteryProtocol = "HID Battery Strength";
    private const string StandardBatterySource = "HID 标准电量（Battery Strength）";
    private const ushort DeviceControlsPage = 0x06;
    private const ushort BatteryStrengthUsage = 0x20;
    private const ushort BatterySystemPage = 0x85, RelativeStateOfCharge = 0x64, ChargingUsage = 0x44;
    private const int FeatureReport = 2;
    private const int HidParserSuccess = 0x110000;
    private const int StandardReadTimeoutMs = 250;

    // The final union starts with Usage or UsageMin at the same offset.
    [StructLayout(LayoutKind.Explicit, Size = 72)]
    internal struct HIDP_VALUE_CAPS
    {
        [FieldOffset(0)] public ushort UsagePage;
        [FieldOffset(2)] public byte ReportId;
        [FieldOffset(3)] public byte IsAlias;
        [FieldOffset(4)] public ushort BitField;
        [FieldOffset(6)] public ushort LinkCollection;
        [FieldOffset(12)] public byte IsRange;
        [FieldOffset(18)] public ushort BitSize;
        [FieldOffset(20)] public ushort ReportCount;
        [FieldOffset(40)] public int LogicalMin;
        [FieldOffset(44)] public int LogicalMax;
        [FieldOffset(56)] public ushort UsageMin;
        [FieldOffset(58)] public ushort UsageMax;
    }

    [DllImport("hid.dll")]
    private static extern int HidP_GetSpecificValueCaps(int reportType, ushort usagePage, ushort linkCollection,
        ushort usage, [Out] HIDP_VALUE_CAPS[] valueCaps, ref ushort valueCount, IntPtr preparsed);

    [DllImport("hid.dll")]
    private static extern int HidP_GetUsageValue(int reportType, ushort usagePage, ushort linkCollection,
        ushort usage, out uint value, IntPtr preparsed, byte[] report, uint reportLength);

    // HIDP_BUTTON_CAPS 与 HIDP_VALUE_CAPS 的公共头部及 Usage 偏移相同。
    [DllImport("hid.dll")]
    private static extern int HidP_GetSpecificButtonCaps(int type, ushort page, ushort collection, ushort usage,
        [Out] HIDP_VALUE_CAPS[] buttons, ref ushort count, IntPtr preparsed);

    [DllImport("hid.dll")]
    private static extern int HidP_GetUsages(int type, ushort page, ushort collection, [Out] ushort[] usages,
        ref uint count, IntPtr preparsed, byte[] report, uint length);

    internal readonly record struct StandardPower(int Level, bool? Charging = null, bool? Present = null, bool Full = false)
    {
        public static implicit operator StandardPower(int level) => new(level);
    }

    internal readonly record struct StandardBatteryField(byte ReportId, ushort LinkCollection, ushort ReportLength,
        ushort BitSize, int LogicalMin, int LogicalMax, ushort Page = DeviceControlsPage, ushort Usage = BatteryStrengthUsage)
    {
        internal byte[] CreateRequest()
        {
            var report = new byte[ReportLength];
            report[0] = ReportId;
            return report;
        }

        internal bool MatchesReport(byte[] report) => report?.Length == ReportLength && report[0] == ReportId;

        internal int Decode(byte[] report, uint raw)
        {
            if (!MatchesReport(report)) return -1;
            long value = raw;
            if (LogicalMin < 0)
            {
                // HIDP returns the field bits without sign extension.
                long signBit = 1L << (BitSize - 1);
                if ((value & signBit) != 0) value -= signBit * 2;
            }
            if (value < LogicalMin || value > LogicalMax) return -1;

            // USB HID Usage Tables, Generic Device Controls: the logical range spans empty to full.
            long range = (long)LogicalMax - LogicalMin;
            return (int)(((value - LogicalMin) * 100 + range / 2) / range);
        }
    }

    internal readonly record struct StandardBatteryChannel(string Path, ushort Vid, ushort Pid,
        ushort Revision, ushort UsagePage, ushort Usage, StandardBatteryField Field);

    internal static StandardBatteryField? FindStandardBatteryField(ReadOnlySpan<HIDP_VALUE_CAPS> values, ushort reportLength,
        bool relativeCharge = false)
    {
        ushort page = relativeCharge ? BatterySystemPage : DeviceControlsPage;
        ushort usage = relativeCharge ? RelativeStateOfCharge : BatteryStrengthUsage;
        StandardBatteryField? field = null;
        foreach (var value in values)
        {
            if (value.UsagePage != page || (value.IsRange == 0
                ? value.UsageMin != usage
                : value.UsageMin > usage || value.UsageMax < usage))
                continue;

            if (relativeCharge && (value.LogicalMin != 0 || value.LogicalMax != 100)) return null;
            if (field != null || value.IsAlias != 0 ||
                (value.IsRange != 0 && value.UsageMin != value.UsageMax) ||
                (value.BitField & 0x07) != 0x02 || value.ReportCount != 1 ||
                value.BitSize is 0 or > 32 || reportLength < 2 ||
                value.BitSize > (reportLength - 1) * 8 || value.LogicalMax <= value.LogicalMin)
                return null;

            int magnitude = value.LogicalMin < 0 ? value.BitSize - 1 : value.BitSize;
            long limit = 1L << magnitude;
            if (value.LogicalMin < -limit || value.LogicalMax >= limit) return null;
            field = new(value.ReportId, value.LinkCollection, reportLength, value.BitSize, value.LogicalMin, value.LogicalMax, page, usage);
        }
        return field;
    }

    private static StandardBatteryField? StandardField(IntPtr preparsed, HIDP_CAPS caps, bool batterySystem = false)
    {
        if (caps.FeatureReportByteLength < 2 || caps.NumberFeatureValueCaps == 0) return null;
        var values = new HIDP_VALUE_CAPS[Math.Min(2, (int)caps.NumberFeatureValueCaps)];
        ushort count = (ushort)values.Length;
        if (batterySystem && HidP_GetSpecificValueCaps(FeatureReport, BatterySystemPage, 0, RelativeStateOfCharge,
                values, ref count, preparsed) == HidParserSuccess)
            return count == 1 ? FindStandardBatteryField(values.AsSpan(0, count), caps.FeatureReportByteLength, true) : null;
        count = (ushort)values.Length;
        if (HidP_GetSpecificValueCaps(FeatureReport, DeviceControlsPage, 0, BatteryStrengthUsage,
                values, ref count, preparsed) != HidParserSuccess || count != 1)
            return null;
        return FindStandardBatteryField(values.AsSpan(0, count), caps.FeatureReportByteLength);
    }

    private static bool StandardTopLevel(ushort page, ushort usage) =>
        page == DeviceControlsPage || UsageMap.TryKind(page, usage, out _);

    internal static bool CollectStandardBattery(bool known, ushort vid, ushort pid) =>
        !known || ValkyrieRongyuanProtocol.Find(vid, pid) is { Wired: true } || ZowiePower(vid, pid);

    private static bool ZowiePower(ushort vid, ushort pid) => ZowieProtocol.Matches(vid, pid) &&
        (ZowieProtocol.VoltageUsb(pid) || ZowieProtocol.CachedReceiver(pid) || ZowieProtocol.IsCw(pid));

    private static bool SupportsBatterySystem(ushort vid, ushort pid) => IsSuperUsb(vid, pid) || ZowiePower(vid, pid);

    private static bool IsSuperUsb(ushort vid, ushort pid) =>
        vid == ValkyrieMouseProtocol.Vid && pid == ValkyrieRongyuanProtocol.SuperUsb;

    // 充电标志只取同一 Feature 报告、同一链接集合的 Charging 动态位。
    internal static bool MatchesCharging(HIDP_VALUE_CAPS caps, StandardBatteryField field) =>
        MatchesPowerFlag(caps, field, ChargingUsage);

    internal static bool MatchesPowerFlag(HIDP_VALUE_CAPS caps, StandardBatteryField field, ushort usage) =>
        caps.UsagePage == BatterySystemPage && caps.UsageMin == usage &&
        (caps.IsRange == 0 || caps.UsageMax == usage) && caps.IsAlias == 0 &&
        (caps.BitField & 7) == 2 && caps.ReportId == field.ReportId && caps.LinkCollection == field.LinkCollection;

    private static bool? ReadPowerFlag(IntPtr prep, StandardBatteryField field, byte[] report, ushort usage = ChargingUsage)
    {
        ushort count = 2;
        var buttons = new HIDP_VALUE_CAPS[2];
        if (HidP_GetSpecificButtonCaps(FeatureReport, BatterySystemPage, field.LinkCollection, usage,
                buttons, ref count, prep) != HidParserSuccess || count != 1 || !MatchesPowerFlag(buttons[0], field, usage))
            return null;
        var usages = new ushort[32];
        uint length = (uint)usages.Length;
        return HidP_GetUsages(FeatureReport, BatterySystemPage, field.LinkCollection, usages, ref length, prep,
            report, (uint)report.Length) == HidParserSuccess && length <= usages.Length
            ? usages.AsSpan(0, (int)length).Contains(usage) : null;
    }

    internal static void QueryStandardBattery(Bucket bucket, IReadOnlyList<StandardBatteryChannel> channels,
        bool safeMode, DevicePreferences preferences, Func<StandardBatteryChannel, StandardPower> read)
    {
        if (ZowiePower(bucket.Vid, bucket.Pid))
        {
            QueryZowiePower(bucket, channels, safeMode, preferences, read);
            return;
        }
        bool confirmedValkyrieUsb = bucket.ExtraModel != null &&
            ValkyrieRongyuanProtocol.Find(bucket.Vid, bucket.Pid) is { Wired: true } vk &&
            bucket.ExtraModel == vk.Model.Name && bucket.Kind == Models.DeviceKind.Mouse;
        if (bucket.Battery >= 0 || bucket.Charging || (!confirmedValkyrieUsb &&
            (bucket.HandledBy != HandledBy.None || bucket.ExtraRoute != null ||
            DeviceRoutes.IsKnown(bucket.Vid, bucket.Pid, bucket.Product) || bucket.Counts.Count != 1)))
            return;

        var matching = channels.Where(channel =>
            channel.Vid == bucket.Vid && channel.Pid == bucket.Pid && channel.Revision == bucket.Revision &&
            InstanceScope.MatchesUsbInstance(bucket.InstanceId, channel.Path, channel.Vid, channel.Pid) &&
            (UsageMap.TryKind(channel.UsagePage, channel.Usage, out var kind) && kind == bucket.Kind ||
             channel.UsagePage == DeviceControlsPage ||
             confirmedValkyrieUsb && IsSuperUsb(bucket.Vid, bucket.Pid) && channel.UsagePage == BatterySystemPage))
            .Take(2).ToArray();
        if (matching.Length != 1) return;

        var selected = matching[0];
        bool enabled = preferences?.CanRead(bucket.InstanceId, $"hid-{bucket.Vid:X4}-{bucket.Pid:X4}",
            VendorMap.PhysicalKeyFromName(bucket.Product)) ?? true;
        StandardPower power = safeMode || !enabled ? new(-1) : read(selected);
        int level = power.Level;
        string status = !enabled ? "RecognitionDisabled" : safeMode ? "SafeMode" :
            (level is >= 0 and <= 100) ? "Read" : "NoVerifiedLevel";
        string protocol = selected.Field.Page == BatterySystemPage ? "HID Relative State of Charge" : StandardBatteryProtocol;
        BatteryReplay.Current?.AddQuery(bucket.InstanceId, selected.Path, protocol, status, null,
            status == "Read" ? level : -1);
        LastDiagnostics.Add($"{bucket.InstanceId} {protocol} {status} report={selected.Field.ReportId:X2}");
        if (status != "Read")
        {
            bucket.StandardBatteryNote = !enabled ? "用户已取消识别，未查询标准 HID 电量" :
                safeMode ? "安全模式已跳过标准 HID 电量查询" : "已发现标准 HID 电量字段，但未取得有效读数";
            return;
        }

        bucket.Battery = level;
        bucket.Charging = confirmedValkyrieUsb && IsSuperUsb(bucket.Vid, bucket.Pid) && power.Charging == true;
        bucket.ChargeFull = false;
        bucket.ReadStale = false;
        bucket.StandardBattery = true;
        bucket.BatterySource = selected.Field.Page == BatterySystemPage
            ? "HID 标准电量（Relative State of Charge）" : StandardBatterySource;
    }

    // 仅在本轮专用协议已确认并且描述符明确给出 0..100 时采用标准读数。
    // 旧接收器电压没有时间戳，不能单凭缓存解锁在线电量，须再有同报告 Battery Present。
    private static void QueryZowiePower(Bucket bucket, IReadOnlyList<StandardBatteryChannel> channels,
        bool safeMode, DevicePreferences preferences, Func<StandardBatteryChannel, StandardPower> read)
    {
        if (safeMode || bucket.StandardBattery || bucket.ExtraRoute?.Family != ZowieProtocol.Family ||
            bucket.HandledBy != HandledBy.ExtraMouse || bucket.Kind != Models.DeviceKind.Mouse ||
            string.IsNullOrEmpty(bucket.ExtraModel) || bucket.Charging || bucket.ChargeFull ||
            preferences?.CanRead(bucket.InstanceId, $"hid-{bucket.Vid:X4}-{bucket.Pid:X4}",
                VendorMap.PhysicalKeyFromName(bucket.Product)) == false) return;

        bool cw = ZowieProtocol.IsCw(bucket.Pid);
        bool wired = ZowieProtocol.IsUsb(bucket.Pid);
        if (cw ? bucket.Battery is < 0 or > 100 || bucket.ReadStale :
            wired ? bucket.Millivolts is not (> 3000 and <= 4500) || bucket.ReadStale :
            bucket.CachedCentivolts is not (> 300 and <= 450) || !bucket.ReadStale) return;

        var local = channels.Where(c => c.Vid == bucket.Vid && c.Pid == bucket.Pid &&
            c.Revision == bucket.Revision &&
            InstanceScope.MatchesUsbInstance(bucket.InstanceId, c.Path, c.Vid, c.Pid)).Take(2).ToArray();
        if (local.Length != 1) return;
        var channel = local[0];
        if (channel.UsagePage != BatterySystemPage && channel.UsagePage != DeviceControlsPage &&
            (channel.UsagePage != 1 || channel.Usage != 2)) return;
        if (channel.Field is not { LogicalMin: 0, LogicalMax: 100, BitSize: >= 7 and <= 32,
                ReportLength: >= 2 and <= 256 } ||
            (channel.Field.Page, channel.Field.Usage) is not
                ((BatterySystemPage, RelativeStateOfCharge) or (DeviceControlsPage, BatteryStrengthUsage))) return;

        StandardPower power = read(channel);
        // EC-CW 保留原生百分比。两条通道打架时也不拼接充电标志。
        bool valid = power.Level is >= 0 and <= 100 && (wired ? power.Present != false : power.Present == true) &&
            (!cw || power.Level == bucket.Battery) && (!power.Full || power.Level == 100 && power.Charging != true);
        string protocol = channel.Field.Page == BatterySystemPage ? "HID Relative State of Charge" : StandardBatteryProtocol;
        BatteryReplay.Current?.AddQuery(bucket.InstanceId, channel.Path, protocol, valid ? "Read" : "NoVerifiedLevel",
            null, valid ? power.Level : -1);
        if (!valid) return;
        bucket.Battery = power.Level;
        bucket.Charging = power.Charging == true;
        bucket.ChargeFull = power.Full;
        bucket.StandardBattery = true;
        bucket.BatterySource = protocol;
        bucket.IsBatteryEstimated = bucket.ReadStale = false;
        bucket.CachedCentivolts = null;
        bucket.ZowieChargeMode = null;
    }

    private static StandardPower ReadStandardBattery(string instance, StandardBatteryChannel channel)
    {
        var lease = HidIoLease.TryAcquire(instance);
        if (lease == null) return -1;
        StandardPower level = new(-1);
        var worker = new Thread(() =>
        {
            // A driver may outlive the scan deadline. Its worker still owns its handle and lease.
            using (lease)
            {
                try { level = ReadStandardBatteryCore(channel); }
                catch { }
            }
        }) { IsBackground = true };
        try { worker.Start(); }
        catch
        {
            lease.Dispose();
            return -1;
        }
        return worker.Join(StandardReadTimeoutMs) ? level : -1;
    }

    private static StandardPower ReadStandardBatteryCore(StandardBatteryChannel channel)
    {
        // GET_FEATURE can use a zero-access handle even for a system-owned keyboard or mouse.
        IntPtr handle = CreateFile(channel.Path, 0, FILE_SHARE_READ | FILE_SHARE_WRITE,
            IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (handle == IntPtr.Zero || handle == new IntPtr(-1)) return -1;
        try
        {
            var attr = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf<HIDD_ATTRIBUTES>() };
            if (!HidD_GetAttributes(handle, ref attr) || attr.VendorID != channel.Vid ||
                attr.ProductID != channel.Pid || attr.VersionNumber != channel.Revision ||
                !HidD_GetPreparsedData(handle, out var preparsed))
                return -1;
            try
            {
                HIDP_CAPS caps = default;
                if (HidP_GetCaps(preparsed, ref caps) != HidParserSuccess || caps.UsagePage != channel.UsagePage ||
                    caps.Usage != channel.Usage || StandardField(preparsed, caps, SupportsBatterySystem(channel.Vid, channel.Pid)) != channel.Field)
                    return -1;

                var report = channel.Field.CreateRequest();
                if (!HidD_GetFeature(handle, report, report.Length) || !channel.Field.MatchesReport(report) ||
                    HidP_GetUsageValue(FeatureReport, channel.Field.Page, channel.Field.LinkCollection,
                        channel.Field.Usage, out uint raw, preparsed, report, (uint)report.Length) != HidParserSuccess)
                    return -1;
                int level = channel.Field.Decode(report, raw);
                if (level is >= 0 and <= 100 && ZowiePower(channel.Vid, channel.Pid))
                {
                    // USB HID Battery System 0x85。所有状态必须与百分比属于同一个报告和链接集合。
                    bool? Flag(ushort usage) => ReadPowerFlag(preparsed, channel.Field, report, usage);
                    bool? charging = Flag(ChargingUsage);
                    bool full = Flag(0x46) == true;
                    if (charging == true && (full || Flag(0x45) == true) || full && level != 100) return -1;
                    return new StandardPower(level, charging, Flag(0xD1), full);
                }
                return new StandardPower(level, level >= 0 && IsSuperUsb(channel.Vid, channel.Pid)
                    ? ReadPowerFlag(preparsed, channel.Field, report) : null);
            }
            finally { HidD_FreePreparsedData(preparsed); }
        }
        finally { CloseHandle(handle); }
    }
}
