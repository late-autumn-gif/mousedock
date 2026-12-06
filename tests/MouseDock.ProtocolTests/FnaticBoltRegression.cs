using System.IO;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Services.Detection;
using static MouseDock.Services.Detection.FnaticBoltProtocol;

internal static class FnaticBoltRegression
{
    internal static int Run()
    {
        const ushort vid = 0x2F0E, pid = 0x0203;
        const string product = "BOLT Dongle";
        int count = 0;
        void Check(bool ok, string description)
        {
            if (!ok) throw new InvalidOperationException("FNATIC BOLT: " + description);
            count++;
        }

        // 贡献者在 PR #48 的回归中记录了这些字节。测试只采用已公开的命令和电量字段。
        foreach (var (reported, expected) in new (byte, int?)[]
            { (0x2C, 44), (0x41, 65), (0x3F, 63), (0x64, 100), (0, null), (1, 1), (101, null), (255, null) })
            Check(Decode(Reply(reported)) == expected, "documented reply and percentage bounds");
        var at44 = Reply(44);
        var at65 = Reply(65);
        var wrongCommand = (byte[])at44.Clone();
        wrongCommand[0] = 0x0D;
        Check(Decode(null!) == null && Decode(at44[..63]) == null && Decode([0, ..at44]) == null &&
            Decode(wrongCommand) == null, "unexpected command and framing are rejected");
        var request = new byte[ReportLength];
        request[1] = 0x0C;
        var wrongRequest = (byte[])request.Clone();
        wrongRequest[^1] = 1;
        Check(IsBatteryRequest(request) && !IsBatteryRequest(request[..64]) && !IsBatteryRequest(wrongRequest) &&
            !IsBatteryRequest([0, 0x0D, ..request[2..]]), "only the exact padded GET is allowed");
        Check(RequestHex == Convert.ToHexString(request), "the replay expects the same GET as the live link");
        var metadata = new ExpansionHidMetadata { InputSizes = new() { [0] = 64 }, OutputSizes = new() { [0] = 64 } };
        Check(HasStatusReports(metadata), "unnumbered 64-byte payloads mean 65-byte native reports");
        metadata.OutputSizes = new() { [1] = 65 };
        Check(!HasStatusReports(metadata), "the descriptor has to prove the unnumbered output");

        Check(DeviceRoutes.IsKnown(vid, pid, product) &&
            DeviceRoutes.Find(vid, pid, product) is { Kind: DeviceKind.Other, Transport: "2.4G", Reader: Reader } &&
            HidDiscovery.TryDeviceKind(vid, pid, 1, 2, out var kind, product) && kind == DeviceKind.Other,
            "the receiver's mouse collection does not itself identify a mouse");
        Check(DeviceRoutes.Find(vid, 0x0204, product)?.Reader != Reader &&
            DeviceRoutes.Find(0x046D, pid, product)?.Reader != Reader,
            "the cable and other manufacturers stay outside this route");

        InstanceScope.BeginScan();
        HidDiscovery.VendorCollectionInfo Channel(string receiver, string miCol = "mi_01&col01",
            ushort page = 0x00FF, ushort output = ReportLength, bool bluetooth = false, ushort parentPid = pid)
        {
            string path = $@"\\?\hid#vid_2f0e&pid_0203&{miCol}#{receiver}";
            var parent = ($@"USB\VID_2F0E&PID_{parentPid:X4}\{receiver}", "USB");
            InstanceScope.Register(path, bluetooth ? [(@"BTHLE\identity", "BTHLE"), parent] : [parent]);
            return new() { Path = path, Vid = vid, Pid = pid, Product = product, UsagePage = page, Usage = 1,
                Input = ReportLength, Output = output };
        }
        var channel = Channel("receiver1");
        var other = Channel("receiver2");
        var instance = InstanceScope.ForPath(channel.Path, "");
        var otherId = InstanceScope.ForPath(other.Path, "");
        Check(instance != otherId && SelectChannel(instance, [channel, other]) == channel &&
            SelectChannel(otherId, [channel, other]) == other, "same model receivers are scoped independently");
        Check(SelectChannel(instance, [other]) == null &&
            SelectChannel(instance, [Channel("receiver1", "mi_00")]) == null &&
            SelectChannel(instance, [Channel("receiver1", "mi_01&col02", page: 0xFF00)]) == null &&
            SelectChannel(instance, [Channel("receiver1", "mi_01&col03", output: 64)]) == null &&
            SelectChannel(instance, [Channel("receiver1", "mi_01&col04", bluetooth: true)]) == null &&
            SelectChannel(instance, [Channel("receiver1", "mi_01&col05", parentPid: 0x0204)]) == null,
            "reject sibling collections, foreign USB ancestry and another instance");
        Check(SelectChannel(instance, [channel, Channel("receiver1", "mi_01&col06")]) == null &&
            ReadDevice(vid, pid, product, [channel], new()).Level == -1, "ambiguous and unscoped opens fail");
        using (InstanceScope.Enter(instance))
            Check(ReadDevice(vid, 0x0204, product, [channel], new()).Level == -1, "wired PID never opens an output");

        var trace = new BatteryReplay.Trace();
        var link = new Link([Reply(100)], [Reply(0), wrongCommand, at44, Reply(77)], [at65]);
        var reading = Read(new ExpansionWire(link, PayloadLength, ReportLength), trace);
        Check(link.Writes == 2 && reading is { Level: 65, ChargingKnown: false, Model: Model,
            Status: ReferenceBatteryProtocol.State.Online, IsBatteryEstimated: false },
            "ignore pre-existing input and echo, wait for both replies, return the second percentage");
        var samples = trace.Snapshot();
        Check(samples.Length == 4 && samples[1].Hex == Convert.ToHexString(new byte[] { 0x0C, 44 }) + new string('0', 124) &&
            samples[3].Hex == Convert.ToHexString(new byte[] { 0x0C, 65 }) + new string('0', 124),
            "export contains only the command and percentage of accepted input frames");

        var timeoutTrace = new BatteryReplay.Trace();
        var silent = new Link([], [at44], [Reply(0)]);
        bool timedOut = false;
        try { Read(new ExpansionWire(silent, PayloadLength, ReportLength), timeoutTrace); }
        catch (IOException) { timedOut = true; }
        Check(timedOut && silent.Writes == 2 && silent.Now == ReplyTimeoutMs + 2 &&
            timeoutTrace.Snapshot().Last() is { Ok: false, Hex: null }, "no second valid reply means no result");
        var offline = new Link([]);
        timedOut = false;
        try { Read(new ExpansionWire(offline, PayloadLength, ReportLength), new()); }
        catch (IOException) { timedOut = true; }
        Check(timedOut && offline.Writes == 1, "empty receiver times out without sending a second GET");

        HidDiscovery.Bucket Bucket(HidDiscovery.VendorCollectionInfo c, string id) =>
            new() { Path = c.Path, InstanceId = id, Vid = vid, Pid = pid, Product = product, Kind = DeviceKind.Mouse };
        var a = Bucket(channel, instance);
        var b = Bucket(other, otherId);
        var buckets = new Dictionary<string, HidDiscovery.Bucket> { [instance] = a, [otherId] = b };
        int calls = 0;
        ReferenceBatteryProtocol.Reading Query(ExtraDeviceRoutes.Route route, ushort vendor, ushort device,
            string name, IReadOnlyList<HidDiscovery.VendorCollectionInfo> candidates, BatteryReplay.Trace evidence)
        {
            calls++;
            Check(route.Reader == Reader && candidates.Single() == (InstanceScope.Current == instance ? channel : other),
                "discovery passes collections only from the current instance");
            return InstanceScope.Current == instance ? reading : ReferenceBatteryProtocol.Reading.Failed("silent");
        }
        HidDiscovery.QueryExtraDevices(buckets, [channel, other], true, null, Query);
        Check(calls == 0 && buckets.Values.All(x => x.ToDevice() == null), "safe mode sends no query and creates no card");
        HidDiscovery.QueryExtraDevices(buckets, [channel, other], false, null, Query);
        var detected = a.ToDevice();
        Check(calls == 2 && b.ToDevice() == null && detected is { Level: 65, Name: Model, ConfirmedModel: Model,
            Kind: DeviceKind.Mouse, Transport: "2.4G", ReceiverDiscovered: true, PeripheralConfirmed: true } &&
            detected.Id == instance, "only the responding receiver supplies a mouse");
        var preferences = new DevicePreferences(new AppSettings { DisabledRecognitionDeviceIds = [instance] });
        HidDiscovery.QueryExtraDevices(buckets, [channel, other], false, preferences, Query);
        var stopped = new AutoDetectSource().UpdateFromDetection([a.ToDevice()]).Single();
        preferences.Apply(stopped);
        Check(calls == 3 && stopped is { Name: Model, Level: -1, RecognitionEnabled: false, PeripheralConfirmed: false },
            "stopped recognition stays manageable with no stale percentage");

        var collection = new BatteryReplay.Collection("r1", 1, vid, pid, product, 0x00FF, 1, ReportLength, ReportLength,
            0, false, false, InterfaceLabel: "MI_01/COL_01", ReportIds: "IN[00] OUT[00] FEATURE[]");
        var report = new BatteryReplay.Query("r1", null, Reader, "Online", "Other model", 91, samples);
        Check(BatteryReplay.Replay(report, [collection]) is { Percent: 65, Charging: null, Model: Model,
            ValueKind: "captured-redacted" }, "replay recomputes the value and model");
        Check(BatteryReplay.Replay(report, [collection with { Receiver = "r2" }]).Percent == null &&
            BatteryReplay.Replay(report, [collection with { Pid = 0x0204 }]).Percent == null &&
            BatteryReplay.Replay(report, [collection, collection with { Interface = 2 }]).Percent == null &&
            BatteryReplay.Replay(report, [collection with { ReportIds = "IN[08] OUT[08] FEATURE[]" }]).Percent == null &&
            BatteryReplay.Replay(report with { Interface = 2 }, [collection]).Percent == null,
            "replay requires a unique unnumbered collection on the same receiver");
        var late = samples[3] with { At = samples[2].At!.Value.AddMilliseconds(ReplyTimeoutMs + 1) };
        var echo = samples[3] with { Hex = Convert.ToHexString(Reply(0)) };
        var invalidGet = samples[2] with { Hex = Convert.ToHexString(wrongRequest) };
        Check(BatteryReplay.Replay(report with { Samples = samples[..2] }, [collection]).Percent == null &&
            BatteryReplay.Replay(report with { Samples = [..samples[..3], late] }, [collection]).Percent == null &&
            BatteryReplay.Replay(report with { Samples = [..samples[..3], echo] }, [collection]).Percent == null &&
            BatteryReplay.Replay(report with { Samples = [..samples[..2], invalidGet, samples[3]] }, [collection]).Percent == null &&
            BatteryReplay.Replay(report with { Status = "Charging" }, [collection]).Percent == null,
            "incomplete, late, echo, noncanonical and charging replays do not produce a percentage");
        InstanceScope.BeginScan();
        return count;
    }

    private static byte[] Reply(byte level)
    {
        var raw = new byte[PayloadLength];
        raw[0] = 0x0C;
        raw[1] = level;
        raw[63] = 0xAD;
        return raw;
    }

    private sealed class Link(byte[][] buffered, params byte[][][] responses) : ReferenceBatteryProtocol.ILink
    {
        private readonly Queue<byte[][]> script = new(responses);
        private readonly Queue<byte[]> queue = new(buffered);
        internal int Writes { get; private set; }
        public long Now { get; private set; }

        public bool Write(byte[] request, int timeoutMs)
        {
            if (!IsBatteryRequest(request)) throw new InvalidOperationException("Unexpected output");
            Writes++;
            if (script.TryDequeue(out var replies))
                foreach (var reply in replies) queue.Enqueue(reply);
            return true;
        }

        public byte[]? Read(int timeoutMs)
        {
            if (queue.TryDequeue(out var reply)) return reply;
            Now += timeoutMs;
            return null;
        }

        public bool SetFeature(byte[] request) => throw new InvalidOperationException("Unexpected Feature write");
        public byte[]? GetFeature(byte reportId, int length) => throw new InvalidOperationException("Unexpected Feature read");
        public void Delay(int milliseconds) => Now += milliseconds;
    }
}
