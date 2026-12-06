using System.IO;
using MouseDock.Models;
using MouseDock.Services.Detection;

internal static class RapooVt3SeRegression
{
    internal static int Run()
    {
        int count = 0;
        void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException("VT3SE: " + name);
            count++;
        }

        bool Reject(Action operation)
        {
            try { operation(); return false; }
            catch (Exception ex) when (ex is InvalidDataException or IOException) { return true; }
        }

        const string product = "Rapoo Gaming Device";
        const ushort vid = 0x24AE, pid = 0x189F;
        byte[] ExactRequest() => Convert.FromHexString("00800100000000007E");
        byte[] Frame(byte percentage) => [6, 0x56, percentage, 0, 0, 0, 0, 0];
        Check(RapooVt3SeProtocol.Request.SequenceEqual(ExactRequest()), "observed Rapoo query including checksum");
        Check(RapooVt3SeProtocol.Decode(Frame(0x61)) == 97, "97% external hardware sample");
        Check(RapooVt3SeProtocol.Decode(Frame(0)) == 0 && RapooVt3SeProtocol.Decode(Frame(100)) == 100,
            "0% and 100% endpoints");
        foreach (var invalid in new[] { Array.Empty<byte>(), Frame(97)[..7], new byte[9], ExactRequest(),
                     Frame(101), Frame(255), new byte[] { 6, 0x55, 80, 0, 0, 0, 0, 0 },
                     new byte[] { 7, 0x56, 80, 0, 0, 0, 0, 0 } })
            Check(!RapooVt3SeProtocol.Decode(invalid).HasValue, "invalid ID, subtype, level or length rejected");

        var route = ExtraDeviceRoutes.Find(vid, pid, product);
        Check(route is { Kind: DeviceKind.Mouse, Transport: "2.4G", Reader: RapooVt3SeProtocol.Reader } &&
            DeviceRoutes.IsKnown(vid, pid, product), "normal routing allows the VT3SE reader");
        Check(DeviceRoutes.Find(vid, pid, product)?.Reader == RapooVt3SeProtocol.Reader, "device route exposes reader");
        Check(!RapooVt3SeProtocol.IsCandidate(vid, 0x189E) && !RapooVt3SeProtocol.IsCandidate(0x24AF, pid) &&
            !RapooVt3SeProtocol.IsCandidate(vid, 0x1417), "nearby products and VT3 MAX retain their own routes");

        InstanceScope.BeginScan();
        HidDiscovery.VendorCollectionInfo Channel(bool input, string instance, int collection)
        {
            string path = $@"\\?\hid#vid_24ae&pid_189f&mi_{(input ? "01" : "02")}&col{collection:00}#{instance}";
            InstanceScope.Register(path, [($@"USB\VID_24AE&PID_189F\{instance}", "USB")]);
            return new() { Path = path, Vid = vid, Pid = pid, Product = product, Usage = 1,
                UsagePage = input ? (ushort)0xFF01 : (ushort)0xFF02,
                Input = (ushort)(input ? 8 : 0), Feature = (ushort)(input ? 0 : 9) };
        }

        var input = Channel(true, "A", 1);
        var trigger = Channel(false, "A", 1);
        var otherTrigger = Channel(false, "B", 1);
        string instance = InstanceScope.ForPath(input.Path, "");
        Check(RapooVt3SeProtocol.SelectChannels(instance, [input, trigger, otherTrigger]) is { } pair &&
            pair.Input == input && pair.Trigger == trigger, "matches only one physical USB parent");
        Check(!RapooVt3SeProtocol.SelectChannels(instance, [input, otherTrigger]).HasValue, "no pairing across receivers");
        Check(!RapooVt3SeProtocol.SelectChannels(instance, [input, trigger, Channel(false, "A", 2)]).HasValue,
            "ambiguous triggers rejected");
        var wrongInterface = Channel(false, "A", 3);
        wrongInterface.UsagePage = 0xFF01;
        Check(!RapooVt3SeProtocol.SelectChannels(instance, [input, wrongInterface]).HasValue, "wrong collection rejected");
        Check(RapooVt3SeProtocol.ReadDevice(vid, pid, product, [input, trigger], new()).Level == -1,
            "unscoped call stops before opening hardware");

        var trace = new BatteryReplay.Trace();
        var link = new Input();
        link.Enqueue(Frame(100));
        int triggers = 0;
        var reading = RapooVt3SeProtocol.Read(new(link, 8, 0), request =>
        {
            Check(request.SequenceEqual(ExactRequest()), "emits the battery Feature query only");
            link.Enqueue(Frame(101));
            byte[] reply = Frame((byte)(95 + ++triggers));
            reply[7] = 0xDA;
            link.Enqueue(reply);
            return true;
        }, trace);
        Check(reading is { Level: 97, ChargingKnown: false, IsBatteryEstimated: false } && triggers == 2,
            "returns the second fresh percentage after draining stale input");
        Check(trace.Snapshot().Where(s => s.Stage == RapooVt3SeProtocol.ResponseStage)
            .All(s => s.Hex?.EndsWith("0000000000") == true), "diagnostics clear unused bytes");
        var failed = new Input();
        int tries = 0;
        Check(Reject(() => RapooVt3SeProtocol.Read(new(failed, 8, 0), _ =>
        {
            if (++tries == 1) failed.Enqueue(Frame(80));
            return true;
        }, new())) && tries == 2 && failed.Now <= 2010, "second timeout invalidates first reading and is bounded");
        Check(Reject(() => RapooVt3SeProtocol.Read(new(new Input(), 8, 0), _ => false, new())),
            "failed Feature query ends the transaction");

        var bucket = new HidDiscovery.Bucket { InstanceId = instance, Path = input.Path, Vid = vid, Pid = pid,
            Kind = DeviceKind.Mouse, Product = product };
        var buckets = new Dictionary<string, HidDiscovery.Bucket> { [instance] = bucket };
        int calls = 0;
        ReferenceBatteryProtocol.Reading Query(ExtraDeviceRoutes.Route selected, ushort v, ushort p, string name,
            IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels, BatteryReplay.Trace _)
        {
            calls++;
            Check(selected.Reader == RapooVt3SeProtocol.Reader && channels.Count == 2 &&
                InstanceScope.Current == instance, "the discovery query reaches only this receiver");
            return reading;
        }
        HidDiscovery.QueryExtraDevices(buckets, [input, trigger, otherTrigger], true, null, Query);
        Check(calls == 0 && bucket.ToDevice().Level == -1, "Safe Mode suppresses the query");
        HidDiscovery.QueryExtraDevices(buckets, [input, trigger, otherTrigger], false, null, Query);
        Check(calls == 1 && bucket.ToDevice() is { Level: 97, Name: RapooVt3SeProtocol.Model,
            Transport: "2.4G", Charging: false }, "valid read reaches the device model");

        var inputEvidence = new BatteryReplay.Collection("r1", 1, vid, pid, product, 0xFF01, 1,
            8, 0, 0, false, false, InterfaceLabel: "MI_01/COL_01", UsbRevision: 0x100,
            ReportIds: "IN[06] OUT[] FEATURE[]");
        var triggerEvidence = new BatteryReplay.Collection("r1", 2, vid, pid, product, 0xFF02, 1,
            0, 0, 9, false, true, InterfaceLabel: "MI_02/COL_01", UsbRevision: 0x100,
            ReportIds: "IN[] OUT[] FEATURE[00]");
        BatteryReplay.Collection[] evidence = [inputEvidence, triggerEvidence];
        var query = new BatteryReplay.Query("r1", null, RapooVt3SeProtocol.Reader, "Online",
            RapooVt3SeProtocol.Model, 35, trace.Snapshot());
        Check(BatteryReplay.Replay(query, evidence) is { Percent: 97, Charging: null, ValueKind: "captured-redacted" },
            "replay recomputes 97% from redacted wire evidence, ignoring the reported percentage");
        Check(BatteryReplay.Replay(query, [inputEvidence, triggerEvidence with { Receiver = "r2" }]).Percent == null,
            "replay rejects cross-receiver evidence");
        Check(BatteryReplay.Replay(query, [inputEvidence, triggerEvidence with { UsbRevision = 0x101 }]).Percent == null,
            "replay rejects a mismatched receiver revision");
        Check(BatteryReplay.Replay(query with { Status = "Failed" }, evidence).Percent == null, "failed query replay unavailable");
        for (int i = 0; i < query.Samples.Length; i++)
        {
            var incomplete = query with { Samples = query.Samples.Where((_, n) => n != i).ToArray() };
            Check(BatteryReplay.Replay(incomplete, evidence).Percent == null, "replay requires both complete exchanges");
        }
        return count;
    }

    private sealed class Input : ReferenceBatteryProtocol.ILink
    {
        private readonly Queue<byte[]> queue = new();
        public long Now { get; private set; }
        internal void Enqueue(byte[] report) => queue.Enqueue(report);
        public byte[]? Read(int timeoutMs)
        {
            if (queue.TryDequeue(out var report)) return report;
            Now += timeoutMs;
            return null;
        }
        public bool Write(byte[] request, int timeoutMs) => throw new InvalidOperationException("Unexpected output");
        public bool SetFeature(byte[] request) => throw new InvalidOperationException("Input handle used for Feature");
        public byte[]? GetFeature(byte reportId, int length) => throw new InvalidOperationException("Unexpected Feature read");
        public void Delay(int milliseconds) => Now += milliseconds;
    }
}
