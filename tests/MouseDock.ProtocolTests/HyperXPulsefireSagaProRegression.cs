using System.IO;
using MouseDock.Models;
using MouseDock.Services.Detection;
using static MouseDock.Services.Detection.HyperXPulsefireSagaProProtocol;

internal static class HyperXPulsefireSagaProRegression
{
    internal static int Run()
    {
        const ushort vid = 0x03F0, pid = 0x06BF;
        const string product = "HyperX Pulsefire Saga Pro Wireless Dongle";
        int count = 0;
        void Check(bool ok, string description)
        {
            if (!ok) throw new InvalidOperationException("Saga Pro: " + description);
            count++;
        }

        // 按 #553 的 7% 充电实测与公开字段构造应答。其余值用于验证各状态边界。
        var at7 = Report(0x51, 0x02, 7, 1, 25, 0, 0xAC, 0x0F);
        var at87 = Report(0x51, 0x02, 87, 0, 25, 0, 0xAC, 0x0F);
        Check(Decode(at7) is { Level: 7, ChargingKnown: true, Charging: true },
            "documented charging reading");
        Check(Decode(at87[..8]) is { Level: 87, ChargingKnown: true, Charging: false },
            "short valid response still contains all required fields");
        Check(Decode(Report(0x51, 2, 100, 2)) is { Level: 100, Status: ReferenceBatteryProtocol.State.Full } &&
            Decode(Report(0x51, 2, 97, 2)) is { Level: 97, Status: ReferenceBatteryProtocol.State.Charging },
            "full status does not replace a reported percentage");
        Check(Decode(Report(0x51, 2, 45, 3)) is { Level: 45, ChargingKnown: false } &&
            Decode(Report(0x51, 2, 46, 0xFF)) is { Level: 46, ChargingKnown: false },
            "charger error and unknown state keep only the percentage");
        Check(Decode(Report(0x51, 2, 0, 1))?.Level == 0 && Decode(Report(0x51, 2, 101, 0)) == null &&
            Decode(at7[..7]) == null && Decode([..at7, 0]) == null, "range and framing");
        var command = Report(0x50, 2);
        var wrong = Report(0x53, 1, 1);
        Check(Decode(command) == null && Decode(wrong) == null && Decode(Report(0x51, 3, 91, 0)) == null &&
            IsBatteryRequest(command) && !IsBatteryRequest(Report(0x50, 3)) &&
            !IsBatteryRequest(Report(0x50, 2, 1)), "only the exact read is authorized");
        var metadata = new ExpansionHidMetadata { InputIds = [0x51, 0x53], OutputIds = [0x50, 0x52] };
        Check(HasBatteryReports(metadata), "device can share the collection across multiple documented reports");
        metadata.InputIds.Remove(0x51);
        Check(!HasBatteryReports(metadata), "requires a report ID for the battery reply");

        Check(DeviceRoutes.IsKnown(vid, pid, product) &&
            DeviceRoutes.Find(vid, pid, product) is { Kind: DeviceKind.Other, Reader: Reader } &&
            HidDiscovery.TryDeviceKind(vid, pid, 1, 2, out var kind, product) && kind == DeviceKind.Other,
            "only the actual responding peripheral has a mouse entry");
        foreach (ushort other in new ushort[] { 0x06BE, 0x0D97, 0x0F98 })
            Check(DeviceRoutes.Find(vid, other, product)?.Reader != Reader, "headset and Haste receiver remain separate");

        InstanceScope.BeginScan();
        HidDiscovery.VendorCollectionInfo Channel(string receiver, string label = "mi_02&col01", ushort page = 0xFF00,
            ushort parentPid = pid)
        {
            string path = $@"\\?\hid#vid_03f0&pid_06bf&{label}#{receiver}";
            InstanceScope.Register(path, [($@"USB\VID_03F0&PID_{parentPid:X4}\{receiver}", "USB")]);
            return new() { Path = path, Vid = vid, Pid = pid, Product = product, UsagePage = page, Usage = 1,
                Input = ReportLength, Output = ReportLength };
        }
        var channel = Channel("receiver1");
        var otherChannel = Channel("receiver2");
        string instance = InstanceScope.ForPath(channel.Path, "");
        string otherId = InstanceScope.ForPath(otherChannel.Path, "");
        Check(instance != otherId && SelectChannel(instance, [channel, otherChannel]) == channel &&
            SelectChannel(otherId, [channel, otherChannel]) == otherChannel, "physical receiver isolation");
        Check(SelectChannel(instance, [Channel("receiver1", "mi_02&col02", page: 0xFF13)]) == null &&
            SelectChannel(instance, [Channel("receiver1", "mi_02&col03", parentPid: 0x06BE)]) == null &&
            SelectChannel(instance, [channel, Channel("receiver1", "mi_02&col04")]) == null,
            "wrong or ambiguous interface is rejected");

        var trace = new BatteryReplay.Trace();
        var script = new Link([wrong, command, at87], [at7]);
        var reading = Read(new ExpansionWire(script, ReportLength, ReportLength), trace);
        Check(script.Writes == 2 && script.Now >= 12 && reading is { Level: 7, Model: Model, Charging: true },
            "drains the input, waits for the right reply twice and honors pacing");
        Check(trace.Snapshot()[3].Hex == "51020701" + new string('0', 120),
            "temperature and voltage are stripped before diagnostics");
        var silent = new Link([at87], [wrong]);
        bool timedOut = false;
        try { Read(new ExpansionWire(silent, ReportLength, ReportLength), new()); }
        catch (IOException) { timedOut = true; }
        Check(timedOut && silent.Writes == 2 && silent.Now == ReplyTimeoutMs + 12,
            "one short-lived result cannot survive a timeout");

        HidDiscovery.Bucket Bucket(string id, HidDiscovery.VendorCollectionInfo c) =>
            new() { InstanceId = id, Vid = vid, Pid = pid, Product = product, Path = c.Path, Kind = DeviceKind.Mouse };
        var a = Bucket(instance, channel);
        var b = Bucket(otherId, otherChannel);
        var buckets = new Dictionary<string, HidDiscovery.Bucket> { [instance] = a, [otherId] = b };
        bool invoked = false;
        HidDiscovery.QueryExtraDevices(buckets, [channel, otherChannel], true, null, (_, _, _, _, _, _) =>
        {
            invoked = true;
            return reading;
        });
        Check(!invoked && buckets.Values.All(x => x.ToDevice() == null), "safe mode sends no command");
        HidDiscovery.QueryExtraDevices(buckets, [channel, otherChannel], false, null,
            (_, _, _, _, selected, _) => selected.Single() == channel ? reading : ReferenceBatteryProtocol.Reading.Failed("silent"));
        var device = a.ToDevice();
        Check(b.ToDevice() == null && device is { Name: Model, ConfirmedModel: Model, Kind: DeviceKind.Mouse,
            PeripheralConfirmed: true, Transport: "2.4G", Level: 7, Charging: true },
            "one live mouse reaches the normal output by its model");

        var scan = new BatteryReplay.Scan();
        scan.AddCollection(instance, channel.Path, vid, pid, product, 0xFF00, 1, ReportLength, ReportLength,
            0, false, reportIds: "IN[51,53] OUT[50,52] FEATURE[]");
        scan.AddQuery(instance, channel.Path, Reader, "Charging", Model, 7, trace);
        scan.Detected.Add(device);
        BatteryReplay.Capture capture = scan.Finish([instance]);
        var collection = capture.Collections.Single();
        var query = capture.Queries.Single();
        Check(BatteryReplay.Replay(query, [collection]) is { Percent: 7, Model: Model, Charging: true },
            "replay verifies exact collection, live percentage and charge state");
        Check(BatteryReplay.Replay(query, [collection with { ReportIds = "IN[52] OUT[50] FEATURE[]" }]).Percent == null &&
            BatteryReplay.Replay(query, [collection with { Receiver = "other" }]).Percent == null &&
            BatteryReplay.Replay(query with { Status = "Full" }, [collection]).Percent == null &&
            BatteryReplay.Replay(query with { Samples = query.Samples[..^1] }, [collection]).Percent == null,
            "foreign, incomplete or relabeled recordings are rejected");
        var idleTrace = new BatteryReplay.Trace();
        Read(new ExpansionWire(new Link([at87], [at87]), ReportLength, ReportLength), idleTrace);
        scan.AddQuery(instance, channel.Path, Reader, "Online", Model, 87, idleTrace);
        device.Charging = false;
        device.Level = 87;
        Check(scan.Finish([instance]).Observations.Single().Charging == false,
            "verified noncharging state survives diagnostic export");

        InstanceScope.BeginScan();
        return count;
    }

    private static byte[] Report(params byte[] prefix)
    {
        var raw = new byte[ReportLength];
        prefix.CopyTo(raw, 0);
        return raw;
    }

    private sealed class Link(params byte[][][] responses) : ReferenceBatteryProtocol.ILink
    {
        private readonly Queue<byte[][]> script = new(responses);
        private readonly Queue<byte[]> queue = new();
        internal int Writes { get; private set; }
        public long Now { get; private set; }

        public bool Write(byte[] request, int timeoutMs)
        {
            if (!IsBatteryRequest(request)) throw new InvalidOperationException("Unexpected output");
            Writes++;
            if (script.TryDequeue(out var replies))
                foreach (var frame in replies) queue.Enqueue(frame);
            return true;
        }

        public byte[]? Read(int timeoutMs)
        {
            if (queue.TryDequeue(out var response)) return response;
            Now += timeoutMs;
            return null;
        }

        public bool SetFeature(byte[] request) => throw new InvalidOperationException("Unexpected Feature write");
        public byte[]? GetFeature(byte reportId, int length) => throw new InvalidOperationException("Unexpected Feature read");
        public void Delay(int milliseconds) => Now += milliseconds;
    }
}
