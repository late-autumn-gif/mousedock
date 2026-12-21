using System.IO;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Services.Detection;
using static MouseDock.Services.Detection.ZowieProtocol;
using Channel = MouseDock.Services.Detection.HidDiscovery.VendorCollectionInfo;
using Reading = MouseDock.Services.Detection.ReferenceBatteryProtocol.Reading;

internal static class ZowieRegression
{
    // 公开的 U2-DW 完整帧、EC2-DW 及 U2-EW 回包前缀。CW 是按公开字段制作的模拟样本。
    private static byte[] Frame(string hex) => Convert.FromHexString(hex.PadRight(32, '0'));
    private static byte[] Voltage(int cv) => Frame($"09{cv:X4}00C8");
    private static byte[] CwReply(int level) => Convert.FromHexString($"810E{level:X2}EC".PadRight(128, '0'));
    private static byte[][] DwReplies(int cv = 386, string version = "2526") =>
        [Frame("09851100C8"), Frame("09" + version + "C8"), Voltage(cv), Frame("09" + version + "C8")];
    private static byte[][] Wired(ushort pid, byte state)
    {
        var version = Frame(pid == U2Usb ? "09251100C8" : "09252600C8");
        return [version, Frame($"09018D{state:X2}C8"), version];
    }
    private static byte[][] EwReplies(int level = 57, int charging = 0) =>
        [Frame("0901C8"), Frame("0922C8"), Frame($"090185{level:X2}{charging:X2}C802"), Frame("0901C8"), Frame("0922C8")];

    private static byte[][] EwCable(int level = 57, int charging = 0) =>
        [EwReplies(level, charging)[2], EwReplies(level, charging)[2]];
    private static byte[][] U2Cache() => [Frame("09802701C8"), Voltage(397)];
    // 二十一份固件用相同的合成配置运行 07 读取处理程序，得到下面的 USB 响应布局。
    private static byte[] Settings(int stage) => Frame($"09FF{stage:X2}02020000000E060E06C8");
    private static byte[][] WithDpi(ushort pid, int stage) => pid switch
    {
        EwUsb => [.. EwCable(), Frame($"09{32 + stage:X2}060EC8")],
        0x8020 or 0x8021 => [.. EwReplies(), Frame($"09{32 + stage:X2}060EC8"), Frame("0901C8"), Frame("0922C8")],
        _ => [.. Wired(pid, 2), Settings(stage)]
    };

    private sealed class Wire(ushort pid, byte[][] replies) : ReferenceBatteryProtocol.ILink
    {
        internal readonly List<byte> Commands = [];
        internal int DelayMs;
        private byte[]? pending;
        public long Now { get; private set; }
        public byte[]? Read(int timeout)
        {
            var raw = pending;
            pending = null;
            Now += raw == null ? timeout : DelayMs;
            return raw;
        }
        public bool Write(byte[] packet, int timeout)
        {
            if (!Rules(pid, IsCw(pid)).OutputAllowed!(packet)) throw new Exception("Unexpected output");
            pending = replies.ElementAtOrDefault(Commands.Count);
            Commands.Add(packet[2]);
            return true;
        }
        public byte[] GetFeature(byte id, int length) => throw new NotSupportedException();
        public bool SetFeature(byte[] packet) => throw new NotSupportedException();
        public void Delay(int ms) => throw new NotSupportedException();
    }

    internal static int Run()
    {
        int count = 0;
        void Check(bool ok, string why) { count++; if (!ok) throw new Exception("ZOWIE " + why); }
        Reading Read(ushort pid, byte[][] replies, BatteryReplay.Trace? evidence = null)
        {
            var link = new Wire(pid, replies);
            return Exchange(pid, link, link, evidence);
        }
        void Reject(ushort pid, byte[][] frames, string why)
        {
            var invalid = Read(pid, frames);
            Check(invalid is { Level: -1, Model: null, CachedCentivolts: null, ChargingKnown: false }, why);
        }
        foreach (ushort pid in new ushort[] { Dw, Cw, CwUsb, FkUsb, S2Usb, ZaUsb, EcUsb, U2Usb, U2DwUsb, 0x8020, 0x8021, EwUsb, U2Receiver })
        {
            Check(DeviceRoutes.IsKnown(Vid, pid, "") && DeviceRoutes.Find(Vid, pid, "") is { Reader: Reader, Kind: DeviceKind.Other },
                "receiver not a mouse until its reply");
            Check(!Matches(0x0C45, pid) && !Matches(Vid, 0x8023) && !Matches(Vid, 0x8027), "unsupported transport");
            var trace = new BatteryReplay.Trace();
            byte[][] frames = pid switch { Dw => DwReplies(), U2Receiver => U2Cache(), EwUsb => EwCable(), Cw or CwUsb => [CwReply(10), CwReply(10)], _ when VoltageUsb(pid) => Wired(pid, 2), _ => EwReplies() };
            var wire = new Wire(pid, frames);
            var result = Exchange(pid, wire, wire, trace);
            byte[] order = pid switch
            {
                Dw => [0x40, 0x25, 0x15, 0x25], U2Receiver => [0x40, 0x15], Cw or CwUsb => [3, 3],
                EwUsb => [0x15, 0x15, 0x35], _ when VoltageUsb(pid) => [0x40, 0x15, 0x40, 0x07],
                _ => [0x55, 0x53, 0x15, 0x55, 0x53, 0x35]
            };
            Check(wire.Commands.SequenceEqual(order), "strict request order");
            var allow = Rules(pid, IsCw(pid)).OutputAllowed!;
            byte[] wrong = Request(pid, order[0]);
            wrong[^1] = 1;
            Check(!allow(wrong), "nonzero request tail");
            wrong[^1] = 0;
            wrong[2] = 0xFF;
            Check(!allow(wrong) && !allow([]), "unsupported command and truncated output");
            Check(HidDiscovery.TryDeviceKind(Vid, pid, 1, 2, out var initial) && initial == DeviceKind.Other,
                "normal HID collection cannot reveal a receiver on its own");
            Check(IsCw(pid) ? Request(pid, 3).SequenceEqual(Convert.FromHexString("00A503".PadRight(130, '0'))) :
                Request(pid, 0x15).SequenceEqual(Frame("08B415")), "request bytes");
            var metadata = new ExpansionHidMetadata
            {
                InputIds = [IsCw(pid) ? (byte)0 : (byte)9],
                OutputIds = [IsCw(pid) ? (byte)0 : (byte)8]
            };
            Rules(pid, true).Validate(new(), metadata);
            if (!IsCw(pid)) Rules(pid, false).Validate(new(), metadata);
            metadata.InputIds.Add(7);
            bool rejected = false;
            try { Rules(pid, true).Validate(new(), metadata); } catch (InvalidDataException) { rejected = true; }
            Check(rejected, "unexpected descriptor report");
            var physical = new HidDiscovery.Bucket { Vid = Vid, Pid = pid, InstanceId = "test", Product = "ZOWIE" };
            var bucketsForPid = new Dictionary<string, HidDiscovery.Bucket> { { "test", physical } };
            InstanceScope.BeginScan();
            string key = InstanceScope.Register("test-path", [($@"USB\VID_04A5&PID_{pid:X4}\TEST", "usbccgp")]);
            physical.InstanceId = key;
            void Discover(Reading sample) => HidDiscovery.QueryExtraDevices(bucketsForPid,
                [new() { Vid = Vid, Pid = pid, Path = "test-path" }], false, null, (_, _, _, _, _, _) => sample);
            Discover(result);
            var detected = physical.ToDevice();
            string identity = pid switch
            {
                U2Usb => "ZOWIE U2", S2Usb => "ZOWIE S2-DW", U2DwUsb => "ZOWIE U2-DW",
                0x8020 or 0x8021 or EwUsb => EwModel, _ => ""
            };
            Check(detected is { Kind: DeviceKind.Mouse } && detected.PeripheralConfirmed == (pid != U2Receiver) &&
                detected.ReceiverDiscovered == !IsUsb(pid) && detected.Transport == (IsUsb(pid) ? "USB" : "2.4G") &&
                detected.Level == result.Level && detected.ConfirmedModel == identity, $"physical identity {pid:X4}");
            var displayed = new AutoDetectSource().UpdateFromDetection([detected!]).Single();
            Check(displayed.IsZowieMouse && displayed.Millivolts == result.Millivolts &&
                displayed.ZowieChargeMode == (VoltageUsb(pid) ? true : (bool?)null) &&
                (!VoltageUsb(pid) || displayed is { LevelText: "3.97V", HasLevel: false, Charging: false, IsStale: false }),
                $"UI source {pid:X4} {displayed.Name} {displayed.LevelText}");
            // 合成一对相同 VID/PID 的独立接收器，模拟 RAWINPUT 的鼠标类路径。
            const string hid = "#{4d1e55b2-f16f-11cf-88cb-001111000030}";
            const string raw = "#{378DE44C-56EF-11D1-BC8C-00A0C91405DD}";
            string prefix = $@"HID#VID_04A5&PID_{pid:X4}&MI_00&COL01#";
            string pointer = @"\\?\" + prefix + "local" + hid;
            string rawPointer = @"\??\" + prefix.ToLowerInvariant() + "LOCAL" + raw;
            string other = @"\\?\" + prefix + "other" + hid;
            InstanceScope.Register(pointer, [($@"USB\VID_04A5&PID_{pid:X4}\TEST", "usbccgp")]);
            InstanceScope.Register(other, [($@"USB\VID_04A5&PID_{pid:X4}\OTHER", "usbccgp")]);
            var primary = new Channel { Vid = Vid, Pid = pid, Path = pointer, UsagePage = 1, Usage = 2, Input = 8 };
            var foreign = new Channel { Vid = Vid, Pid = pid, Path = other, UsagePage = 1, Usage = 2, Input = 8 };
            Check(MouseKey(key, pid, [primary, foreign]) is string expectedKey &&
                expectedKey == MousePathKey(rawPointer) && expectedKey != MousePathKey(other) &&
                expectedKey != MousePathKey(rawPointer.Replace("col01", "col02")) &&
                MousePathKey(pointer.Replace(hid, "")) == null && MouseKey(key, pid, [foreign]) == null &&
                MouseKey(key, pid, [primary, primary]) == null, "DPI capture bound to unique mouse collection");
            HidDiscovery.QueryExtraDevices(bucketsForPid, [primary, foreign], false, null, (_, _, _, _, _, _) => result);
            var manual = new AutoDetectSource().UpdateFromDetection([physical.ToDevice()]).Single();
            Check(manual.CanMeasureZowieDpi && manual.ZowieMouseKey == MousePathKey(rawPointer) &&
                manual.Dpi < 0 && !manual.CanChangeDpi && !manual.ShowZowieDpi, "measurement independent of device DPI");
            manual.RecognitionEnabled = false;
            Check(!manual.CanMeasureZowieDpi, "disable stops measurement");
            manual.RecognitionEnabled = true;
            manual.Dpi = 800;
            Check(!manual.CanMeasureZowieDpi, "prefer firmware");
            manual.Dpi = -1;
            manual.Connected = false;
            Check(!manual.CanMeasureZowieDpi, "disconnect stops measurement");
            Check(!System.Text.Json.JsonSerializer.Serialize(physical.ToDevice()).Contains(manual.ZowieMouseKey!),
                "collection fingerprint remains local");
            if (VoltageUsb(pid) || CachedReceiver(pid) || IsCw(pid))
            {
                var field = new HidDiscovery.StandardBatteryField(5, 1, 8, 8, 0, 100, 0x85, 0x64);
                var feature = new HidDiscovery.StandardBatteryChannel(pointer, Vid, pid, 0, 1, 2, field);
                Check(HidDiscovery.CollectStandardBattery(true, Vid, pid), "descriptor eligible");
                int callsStandard = 0;
                HidDiscovery.StandardPower Standard(HidDiscovery.StandardBatteryChannel channel)
                {
                    callsStandard++;
                    return new(10, true, true);
                }
                HidDiscovery.QueryStandardBattery(physical, [feature], true, null, Standard);
                HidDiscovery.QueryStandardBattery(physical, [feature, feature], false, null, Standard);
                HidDiscovery.QueryStandardBattery(physical, [feature with { Path = other }], false, null, Standard);
                HidDiscovery.QueryStandardBattery(physical, [feature with { Revision = 1 }], false, null, Standard);
                HidDiscovery.QueryStandardBattery(physical, [feature with { Usage = 6 }], false, null, Standard);
                HidDiscovery.QueryStandardBattery(physical, [feature with { Field = field with { LogicalMax = 255 } }], false, null, Standard);
                HidDiscovery.QueryStandardBattery(physical, [feature], false,
                    new DevicePreferences(new AppSettings { DisabledRecognitionDeviceIds = [key] }), Standard);
                Check(callsStandard == 0 && !physical.StandardBattery, "no unsafe or ambiguous standard reads");
                foreach (var invalidPower in new HidDiscovery.StandardPower[] {
                    new(101, true, true), new(10, true, false), new(-1, null, true), new(10, false, true, true),
                    new(100, true, true, true) })
                {
                    HidDiscovery.QueryStandardBattery(physical, [feature], false, null, _ => invalidPower);
                    Check(!physical.StandardBattery && physical.Battery == result.Level && !physical.Charging &&
                        physical.CachedCentivolts == result.CachedCentivolts, "bad power cannot upgrade voltage");
                }
                if (!IsUsb(pid))
                {
                    HidDiscovery.QueryStandardBattery(physical, [feature], false, null, _ => new(10, true));
                    Check(!physical.StandardBattery, "no wireless state without battery presence");
                }
                if (IsCw(pid))
                {
                    HidDiscovery.QueryStandardBattery(physical, [feature], false, null, _ => new(11, true, true));
                    Check(!physical.StandardBattery && physical.Battery == 10, "CW conflicting levels");
                }
                foreach (int percent in IsCw(pid) ? new[] { 10 } : new[] { 0, 10, 99, 100 })
                foreach (bool charge in new[] { true, false })
                {
                    Discover(result);
                    HidDiscovery.QueryStandardBattery(physical, [feature], false, null, _ =>
                        new(percent, charge, true, percent == 100 && !charge));
                    var overlay = new AutoDetectSource().UpdateFromDetection([physical.ToDevice()]).Single();
                    Check(overlay.LevelText == $"{percent}%" && !overlay.IsStale && overlay.IsChargingActive == charge &&
                        overlay.IsFullActive == (percent == 100 && !charge) && overlay.CachedCentivolts == null &&
                        overlay.ZowieChargeMode == null && !overlay.IsBatteryEstimated &&
                        (!charge || overlay.StatusText.Contains("充电中")), $"standard power {pid:X4} {percent} {charge}");
                }
                Discover(result);
                Check(!physical.StandardBattery && !physical.Charging && physical.Battery == result.Level,
                    "next poll without field restores native evidence only");
            }
            else Check(!HidDiscovery.CollectStandardBattery(true, Vid, pid), "EW retains native battery and charge");
            if (VoltageUsb(pid) || pid is EwUsb or 0x8020 or 0x8021)
            {
                int[] values = [400, 800, 1000, 1200, 1600, 3200, 1550];
                for (int i = 0; i < values.Length; i++)
                {
                    var dpiTrace = new BatteryReplay.Trace();
                    var sample = Read(pid, WithDpi(pid, i), dpiTrace);
                    Check(sample.DpiValue == values[i] && sample.Dpi == null && sample.Level == result.Level,
                        $"read-only stage {pid:X4}/{i}");
                    Check(!dpiTrace.Snapshot().Any(s => s.Sequence is 7 or 0x35), "exclude settings from raw trace");
                    Discover(sample);
                    var item = physical.ToDevice();
                    if (i == 4)
                    {
                        var scanDpi = new BatteryReplay.Scan();
                        scanDpi.AddCollection(key, "test-path", Vid, pid, "ZOWIE", 0xFF04, 0, 16, 0, 0, false);
                        scanDpi.Detected.Add(item);
                        Check(scanDpi.Finish([key]).DpiObservations.Single() is
                            { Current: 1600, Writable: false, Protocol: "Zowie", Slots.Length: 0 }, "read-only diagnostic");
                    }
                    var mouse = new AutoDetectSource().UpdateFromDetection([item]).Single();
                    Check(mouse.ShowZowieDpi && mouse.DpiLabel == $"{values[i]} DPI" && !mouse.CanChangeDpi, "DPI display");
                }
                if (VoltageUsb(pid))
                {
                    var xyFrames = WithDpi(pid, 6);
                    xyFrames[^1] = Frame("09FF06020200000040062003C8");
                    var axes = Read(pid, xyFrames);
                    Discover(axes);
                    var xyDevice = physical.ToDevice();
                    var xyMouse = new AutoDetectSource().UpdateFromDetection([xyDevice]).Single();
                    Check(xyMouse is { Dpi: 1600, DpiLabel: "X 1600 / Y 800 DPI", CanChangeDpi: false,
                        ShowZowieDpi: true, ZowieChargeMode: true, Millivolts: 3970 }, "independent XY read-only values");
                    var xyReport = new BatteryReplay.Scan();
                    xyReport.AddCollection(key, "test-path", Vid, pid, "ZOWIE", 0xFF04, 0, 16, 0, 0, false);
                    xyReport.Detected.Add(xyDevice);
                    Check(xyReport.Finish([key]).DpiObservations.Single() is
                        { Current: 1600, CurrentY: 800, Slots.Length: 0, Writable: false, Protocol: "Zowie" }, "XY snapshot");
                    foreach (string axesHex in new[] { "00002003", "40060000", "41062003", "40062103", "4006FFFF", "FFFF2003" })
                    {
                        xyFrames[^1] = Frame($"09FF060202000000{axesHex}C8");
                        Check(Read(pid, xyFrames) is { Dpi: null, DpiValue: -1, Millivolts: 3970 }, "invalid X or Y keeps voltage");
                    }
                }
                if (!VoltageUsb(pid))
                {
                    var chargingDpi = WithDpi(pid, 1);
                    if (pid == EwUsb) chargingDpi[0][4] = chargingDpi[1][4] = 1;
                    else chargingDpi[2][4] = 1;
                    Discover(Read(pid, chargingDpi));
                    var chargingMouse = new AutoDetectSource().UpdateFromDetection([physical.ToDevice()]).Single();
                    Check(chargingMouse is { LevelText: "57%", IsChargingActive: true, Dpi: 800, ShowZowieDpi: true },
                        "EW charge, percentage and DPI reach UI together");
                }
                Discover(result);
                Check(physical.ToDevice().Dpi == -1, "DPI timeout clears last stage while keeping battery");
            }
            if (pid == U2Receiver)
                Check(displayed.IsStale && displayed.LevelText == "3.97V" && !displayed.PeripheralConfirmed &&
                    !displayed.HasLevel && !displayed.Charging, "original U2 cached voltage only");
            Discover(Reading.Failed("offline"));
            Check(physical.ToDevice() == null, "failed receiver cannot survive a successful scan");
            Check(pid switch
            {
                U2Receiver => result is { Level: -1, ChargingKnown: false, CachedCentivolts: 397 },
                Dw => result is { Level: -1, ChargingKnown: false, CachedCentivolts: 386 },
                Cw or CwUsb => result is { Level: 10, ChargingKnown: false, Millivolts: 3713 },
                _ when VoltageUsb(pid) => result is { Level: -1, ChargingKnown: false, Millivolts: 3970 },
                _ => result is { Level: 57, ChargingKnown: true, Charging: false, Model: EwModel }
            }, "captured fields");
            BatteryReplay.Collection Endpoint(int n, ushort page, int input, int output, string ids) =>
                new("r", n, Vid, pid, "ZOWIE", page, VoltageUsb(pid) || pid == U2Receiver ? (ushort)0 : (ushort)1, input, output, 0, false, false, ReportIds: ids);
            BatteryReplay.Collection[] endpoints = IsCw(pid) ? [Endpoint(1, 255, 65, 65, "IN[00] OUT[00] FEATURE[]")] :
                [Endpoint(1, 0xFF03, 0, 16, "IN[] OUT[08] FEATURE[]"), Endpoint(2, 0xFF04, 16, 0, "IN[09] OUT[] FEATURE[]")];
            var query = new BatteryReplay.Query("r", null, Reader, result.Status.ToString(), result.Model, 99, trace.Snapshot());
            BatteryReplay.Result Replay(BatteryReplay.Sample[] samples) => BatteryReplay.Replay(query with { Samples = samples }, endpoints);
            var replay = Replay(query.Samples);
            if (pid == EwUsb)
            {
                foreach (int flag in new[] { 0, 1 })
                foreach (int delta in new[] { -1, 0, 1 })
                {
                    var proof = new BatteryReplay.Trace();
                    var stable = Read(pid, [EwCable(57 + delta, 1 - flag)[0], .. EwCable(57, flag), Frame("0924060EC8")], proof);
                    var decoded = BatteryReplay.Replay(query with { Status = stable.Status.ToString(), Samples = proof.Snapshot() }, endpoints);
                    Check(stable.Level == 57 && stable.Charging == (flag == 1) && stable.DpiValue == 1600 &&
                        decoded.Percent == 57 && decoded.Charging == (flag == 1), "charge transition live and replay");
                    Reject(pid, [EwCable(57, 1 - flag)[0], EwCable(57, flag)[0], EwCable(57, 1 - flag)[0]], "flag oscillation");
                }
            }
            if (pid == Dw)
            {
                var exact = endpoints.Select(e => e with { Usage = 0 }).ToArray();
                foreach (string version in new[] { "2511", "2519", "2523", "2524", "2526" })
                foreach (string receiver in new[] { "8507", "8511" })
                foreach (string report in new[] { "092800C8", "090000C8", "092801C8", "092800C801", "082800C8", "092800E6", "" })
                {
                    var samples = new BatteryReplay.Trace();
                    var packets = DwReplies(385, version);
                    packets[0] = Frame($"09{receiver}00C8");
                    var link = new Wire(Dw, report.Length == 0 ? packets : [.. packets, Frame(report)]);
                    var read = Exchange(Dw, link, link, samples, standardPair: true);
                    bool observed = report == "092800C8";
                    Check(read.ZowieReceivedPackets == observed && read.CachedCentivolts == 385 &&
                        !read.ChargingKnown && read.Level == -1 && link.Now <= 85 &&
                        link.Commands.SequenceEqual(new byte[] { 0x40, 0x25, 0x15, 0x25, 0x24 }), "radio evidence is optional and bounded");
                    var captured = query with { Samples = samples.Snapshot() };
                    var replayStats = BatteryReplay.Replay(captured, exact);
                    Check(replayStats is { Percent: null, Charging: null, BatteryBand: "3.85V" } &&
                        replayStats.ZowieReceivedPackets == (observed ? true : (bool?)null), "radio statistics replay keeps cache");
                    if (!observed) continue;
                    Check(BatteryReplay.Replay(captured, endpoints).ValueKind == "unavailable", "statistics require exact collections");
                    var delayedStats = captured.Samples.ToArray();
                    delayedStats[^1] = delayedStats[^1] with { At = delayedStats[^2].At!.Value.AddMilliseconds(81) };
                    Check(BatteryReplay.Replay(captured with { Samples = delayedStats }, exact).ValueKind == "unavailable",
                        "statistics have independent deadline");
                    Discover(read);
                    var recent = new AutoDetectSource().UpdateFromDetection([physical.ToDevice()]).Single();
                    Check(recent.IsStale && recent.StatusText.Contains("有收包记录") && !recent.HasLevel &&
                        !recent.IsChargingActive && recent.Dpi == -1, "packet activity is not a live battery");
                }
                var unknownReceiver = new Wire(Dw, [Frame("09850900C8")]);
                Check(Exchange(Dw, unknownReceiver, unknownReceiver, null, true).Model == null && unknownReceiver.Commands.Count == 1,
                    "no statistics on unsupported receiver");
                Check(!Rules(U2Receiver, false).OutputAllowed!(Frame("08B424")) &&
                    !Rules(EcUsb, false).OutputAllowed!(Frame("08B424")), "only 800A supports statistics");
            }
            Check(pid switch
            {
                U2Receiver => replay is { Percent: null, Charging: null, BatteryBand: "3.97V" },
                Dw => replay is { Percent: null, Charging: null, BatteryBand: "3.86V" },
                Cw or CwUsb => replay is { Percent: 10, Charging: null, Millivolts: 3713 },
                _ when VoltageUsb(pid) => replay is { Percent: null, Charging: null, Millivolts: 3970, ValueKind: "usb-voltage", ZowieChargeMode: true },
                _ => replay is { Percent: 57, Charging: false, Millivolts: 3890 }
            }, "redacted replay ignores summary");
            Check(BatteryReplay.Replay(query with { Interface = 99 }, endpoints).ValueKind == "unavailable" &&
                BatteryReplay.Replay(query, [.. endpoints, endpoints[0] with { Vid = 1 }]).ValueKind == "unavailable",
                "foreign interface or vendor");
            // DPI 的独立失败诊断可能排在电池帧之后，截断必须针对最后一条电池响应。
            var batterySamples = query.Samples.Where(s => s.Stage.StartsWith("zowie-", StringComparison.Ordinal)).ToArray();
            Check(Replay(batterySamples[..^1]).ValueKind == "unavailable" &&
                BatteryReplay.Replay(query, [.. endpoints, endpoints[0]]).ValueKind == "unavailable" &&
                BatteryReplay.Replay(query, [endpoints[0] with { Receiver = "other" }, .. endpoints.Skip(1)]).ValueKind == "unavailable",
                "incomplete or ambiguous capture");
            var damaged = batterySamples.ToArray();
            damaged[^1] = damaged[^1] with { Hex = new string('0', damaged[^1].Length * 2) };
            Check(Replay(damaged).ValueKind == "unavailable", "damaged response");
            damaged[^1] = batterySamples[^1] with { At = batterySamples[0].At!.Value.AddSeconds(3) };
            Check(Replay(damaged).ValueKind == "unavailable", "late capture");
            for (int i = 0; i < frames.Length; i++)
            {
                var copy = frames.ToArray();
                copy[i] = copy[i][..^1];
                Reject(pid, copy, "truncated report");
                Reject(pid, frames[..i], "timeout");
            }
            var late = new Wire(pid, frames) { DelayMs = 1100 };
            Check(Exchange(pid, late, late, null).Model == null, "time budget");
        }

        for (int level = 0; level <= 100; level++)
        {
            foreach (int charge in new[] { 0, 1 })
            {
                var ew = Read(0x8020, EwReplies(level, charge));
                Check(Read(EwUsb, EwCable(level, charge)) is { ChargingKnown: true } cable &&
                    cable.Level == level && cable.Charging == (charge == 1) && cable.Status == ew.Status, "EW cable SOC and charge");
                Check(Read(0x8021, EwReplies(level, charge)) == ew, "EW second receiver");
                Check(ew.Level == level && ew.Charging == (charge == 1), "EW level and independent charge");
            }
            Check(Read(CwUsb, [CwReply(level), CwReply(level)]).Level == level, "CW USB percentage");
            Check(Read(Cw, [CwReply(level), CwReply(level)]).Level == level, "CW native percentage");
        }
        foreach (ushort pid in new ushort[] { FkUsb, S2Usb, ZaUsb, EcUsb, U2Usb, U2DwUsb })
        {
            for (byte state = 0; state <= 2; state++)
            {
                var power = Read(pid, Wired(pid, state));
                Check(power is { ChargingKnown: false, Charging: false, Millivolts: 3970, Level: -1 } &&
                    power.ZowieChargeMode == (state != 0), "power mode separate from charge/full and percent");
            }
            Check(Request(pid, 7).SequenceEqual(Convert.FromHexString("08B40700000000000000000000000044")) &&
                !Rules(pid, false).OutputAllowed!(Frame("08B407")) && !Rules(pid, false).OutputAllowed!(Frame("08B406")),
                "Only the exact read request is allowed");
            foreach (int i in new[] { 0, 1, 2, 5, 8, 12, 15 })
            {
                var settings = Settings(6);
                settings[i] ^= 0x80;
                Check(Read(pid, [.. Wired(pid, 1), settings]) is { DpiValue: -1, Millivolts: 3970 },
                    "Bad stage, padding or out-of-range axes never replace voltage");
            }
            foreach (string version in new[] { "2519", "2523", "2524" })
            {
                var older = Frame($"09{version}00C8");
                if (pid == U2Usb)
                    Reject(pid, [older, Voltage(397), older], "DW firmware is not original U2");
                else
                {
                    int[] stages = [400, 800, 1000, 1200, 1600, 3200, 1550];
                    for (int stage = 0; stage < stages.Length; stage++)
                    {
                        var read = Read(pid, [older, Wired(pid, 1)[1], older, Settings(stage)]);
                        Check(read is { Level: -1, ChargingKnown: false, Millivolts: 3970, ZowieChargeMode: true } &&
                            read.DpiValue == stages[stage], "DW charge mode, voltage and DPI");
                    }
                    var swapped = new Wire(pid, [older, Voltage(397), Wired(pid, 0)[0], Settings(0)]);
                    Check(Exchange(pid, swapped, swapped, null).Model == null && swapped.Commands.Count == 3,
                        "known but changed firmware must stop before DPI");
                    Reject(pid, [Wired(pid, 0)[0], Voltage(397), older], "reverse firmware change");
                }
            }
            Reject(pid, Wired(pid, 3), "unknown status");
            Reject(pid, Wired(pid == U2Usb ? EcUsb : U2Usb, 0), "wrong firmware");
            foreach (string hex in new[] { "09012C00C8", "0901F400C8", "0901C300C8", "09018D01C801", "09018D0100", "08018D00C8" })
            {
                var bad = Wired(pid, 0);
                bad[1] = Frame(hex);
                Reject(pid, bad, "malformed wired voltage");
            }
            Check(Input(pid, 0xFF04, 0, 16, 0) && !Input(pid, 0xFF04, 1, 16, 0) &&
                Output(pid, 0xFF03, 0, 0, 16) && !Output(pid, 0xFF03, 0, 16, 16), "wired descriptor");
            var changed = Wired(pid, 0);
            changed[2] = Frame("09851100C8");
            Reject(pid, changed, "device changed");
            Check(!Rules(pid, false).OutputAllowed!(Frame("08B425")), "receiver command forbidden on mouse");
        }
        Check(Read(CwUsb, [CwReply(99), CwReply(100), CwReply(100)]) is { Level: 100, ChargingKnown: false },
            "USB charge boundary requires confirmation");
        Reject(CwUsb, [CwReply(35), CwReply(37), CwReply(37)], "large change");
        Reject(CwUsb, [CwReply(35), CwReply(36), CwReply(35)], "oscillating boundary");
        var collision = EwReplies();
        collision[3] = Frame("0901C83901C8");
        Reject(0x8020, collision, "battery report cannot prove online");
        var charging = EwReplies(57, 1);
        charging[2] = Frame("0901943901C802");
        Check(Read(0x8020, charging) is { Level: 57, Charging: true, Millivolts: 4040 }, "EW charging sample");
        Reject(Cw, [CwReply(35), CwReply(36)], "CW inconsistent");
        Reject(Cw, [CwReply(101)], "CW out of range");
        var cw = CwReply(0); cw[0] = cw[1] = 0; Reject(Cw, [cw, cw], "CW disconnected");
        cw = CwReply(4); cw[3] = 0; Reject(Cw, [cw, cw], "CW marker");
        var mismatch = U2Cache();
        mismatch[0][3] = 0;
        var stopped = new Wire(U2Receiver, mismatch);
        Check(Exchange(U2Receiver, stopped, stopped, null).Model == null && stopped.Commands.Count == 1,
            "Wrong receiver signature suppresses B415");
        Reject(U2Receiver, [U2Cache()[0], Voltage(300)], "saturated cache");
        Check(!Rules(U2Receiver, false).OutputAllowed!(Frame("08B425")) &&
            !Rules(Dw, false).OutputAllowed!(Request(EcUsb, 7)), "no cross-family queries");
        Reject(EwUsb, [EwCable(0)[0], EwCable(1)[0]], "unstable USB percentage");
        Reject(EwUsb, [EwCable(80, 1)[0], EwCable(80)[0]], "unstable USB charge");
        foreach (var (start, end, charge) in new[] { (100, 99, 0), (1, 0, 0), (99, 100, 1), (0, 1, 1) })
        {
            var transition = Read(EwUsb, [EwCable(start, charge)[0], .. EwCable(end, charge), Frame("0924060EC8")]);
            Check(transition.Level == end && transition.Charging == (charge == 1) && transition.DpiValue == 1600,
                "USB stable 1% transition keeps DPI and charge");
        }
        Reject(EwUsb, [EwCable(99)[0], EwCable(98)[0], EwCable(99)[0]], "unstable third frame");
        Reject(EwUsb, [EwCable(99)[0], EwCable(98)[0], EwCable(98, 1)[0]], "third charge change");
        Reject(EwUsb, [EwCable(96)[0], .. EwCable(98)], "large USB jump");
        Reject(EwUsb, EwCable(101), "invalid USB level");
        Reject(EwUsb, EwCable(30, 2), "invalid USB flag");
        foreach (string hex in new[] { "09270000C8", "09260063C8", "0926A411C8", "09240000E6", "08240000C8" })
            Check(Read(EwUsb, [.. EwCable(75, 1), Frame(hex)]) is { Level: 75, Charging: true, DpiValue: -1 },
                "invalid DPI must not suppress charging level");
        Check(Read(EwUsb, [.. EwCable(), Frame("0926A410C8")]).DpiValue == 42000 &&
            Read(EwUsb, [.. EwCable(), Frame("09260064C8")]).DpiValue == 100, "custom DPI boundaries");
        Check(!Rules(EwUsb, false).OutputAllowed!(Frame("08B434")) &&
            !Rules(EwUsb, false).OutputAllowed!(Frame("08B455")), "no settings writes or receiver commands");
        var slow = new Wire(EwUsb, WithDpi(EwUsb, 5)) { DelayMs = 370 };
        Check(Exchange(EwUsb, slow, slow, null) is { Level: 57, DpiValue: -1 }, "DPI time limit independent of power");
        var failedFirmware = new Wire(EcUsb, [Frame("09252500C8"), .. Wired(EcUsb, 2), Settings(1)]);
        Check(Exchange(EcUsb, failedFirmware, failedFirmware, null).Model == null && failedFirmware.Commands.Count == 1,
            "unsupported firmware stops before the new command");
        var rebound = WithDpi(0x8020, 3);
        rebound[^1][1] = 0x23;
        Reject(0x8020, rebound, "paired to different mouse during DPI read");
        var offline = WithDpi(0x8021, 2);
        offline[^2][1] = 0;
        Reject(0x8021, offline, "went offline after DPI");
        Check(Read(0x8020, rebound[..^1]) is { Level: 57, DpiValue: -1 }, "DPI timeout alone preserves battery");
        var delayed = EwReplies();
        delayed[1] = Frame("0922C800C8");
        Reject(0x8020, delayed, "delayed DPI cannot confirm pairing");
        Reject(0x8020, EwReplies(101), "invalid EW percentage");
        Reject(0x8020, EwReplies(80, 2), "invalid EW charging");
        foreach (int i in new[] { 0, 1, 3, 4 })
        {
            var ew = EwReplies();
            ew[i][1] = (byte)(i is 0 or 3 ? 0 : 0x23);
            Reject(0x8020, ew, "EW changed pairing or disconnected");
        }
        foreach (int cv in new[] { 0, 300, 451, 500, 8507 }) Reject(Dw, DwReplies(cv), "invalid DW voltage");
        var dw = DwReplies(); dw[3] = Frame("090000C8"); Reject(Dw, dw, "cached after power off");
        dw = DwReplies(); dw[3] = Frame("092524C8"); Reject(Dw, dw, "changed mouse version");
        dw = DwReplies(); dw[2][15] = 1; Reject(Dw, dw, "DW bad padding");
        dw = DwReplies(); dw[0] = Frame("09850700C8");
        Check(Read(Dw, dw).CachedCentivolts == 386, "8507 compatible receiver");

        InstanceScope.BeginScan();
        string cwId = InstanceScope.Register("cw", [(@"USB\VID_04A5&PID_8006\CW", "usbccgp")]);
        using (InstanceScope.Enter(cwId))
        {
            var channel = new Channel { Vid = Vid, Pid = Cw, Path = "cw", UsagePage = 0x00FF, Usage = 1, Input = 65, Output = 65 };
            Check(Channels(Vid, Cw, [channel]) is { Input.Path: "cw", Output.Path: "cw" }, "CW bidirectional collection");
            channel.Usage = 2;
            Check(Channels(Vid, Cw, [channel]) == null, "CW wrong usage");
            channel.Usage = 1;
            channel.UsagePage = 0xFF00;
            Check(Channels(Vid, Cw, [channel]) == null, "CW auxiliary collection");
        }
        string Register(string path, string suffix) => InstanceScope.Register(path, [(@"USB\VID_04A5&PID_800A\" + suffix, "usbccgp")]);
        string a = Register("in-a", "A"), b = Register("in-b", "B");
        Register("out-a", "A"); Register("out-b", "B");
        Channel ChannelFor(string path, bool input) => new()
        {
            Vid = Vid,
            Pid = Dw,
            Path = path,
            UsagePage = (ushort)(input ? 0xFF04 : 0xFF03),
            Input = (ushort)(input ? 16 : 0),
            Output = (ushort)(input ? 0 : 16)
        };
        List<Channel> channels = [ChannelFor("in-a", true), ChannelFor("out-a", false), ChannelFor("in-b", true), ChannelFor("out-b", false)];
        using (InstanceScope.Enter(a))
        {
            Check(Channels(Vid, Dw, channels) is { Input.Path: "in-a", Output.Path: "out-a" } &&
                Channels(Vid, Dw, [channels[0], channels[3]]) == null, "no cross-instance split");
            Register("other", "A");
            Check(Channels(Vid, Dw, [.. channels, ChannelFor("other", true)]) == null, "ambiguous");
            InstanceScope.Register("bt", [(@"BTHENUM\T", ""), (@"USB\VID_04A5&PID_800A\A", "usbccgp")]);
            Check(Channels(Vid, Dw, [channels[0], ChannelFor("bt", false)]) == null, "Bluetooth excluded");
        }
        var buckets = new[] { a, b }.ToDictionary(id => id, id => new HidDiscovery.Bucket { InstanceId = id, Vid = Vid, Pid = Dw, Product = "ZOWIE" });
        int calls = 0;
        void Scan(bool safe, DevicePreferences? prefs = null) => HidDiscovery.QueryExtraDevices(buckets, channels, safe, prefs,
            (_, vid, pid, _, local, trace) =>
            {
                calls++;
                Check(Channels(vid, pid, local) != null && local.Count == 2, "instance route");
                return Read(pid, DwReplies(388, "2524"), trace);
            });
        Scan(false);
        var list = new AutoDetectSource().UpdateFromDetection(buckets.Values.Select(v => v.ToDevice()).ToList());
        Check(list.Count == 2 && list.All(d => d.Connected && d.PeripheralConfirmed && d.IsStale &&
            d.Level < 0 && !d.Charging && d.LevelText == "3.88V" && d.ConfirmedModel == ""), "DW cache through UI");
        foreach (string model in DwModels)
        {
            var d = list[0];
            var pref = new DevicePreferences(new AppSettings { ZowieModels = new() { [d.Id] = model } });
            pref.Apply(d);
            Check(d.Name == "ZOWIE " + model && d.LevelText == ((model is "FK1-DW" or "ZA12-DW" || model.StartsWith("EC")) ? "3.88V" : "≈高") &&
                d.ConfirmedModel == "" && d.StatusText.Contains("3.88V"), "model selection and thresholds");
        }
        Check(UsbStatus("04A5:8009", "ZOWIE FK1-DW", 397, true) == "充电或已满" &&
            UsbStatus("04A5:800C", "ZOWIE ZA12-DW", 397, false) == "常规模式" &&
            UsbStatus("04A5:8009", "ZOWIE FK2-DW", 397, true) == "充电或已满 · ≈51–100%" &&
            UsbStatus("04A5:800C", "ZOWIE ZA13-DW", 375, false) == "常规模式 · ≈26–50%" &&
            UsbStatus("04A5:8007", "", 380, true) == "充电或已满", "USB bands require verified threshold and unambiguous voltage");
        Check(CachedStatus(367, "≈低", false).Contains("≈0–25%") && CachedStatus(368, "≈低", false).Contains("≈0–25%") &&
            !CachedStatus(388, "3.88V", true).Contains('%') && UsbStatus("04A5:800D", "", 367, true).Contains("≈0–25%") &&
            UsbStatus("04A5:800D", "", 367, false).Contains("≈0–10%"), "low battery versus low charging band");
        Check(Band(375, "EC1-DW") == "≈低" && Band(376, "EC3-DW") == "≈中" && Band(390, "EC2-DW") == "≈高" &&
            Band(387, "EC2-DW") == "≈中" && Band(389, "EC2-DW") == "≈高" &&
            Band(372, "U2-DW") == "≈低" && Band(373, "U2-DW") == "3.73V" && Band(380, "ZA13-DW") == "3.80V" && Band(374, "S2-DW") == "≈中" && Band(381, "FK2-DW") == "≈高",
            "conservative LED boundaries");
        // 同一接收器换成 2511 时，先前的 EC 偏好不能给 U2 套用 EC 阈值。
        var oldReceiver = buckets[a];
        HidDiscovery.QueryExtraDevices(new() { [a] = oldReceiver }, channels, false, null,
            (_, _, _, _, _, trace) => Read(Dw, DwReplies(388, "2511"), trace));
        var early = new AutoDetectSource().UpdateFromDetection([oldReceiver.ToDevice()]).Single();
        var config = new AppSettings { ZowieModels = new() { [early.Id] = "EC1-DW" } };
        var earlyPrefs = new DevicePreferences(config);
        earlyPrefs.Apply(early);
        Check(early.ZowieMouseFirmware == 0x2511 && early.LevelText == "3.88V" && Choices(early).SequenceEqual(["U2"]),
            "do not reuse a DW model on compatible U2 firmware");
        config.ZowieModels[early.Id] = "U2";
        earlyPrefs.Apply(early);
        Check(early.LevelText == "≈高" && early.ConfirmedModel == "" && !early.HasLevel, "manual U2 cached band");
        Scan(true);
        Check(calls == 2 && buckets.Values.All(v => v.ToDevice() == null), "safe mode suppresses cache");
        Scan(false, new DevicePreferences(new AppSettings { DisabledRecognitionDeviceIds = [a] }));
        Check(calls == 3 && buckets[a].CachedCentivolts == null, "disabled instance");
        foreach (var (detail, name, mid, edge) in new[] {
            ("04A5:8007", "ZOWIE U2", 374, 380), ("04A5:800E", "ZOWIE U2-DW", 374, 380),
            ("04A5:800B", "ZOWIE S2-DW", 374, 380), ("04A5:8009", "ZOWIE FK2-DW", 374, 380),
            ("04A5:800C", "ZOWIE ZA13-DW", 374, 380), ("04A5:800D", "ZOWIE EC2-DW", 376, 388) })
        {
            Check(UsbStatus(detail, name, 360, true) == "充电指示 · ≈0–25%" &&
                UsbStatus(detail, name, mid, true) == "充电指示 · ≈26–50%" &&
                UsbStatus(detail, name, edge, true) == "充电或已满" &&
                UsbStatus(detail, name, edge + 1, true) == "充电或已满 · ≈51–100%" &&
                !UsbStatus(detail, name, mid, false).Contains("充电指示") &&
                !UsbStatus(detail, name, mid, null).Contains("充电指示"), "LED band and mode");
        }
        Check(UsbStatus("04A5:8009", "ZOWIE FK1-DW", 365, true) == "充电或已满" &&
            UsbStatus("04A5:800C", "ZOWIE ZA12-DW", 375, true) == "充电或已满", "no sibling thresholds");
        foreach (int dpi in new[] { 50, 400, 800, 1000, 1200, 1600, 3200, 26000, 42000 })
        foreach (int sign in new[] { -1, 1 })
        foreach (bool horizontal in new[] { false, true })
        {
            var stroke = new ZowieDpiStroke();
            int total = (int)Math.Round(dpi * 50 / 25.4) * sign;
            for (int i = 0; i < 16; i++)
            {
                int step = total * (i + 1) / 16 - total * i / 16;
                stroke.Add(horizontal ? step : 0, horizontal ? 0 : step);
            }
            Check(stroke.Estimate() == (horizontal ? "X" : "Y", dpi), "raw relative counts to single-axis DPI");
        }
        foreach (var (x, y, back) in new[] { (0, 0, 0), (40, 1, 0), (3200, 380, 0), (3000, 0, -2000), (95000, 0, 0) })
        {
            var stroke = new ZowieDpiStroke();
            stroke.Add(x, y);
            stroke.Add(back, 0);
            Check(stroke.Estimate() == null, "reject empty, diagonal, reversed or implausible strokes");
        }
        Check(!new ZowieDpiStroke().Add(int.MinValue, int.MaxValue), "outlier cannot overflow travel");
        return count;
    }
}
