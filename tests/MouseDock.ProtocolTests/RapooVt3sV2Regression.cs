using System.IO;
using MouseDock.Models;
using MouseDock.Services.Detection;
using static MouseDock.Services.Detection.RapooMouseStatusProtocol;

internal static class RapooVt3sV2Regression
{
    internal static int Run()
    {
        var profile = Vt3sV2;
        ushort reportLength = profile.ReportLength;
        string expectedModel = profile.Model, expectedReader = profile.Reader;
        int? Level(byte[] raw) => Decode(profile, raw)?.Level;
        int count = 0;
        void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException("VT3S V2: " + name);
            count++;
        }

        // 保留公开 80% 和 10% 样本中用于电量和身份校验的字段。
        byte[] Frame(byte percent, byte rf = 0xB4)
        {
            var frame = new byte[reportLength];
            frame[0] = 7;
            frame[1] = 0x20;
            frame[7] = 1;
            frame[8] = percent;
            frame[13] = 0x64;
            frame[14] = 0x46;
            frame[18] = rf;
            return frame;
        }

        Check(Level(Frame(80)) == 80 && Level(Frame(10, 0xB5)) == 10, "public hardware samples");
        Check(Level(Frame(1)) == 1 && Level(Frame(100)) == 100, "supported percentage bounds");
        Check(Level(Frame(0)) == null && Level(Frame(101)) == null && Level(Frame(0xFF)) == null,
            "unavailable and out-of-range readings");
        Check(Level(Frame(80)[..18]) == null && Level(new byte[20]) == null, "exact 19-byte report");
        foreach (var (offset, value) in new (int, byte)[] { (0, 6), (1, 0x21), (1, 0x22), (7, 0),
                     (7, 2), (13, 0x62), (14, 0x14), (18, 0x34) })
        {
            var invalid = Frame(80);
            invalid[offset] = value;
            Check(Level(invalid) == null, $"rejects unverified report field at offset {offset}");
        }

        const ushort vid = 0x24AE, pid = 0x1464;
        const string product = "Rapoo Gaming Device";
        Check(DeviceRoutes.Find(vid, pid, product) is { Kind: DeviceKind.Other, Transport: "2.4G", Reader: var reader } && reader == expectedReader &&
            DeviceRoutes.IsKnown(vid, pid, product), "normal route for the 2.4G receiver");
        Check(DeviceRoutes.Find(vid, 0x4664, product)?.Reader != expectedReader &&
            DeviceRoutes.Find(vid, 0x1462, product)?.Reader != expectedReader &&
            DeviceRoutes.Find(vid, 0x1417, product)?.Reader == "ExtraMouse:RapooVt3Max", "wired and adjacent receivers are separate");

        InstanceScope.BeginScan();
        HidDiscovery.VendorCollectionInfo Channel(string receiver, string label = "mi_01&col03", ushort usage = 2)
        {
            string path = $@"\\?\hid#vid_24ae&pid_1464&{label}#{receiver}";
            InstanceScope.Register(path, [($@"USB\VID_24AE&PID_1464\{receiver}", "USB")]);
            return new() { Path = path, Vid = vid, Pid = pid, Product = product, UsagePage = 0xFF00,
                Usage = usage, Input = reportLength, Output = reportLength };
        }

        var channel = Channel("A");
        var other = Channel("B");
        string instance = InstanceScope.ForPath(channel.Path, "");
        Check(SelectChannel(profile, instance, [channel, other]) == channel, "one collection on this physical receiver");
        Check(SelectChannel(profile, instance, [other]) == null && SelectChannel(profile, instance, [Channel("A", "mi_02&col03")]) == null &&
            SelectChannel(profile, instance, [Channel("A", "mi_01&col04", 14)]) == null, "rejects other receiver and sibling collections");
        Check(SelectChannel(profile, instance, [channel, Channel("A", "mi_01&col05")]) == null, "rejects ambiguous collection");
        Check(ReadDevice(vid, pid, product, [channel], new()).Level == -1, "unscoped read stops before native calls");

        var trace = new BatteryReplay.Trace();
        var sample = Convert.FromHexString("072002B004B0040150000382006446010203B4");
        var input = new Input(3000, Frame(80, 0x34), sample);
        var reading = Read(profile, new ExpansionWire(input, reportLength, 0), trace);
        Check(reading is { Level: 80, Model: var model, ChargingKnown: false, IsBatteryEstimated: false,
                DpiValue: 1200, Dpi: { CurrentY: 1200, Writable: false } } &&
            model == expectedModel && input.Now >= 3000 && input.Now <= ListenTimeoutMs, "takes the next valid broadcast without assigning charging");
        var masked = Convert.FromHexString(trace.Snapshot().Last().Hex!);
        Check(masked[1] == 0 && masked[3] == 0 && masked[18] == 0x80 && Level(masked) == 80,
            "export keeps the required fields but removes DPI and RSSI");
        var silent = new Input(ListenTimeoutMs + 1, Frame(80));
        bool timedOut = false;
        try { Read(profile, new ExpansionWire(silent, reportLength, 0), new()); }
        catch (IOException) { timedOut = true; }
        Check(timedOut && silent.Now == ListenTimeoutMs, "silent receiver is bounded and yields no reading");

        var bucket = new HidDiscovery.Bucket { InstanceId = instance, Path = channel.Path, Vid = vid, Pid = pid, Product = product };
        var buckets = new Dictionary<string, HidDiscovery.Bucket> { [instance] = bucket };
        int calls = 0;
        ReferenceBatteryProtocol.Reading Query(ExtraDeviceRoutes.Route route, ushort vendor, ushort productId,
            string name, IReadOnlyList<HidDiscovery.VendorCollectionInfo> selected, BatteryReplay.Trace evidence)
        {
            calls++;
            Check(route.Reader == expectedReader && selected.SequenceEqual([channel]) &&
                InstanceScope.Current == instance, "normal HID discovery scopes the model reader");
            return reading;
        }
        HidDiscovery.QueryExtraDevices(buckets, [channel, other], true, null, Query);
        Check(calls == 0 && bucket.ToDevice() == null, "safe mode keeps the device read disabled");
        HidDiscovery.QueryExtraDevices(buckets, [channel, other], false, null, Query);
        Check(calls == 1 && bucket.ToDevice() is { Level: 80, Name: var discoveredModel, Kind: DeviceKind.Mouse, Transport: "2.4G",
                Dpi: 1200, DpiSettings: { CurrentY: 1200, Writable: false } } && discoveredModel == expectedModel,
            "current battery level and DPI reach the normal device model");

        var collection = new BatteryReplay.Collection("r1", 1, vid, pid, product, 0xFF00, 2, reportLength,
            reportLength, 0, false, false, InterfaceLabel: "MI_01/COL_03", ReportIds: "IN[07] OUT[07] FEATURE[]");
        var query = new BatteryReplay.Query("r1", null, expectedReader, "Online", expectedModel, 100, trace.Snapshot());
        Check(BatteryReplay.Replay(query, [collection]) is { Percent: 80, Charging: null, ValueKind: "captured-redacted" },
            "replay derives the sample from masked evidence, not ObservedPercent");
        Check(BatteryReplay.Replay(query, [collection with { Receiver = "r2" }]).Percent == null &&
            BatteryReplay.Replay(query, [collection, collection with { Interface = 2 }]).Percent == null &&
            BatteryReplay.Replay(query, [collection with { ReportIds = "IN[06] OUT[07] FEATURE[]" }]).Percent == null,
            "replay rejects unmatched and ambiguous interface evidence");
        Check(BatteryReplay.Replay(query with { Status = "Charging" }, [collection]).Percent == null &&
            BatteryReplay.Replay(query with { Samples = query.Samples[1..] }, [collection]).Percent == null,
            "replay rejects unsupported status and incomplete transcript");
        var late = query.Samples[1] with { At = query.Samples[0].At!.Value.AddMilliseconds(ListenTimeoutMs + 1) };
        Check(BatteryReplay.Replay(query with { Samples = [query.Samples[0], late] }, [collection]).Percent == null,
            "replay rejects samples outside the listen window");
        return count;
    }

    private sealed class Input(int readyAt, params byte[][] frames) : ReferenceBatteryProtocol.ILink
    {
        private readonly Queue<byte[]> queue = new(frames);
        public long Now { get; private set; }
        public byte[]? Read(int timeoutMs)
        {
            if (Now >= readyAt && queue.TryDequeue(out var frame)) return frame;
            Now += timeoutMs;
            return null;
        }
        public bool Write(byte[] request, int timeoutMs) => throw new InvalidOperationException("Unexpected Output");
        public bool SetFeature(byte[] request) => throw new InvalidOperationException("Unexpected Feature write");
        public byte[]? GetFeature(byte reportId, int length) => throw new InvalidOperationException("Unexpected Feature read");
        public void Delay(int milliseconds) => Now += milliseconds;
    }
}
