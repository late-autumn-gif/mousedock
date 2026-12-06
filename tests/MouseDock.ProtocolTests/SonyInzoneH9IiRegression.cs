using System.IO;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Services.Detection;
using static MouseDock.Services.Detection.SonyInzoneH9IiProtocol;

internal static class SonyInzoneH9IiRegression
{
    internal static int Run()
    {
        const ushort vid = 0x054C, pid = 0x0FA8;
        const ushort first = 0x2A, second = 0x2B;
        const string product = "INZONE H9 II Transceiver";
        int count = 0;
        void Check(bool condition, string description)
        {
            if (!condition) throw new InvalidOperationException("INZONE H9 II: " + description);
            count++;
        }

        // 公开 Windows 实机帧来自 BatteryHub #797，末尾补齐 HID Report 长度。
        var replyA = Report("020E04FF0B0096C31404102A000024CF");
        var replyB = Report("020E04FF0B0096C31404102B000024D0");
        Check(Decode(replyA, first) == 36 && Decode(replyB, second) == 36, "published 36% response pair");
        Check(Request(first).SequenceEqual(Report("020C0100FC0896C34104012A00C9")), "exact battery GET and checksum");
        Check(RequestTransaction(Request(ushort.MaxValue)) == ushort.MaxValue &&
            RequestTransaction(Request(2)) == 2, "sequence edges");
        Check(RequestTransaction(Change(Request(first), 9, 6, 13)) == null &&
            RequestTransaction(Change(Request(first), 10, 2, 13)) == null &&
            RequestTransaction(Change(Request(first), 63, 1)) == null &&
            RequestTransaction(Change(Request(first), 13, 0)) == null, "write gate allows only the exact power GET");
        Check(Decode(replyA, second) == null && Decode(Change(replyA, 10, 0xA0, 15), first) == null &&
            Decode(Change(replyA, 9, 6, 15), first) == null &&
            Decode(Change(replyA, 4, 10), first) == null && Decode(Change(replyA, 15, 0), first) == null,
            "reject stale sequence, notification, wrong command, inner length and checksum");
        Check(Decode(Request(first), first) == null && Decode(replyA[..63], first) == null &&
            Decode([..replyA, 0], first) == null && Decode(Change(replyA, 1, 13), first) == null &&
            Decode(Change(replyA, 0, 3), first) == null, "reject echoes and incorrect HID report framing");
        foreach (var (reported, expected) in new (byte, int?)[] { (0, 0), (100, 100), (101, null), (254, null), (255, -1) })
            Check(Decode(Change(replyA, 14, reported, 15), first) == expected, "percentage bounds and offline sentinel");
        Check(Decode(Change(replyA, 13, 0xFF, 15), first) == null, "invalid status is not a live battery");

        Check(DeviceRoutes.IsKnown(vid, pid, product) &&
            DeviceRoutes.Find(vid, pid, product) is { Kind: DeviceKind.Other, Transport: "2.4G", Reader: Reader } &&
            HidDiscovery.TryDeviceKind(vid, pid, 0x0C, 1, out var kind, product) && kind == DeviceKind.Other,
            "the receiver's consumer controls do not create a headset card");
        foreach (ushort sibling in new ushort[] { 0x0EBF, 0x0E53, 0x0EC2 })
            Check(DeviceRoutes.Find(vid, sibling, product)?.Reader != Reader, "H5, original H9 and Buds remain independent");
        Check(DeviceRoutes.Find(0x1532, pid, product)?.Reader != Reader, "manufacturer also has to match");

        InstanceScope.BeginScan();
        HidDiscovery.VendorCollectionInfo Channel(string receiver, string miCol = "mi_05&col01",
            ushort usage = 1, ushort output = ReportLength, bool bluetooth = false, ushort parentPid = pid)
        {
            string path = $@"\\?\hid#vid_054c&pid_0fa8&{miCol}#{receiver}";
            var parent = ($@"USB\VID_054C&PID_{parentPid:X4}\{receiver}", "USB");
            InstanceScope.Register(path, bluetooth ? [(@"BTHLE\identity", "BTHLE"), parent] : [parent]);
            return new() { Path = path, Vid = vid, Pid = pid, Product = product, UsagePage = 0xFF04, Usage = usage,
                Input = ReportLength, Output = output };
        }
        var channel = Channel("receiver1");
        var other = Channel("receiver2");
        var firstId = InstanceScope.ForPath(channel.Path, "");
        var otherId = InstanceScope.ForPath(other.Path, "");
        Check(firstId != otherId && SelectChannel(firstId, [channel, other]) == channel &&
            SelectChannel(otherId, [channel, other]) == other, "same model receivers are scoped independently");
        Check(SelectChannel(firstId, [other]) == null &&
            SelectChannel(firstId, [Channel("receiver1", "mi_04")]) == null &&
            SelectChannel(firstId, [Channel("receiver1", "mi_05&col02", usage: 2)]) == null &&
            SelectChannel(firstId, [Channel("receiver1", "mi_05&col03", output: 65)]) == null &&
            SelectChannel(firstId, [Channel("receiver1", "mi_05&col04", bluetooth: true)]) == null &&
            SelectChannel(firstId, [Channel("receiver1", "mi_05&col05", parentPid: 0x0EBF)]) == null,
            "reject wrong collection geometry, USB ancestry and other receiver");
        Check(SelectChannel(firstId, [channel, Channel("receiver1", "mi_05&col06")]) == null &&
            ReadDevice(vid, pid, product, [channel], new()).Level == -1, "ambiguous and unscoped opens fail");

        var trace = new BatteryReplay.Trace();
        var noisy = new Link([Request(first), replyB, replyA], [replyA, replyB]);
        var reading = Read(new ExpansionWire(noisy, ReportLength, ReportLength), trace, first);
        Check(noisy.Transactions.SequenceEqual(new ushort[] { first, second }) &&
            reading is { Level: 36, ChargingKnown: false, Model: Model, Status: ReferenceBatteryProtocol.State.Online,
                IsBatteryEstimated: false }, "accept only matching replies to the two GET commands");
        var secondNew = Change(Change(Change(replyB, 14, 35, 15), 13, 1, 15), 63, 0xAC);
        var changed = new Link([replyA], [secondNew]);
        var redactedTrace = new BatteryReplay.Trace();
        Check(Read(new ExpansionWire(changed, ReportLength, ReportLength), redactedTrace, first).Level == 35,
            "uses the second fresh reading even if percentage changed");
        var redactedReply = Convert.FromHexString(redactedTrace.Snapshot()[3].Hex);
        Check(redactedReply[13] == 0 && redactedReply[63] == 0 && Decode(redactedReply, second) == 35,
            "the charging field and HID padding are cleared, with a valid redacted checksum");

        foreach (var offline in new[] { new Link([Change(replyA, 14, 0xFF, 15)]),
            new Link([replyA], [Change(replyB, 14, 0xFF, 15)]) })
            Check(Read(new ExpansionWire(offline, ReportLength, ReportLength), null, first) is
                { Level: -1, Status: ReferenceBatteryProtocol.State.Sleep, Model: null }, "offline reply suppresses the device");
        var silent = new Link([replyA], [replyA]);
        var timeoutTrace = new BatteryReplay.Trace();
        bool timedOut = false;
        try { Read(new ExpansionWire(silent, ReportLength, ReportLength), timeoutTrace, first); }
        catch (IOException) { timedOut = true; }
        Check(timedOut && silent.Now == ReplyTimeoutMs + 2 &&
            timeoutTrace.Snapshot().Last() is { Ok: false, Hex: null }, "a missing second reply times out without using the first sample");

        HidDiscovery.Bucket Bucket(HidDiscovery.VendorCollectionInfo collection, string id) =>
            new() { Path = collection.Path, InstanceId = id, Vid = vid, Pid = pid, Product = product, Kind = DeviceKind.Headset };
        var a = Bucket(channel, firstId);
        var b = Bucket(other, otherId);
        var buckets = new Dictionary<string, HidDiscovery.Bucket> { [firstId] = a, [otherId] = b };
        int calls = 0;
        ReferenceBatteryProtocol.Reading Query(ExtraDeviceRoutes.Route route, ushort vendor, ushort device,
            string name, IReadOnlyList<HidDiscovery.VendorCollectionInfo> candidates, BatteryReplay.Trace evidence)
        {
            calls++;
            Check(route.Reader == Reader && candidates.Single() == (InstanceScope.Current == firstId ? channel : other),
                "normal discovery passes only the collection from this instance");
            return InstanceScope.Current == firstId ? reading : ReferenceBatteryProtocol.Reading.Failed("silent");
        }
        HidDiscovery.QueryExtraDevices(buckets, [channel, other], true, null, Query);
        Check(calls == 0 && buckets.Values.All(x => x.ToDevice() == null), "safe mode sends no GET and creates no receiver card");
        HidDiscovery.QueryExtraDevices(buckets, [channel, other], false, null, Query);
        var detected = a.ToDevice();
        Check(calls == 2 && b.ToDevice() == null && detected is { Level: 36, Name: Model, ConfirmedModel: Model,
            Kind: DeviceKind.Headset, Transport: "2.4G", ReceiverDiscovered: true, PeripheralConfirmed: true } &&
            detected.Id == firstId, "online headset is named and the other receiver remains hidden");
        var preferences = new DevicePreferences(new AppSettings { DisabledRecognitionDeviceIds = [firstId] });
        HidDiscovery.QueryExtraDevices(buckets, [channel, other], false, preferences, Query);
        var paused = new AutoDetectSource().UpdateFromDetection([a.ToDevice()]).Single();
        preferences.Apply(paused);
        Check(calls == 3 && paused is { Name: Model, Level: -1, RecognitionEnabled: false, PeripheralConfirmed: false },
            "recognition paused for this instance stays manageable");

        var collection = new BatteryReplay.Collection("r1", 1, vid, pid, product, 0xFF04, 1, ReportLength, ReportLength,
            0, false, false, InterfaceLabel: "MI_05/COL_01", ReportIds: "IN[02] OUT[02] FEATURE[]");
        var samples = trace.Snapshot();
        var report = new BatteryReplay.Query("r1", null, Reader, "Online", "Unknown model", 91, samples);
        Check(BatteryReplay.Replay(report, [collection]) is { Percent: 36, Charging: null, Model: Model,
            ValueKind: "captured-redacted" }, "replay derives identity and percentage from the collection and transcript");
        Check(BatteryReplay.Replay(report, [collection with { Receiver = "r2" }]).Percent == null &&
            BatteryReplay.Replay(report, [collection, collection with { Interface = 2 }]).Percent == null &&
            BatteryReplay.Replay(report, [collection with { ReportIds = "IN[02] OUT[03] FEATURE[]" }]).Percent == null &&
            BatteryReplay.Replay(report with { Interface = 2 }, [collection]).Percent == null,
            "replay requires the same receiver and unique matching collection");
        var late = samples[3] with { At = samples[2].At!.Value.AddMilliseconds(ReplyTimeoutMs + 1) };
        var reused = samples[1] with { At = samples[3].At };
        Check(BatteryReplay.Replay(report with { Samples = samples[..2] }, [collection]).Percent == null &&
            BatteryReplay.Replay(report with { Samples = [..samples[..3], late] }, [collection]).Percent == null &&
            BatteryReplay.Replay(report with { Samples = [..samples[..3], reused] }, [collection]).Percent == null &&
            BatteryReplay.Replay(report with { Status = "Charging" }, [collection]).Percent == null,
            "replay rejects incomplete, late, reused, and unsupported charging reports");
        InstanceScope.BeginScan();
        return count;
    }

    private static byte[] Report(string prefix)
    {
        var buffer = new byte[ReportLength];
        Convert.FromHexString(prefix).CopyTo(buffer, 0);
        return buffer;
    }

    private static byte[] Change(byte[] raw, int offset, byte value, int? checksumOffset = null)
    {
        var copy = (byte[])raw.Clone();
        if (checksumOffset is int check)
            copy[check] = unchecked((byte)(copy[check] + value - copy[offset]));
        copy[offset] = value;
        return copy;
    }

    private sealed class Link(params byte[][][] responses) : ReferenceBatteryProtocol.ILink
    {
        private readonly Queue<byte[][]> script = new(responses);
        private readonly Queue<byte[]> pending = new();
        internal readonly List<ushort> Transactions = [];
        public long Now { get; private set; }

        public bool Write(byte[] request, int timeoutMs)
        {
            Transactions.Add(RequestTransaction(request) ?? throw new InvalidOperationException("Unexpected write"));
            if (script.TryDequeue(out var replies))
                foreach (var reply in replies) pending.Enqueue(reply);
            return true;
        }

        public byte[]? Read(int timeoutMs)
        {
            if (pending.TryDequeue(out var reply)) return reply;
            Now += timeoutMs;
            return null;
        }

        public bool SetFeature(byte[] request) => throw new InvalidOperationException("Unexpected Feature write");
        public byte[]? GetFeature(byte reportId, int length) => throw new InvalidOperationException("Unexpected Feature read");
        public void Delay(int milliseconds) => Now += milliseconds;
    }
}
