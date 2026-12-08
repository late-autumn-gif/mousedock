using System.IO;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Services.Detection;
using static MouseDock.Services.Detection.RapooMouseStatusProtocol;

internal static class RapooVt9Pro1kRegression
{
    internal static int Run()
    {
        var profile = Vt9Pro1k;
        ushort reportLength = profile.ReportLength;
        string expectedModel = profile.Model, expectedReader = profile.Reader;
        int? Level(byte[] raw) => Decode(profile, raw)?.Level;
        int count = 0;
        void Check(bool ok, string description)
        {
            if (!ok) throw new InvalidOperationException("VT9 PRO 1K: " + description);
            count++;
        }

        // 外部实机与雷柏驱动对照的原始百分比样本。
        var at21 = Convert.FromHexString("BBB04240060115");
        var at37 = Convert.FromHexString("BBB04240060125");
        var at100 = Convert.FromHexString("BBB04220030164");
        Check(Level(at21) == 21 && Level(at37) == 37 && Level(at100) == 100, "independent published battery frames");
        foreach (var (value, expected) in new (byte, int?)[] { (0, null), (1, 1), (100, 100), (101, null), (255, null) })
        {
            var frame = (byte[])at21.Clone();
            frame[6] = value;
            Check(Level(frame) == expected, "percentage boundaries");
        }
        Check(Level(at21[..6]) == null && Level([..at21, 0]) == null &&
            Level([0xBC, ..at21[1..]]) == null && Level([0xBB, 0xB1, ..at21[2..]]) == null,
            "exact status header and length");

        const ushort vid = 0x24AE, pid = 0x185A;
        const string product = "Rapoo Gaming Device";
        Check(DeviceRoutes.IsKnown(vid, pid, product) &&
            DeviceRoutes.Find(vid, pid, product) is { Kind: DeviceKind.Other, Transport: "2.4G", Reader: var reader } && reader == expectedReader,
            "route recognizes the receiver without assuming a mouse type");
        Check(HidDiscovery.TryDeviceKind(vid, pid, 1, 2, out var kind, product) && kind == DeviceKind.Other,
            "a standard mouse input collection does not identify the paired mouse");
        foreach (ushort other in new ushort[] { 0x1849, 0x1851, 0x1861, 0x418A, 0x1417, 0x1205, 0x4405, 0x1601 })
            Check(DeviceRoutes.Find(vid, other, product)?.Reader != expectedReader, "adjacent and alternate variants remain separate");

        InstanceScope.BeginScan();
        HidDiscovery.VendorCollectionInfo Channel(string receiver, string miCol = "mi_01&col04",
            ushort usage = 2, string name = product, bool bluetooth = false)
        {
            string path = $@"\\?\hid#vid_24ae&pid_185a&{miCol}#{receiver}";
            var parent = ($@"USB\VID_24AE&PID_185A\{receiver}", "USB");
            InstanceScope.Register(path, bluetooth ? [(@"BTHLE\identity", "BTHLE"), parent] : [parent]);
            return new() { Path = path, Vid = vid, Pid = pid, Product = name, UsagePage = 0xFF00, Usage = usage,
                Input = reportLength, Output = reportLength };
        }
        var channel = Channel("receiver1");
        var second = Channel("receiver2");
        var firstId = InstanceScope.ForPath(channel.Path, "");
        var secondId = InstanceScope.ForPath(second.Path, "");
        Check(firstId != secondId && SelectChannel(profile, firstId, [channel, second]) == channel &&
            SelectChannel(profile, secondId, [channel, second]) == second, "same PID receivers have independent scope");
        Check(SelectChannel(profile, firstId, [second]) == null && SelectChannel(profile, firstId, [Channel("receiver1", "mi_02&col04")]) == null &&
            SelectChannel(profile, firstId, [Channel("receiver1", "mi_01&col05", 14)]) == null &&
            SelectChannel(profile, firstId, [Channel("receiver1", "mi_01&col06", name: "4K Receiver")]) == null &&
            SelectChannel(profile, firstId, [Channel("receiver1", "mi_01&col07", bluetooth: true)]) == null,
            "cross-receiver, sibling interfaces, wrong name and Bluetooth ancestry rejected");
        Check(SelectChannel(profile, firstId, [channel, Channel("receiver1", "mi_01&col08")]) == null &&
            ReadDevice(vid, pid, product, [channel], new()).Level == -1, "ambiguous or unscoped collections are not opened");

        var trace = new BatteryReplay.Trace();
        var input = new Input(3000, [0xBB, 0xB0, 0x42], at37);
        var reading = Read(profile, new ExpansionWire(input, reportLength, 0), trace);
        Check(reading is { Level: 37, Status: ReferenceBatteryProtocol.State.Online, ChargingKnown: true, Charging: false,
            IsBatteryEstimated: false, Model: var model } && model == expectedModel && input.Now == 3000, "takes a live on-battery report");
        Check(trace.Snapshot().Last().Hex == "BBB04200000125", "unused bytes are removed before export");
        var silent = new Input(ListenTimeoutMs + 1, at21);
        var timeoutTrace = new BatteryReplay.Trace();
        bool timedOut = false;
        try { Read(profile, new ExpansionWire(silent, reportLength, 0), timeoutTrace); }
        catch (IOException) { timedOut = true; }
        Check(timedOut && silent.Now == ListenTimeoutMs && timeoutTrace.Snapshot().All(s => s.Hex == null),
            "silent or delayed receiver has a strict deadline and no measurement");

        HidDiscovery.Bucket Bucket(HidDiscovery.VendorCollectionInfo c, string id) =>
            new() { Path = c.Path, InstanceId = id, Vid = vid, Pid = pid, Product = c.Product, Kind = DeviceKind.Other };
        var firstBucket = Bucket(channel, firstId);
        var secondBucket = Bucket(second, secondId);
        var buckets = new Dictionary<string, HidDiscovery.Bucket> { [firstId] = firstBucket, [secondId] = secondBucket };
        int calls = 0;
        ReferenceBatteryProtocol.Reading Query(ExtraDeviceRoutes.Route route, ushort vendor, ushort device,
            string name, IReadOnlyList<HidDiscovery.VendorCollectionInfo> selected, BatteryReplay.Trace evidence)
        {
            calls++;
            var current = InstanceScope.Current;
            Check(route.Reader == expectedReader && selected.Single() == (current == firstId ? channel : second), "discovery limits scope");
            return current == firstId ? reading : ReferenceBatteryProtocol.Reading.Failed("silent");
        }
        HidDiscovery.QueryExtraDevices(buckets, [channel, second], true, null, Query);
        Check(calls == 0 && buckets.Values.All(b => b.ToDevice() == null), "safe mode creates no mouse card");
        HidDiscovery.QueryExtraDevices(buckets, [channel, second], false, null, Query);
        var paired = firstBucket.ToDevice();
        Check(calls == 2 && secondBucket.ToDevice() == null && paired is { Level: 37, Name: var modelName,
            ConfirmedModel: var confirmed, Kind: DeviceKind.Mouse, ReceiverDiscovered: true, PeripheralConfirmed: true, Transport: "2.4G" } &&
            paired.Id == firstId && modelName == expectedModel && confirmed == expectedModel, "only the instance with a current battery report displays a mouse");
        var paused = new DevicePreferences(new AppSettings { DisabledRecognitionDeviceIds = [firstId] });
        HidDiscovery.QueryExtraDevices(buckets, [channel, second], false, paused, Query);
        var managed = new AutoDetectSource().UpdateFromDetection([firstBucket.ToDevice()]).Single();
        paused.Apply(managed);
        Check(calls == 3 && managed is { Name: var managedName, RecognitionEnabled: false, Selected: false, Level: -1,
            PeripheralConfirmed: false } && managedName == expectedModel, "stopped recognition remains manageable without reading a battery");

        var collection = new BatteryReplay.Collection("r1", 1, vid, pid, product, 0xFF00, 2, reportLength, reportLength,
            0, false, false, InterfaceLabel: "MI_01/COL_04", ReportIds: "IN[BB] OUT[BA] FEATURE[]");
        var report = new BatteryReplay.Query("r1", null, expectedReader, "Online", "Unknown model", 99, trace.Snapshot());
        Check(BatteryReplay.Replay(report, [collection]) is { Percent: 37, Charging: false, Model: var replayModel,
            ValueKind: "captured-redacted" } && replayModel == expectedModel, "replay recomputes the reading without trusting the declared level or model");
        Check(BatteryReplay.Replay(report, [collection with { Receiver = "r2" }]).Percent == null &&
            BatteryReplay.Replay(report, [collection, collection with { Interface = 2 }]).Percent == null &&
            BatteryReplay.Replay(report, [collection with { ReportIds = "IN[07] OUT[BA] FEATURE[]" }]).Percent == null,
            "same receiver and unique recorded BB report required");
        var sample = report.Samples[1];
        var legacyReport = report with { Samples = [report.Samples[0], sample with { Hex = "BBB00000000025" }] };
        Check(BatteryReplay.Replay(legacyReport, [collection]) is { Percent: 37, Charging: null },
            "old redaction preserves the same battery percentage and leaves charging unknown");
        var late = sample with { At = report.Samples[0].At!.Value.AddMilliseconds(ListenTimeoutMs + 1) };
        Check(BatteryReplay.Replay(report with { Samples = [report.Samples[0], late] }, [collection]).Percent == null &&
            BatteryReplay.Replay(report with { Samples = [sample] }, [collection]).Percent == null &&
            BatteryReplay.Replay(report with { Status = "Charging" }, [collection]).Percent == null,
            "late, incomplete and unverified charging replays stay unknown");
        return count;
    }

    private sealed class Input(int readyAt, params byte[][] packets) : ReferenceBatteryProtocol.ILink
    {
        private readonly Queue<byte[]> queue = new(packets);
        public long Now { get; private set; }
        public byte[]? Read(int timeoutMs)
        {
            if (Now >= readyAt && queue.TryDequeue(out var raw)) return raw;
            Now += timeoutMs;
            return null;
        }
        public bool Write(byte[] request, int timeoutMs) => throw new InvalidOperationException("Unexpected Output");
        public bool SetFeature(byte[] request) => throw new InvalidOperationException("Unexpected Feature write");
        public byte[]? GetFeature(byte reportId, int length) => throw new InvalidOperationException("Unexpected Feature read");
        public void Delay(int milliseconds) => Now += milliseconds;
    }
}
