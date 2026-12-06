using System.IO;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Services.Detection;
using Reading = MouseDock.Services.Detection.ReferenceBatteryProtocol.Reading;

internal static class IkfV11ProRegression
{
    internal static int Run()
    {
        int assertions = 0;
        void Check(bool ok, string description)
        {
            if (!ok) throw new InvalidOperationException(description);
            assertions++;
        }

        const string family = HeadsetExpansionIkf.V11ProFamily;
        const ushort vid = HeadsetExpansionIkf.V11ProVid;
        const ushort original = HeadsetExpansionIkf.OriginalPid;
        const ushort proPlus = HeadsetExpansionIkf.ProPlusPid;
        foreach (var (pid, model, mid) in new[]
        {
            (original, "iKF V11 Pro", (byte)0x12), (proPlus, "iKF V11 Pro 2.0", (byte)0x19)
        })
        {
            Check(DeviceRoutes.IsKnown(vid, pid, model) && ExtraDeviceRoutes.Find(vid, pid, model) is
                { Family: family, Kind: DeviceKind.Headset, Transport: "2.4G" }, "V11 Pro revision enters normal 2.4G headset discovery.");
            var link = new Link(packet => Answer(packet, mid, bundled: pid == proPlus));
            Check(Read(link, pid) is { Level: 72, ChargingKnown: false } reading && reading.Model == model,
                "Both revisions publish their own confirmed identity and percentage without a guessed charge state.");
            Check(link.Sent.Select(packet => packet[9]).SequenceEqual(new byte[] { 0, 0xEF, 0xFA, 0xFA, 0xEF, 0 }) &&
                link.Sent.All(HeadsetExpansionIkf.IsV11ProQuery), "The transaction only requests status, identity, and battery on output report 02.");
        }
        Check(ExtraDeviceRoutes.Find(vid, 0x3412, "iKF King G")?.Family != family &&
            ExtraDeviceRoutes.Find(vid, 0x3418, "iKF Yingci Pro")?.Family != family &&
            ExtraDeviceRoutes.Find(0x0D8C, 0x0334, "iKF V11")?.Family != family, "Other iKF profiles cannot enter the V11 Pro route.");
        Check(!HeadsetExpansionIkf.IsV11ProQuery(HeadsetExpansionIkf.AppRequest(2, 8, 6)) &&
            !HeadsetExpansionIkf.IsV11ProQuery(HeadsetExpansionIkf.AppRequest(3, 8, 0xFA, 12)),
            "A reset command or a Feature report cannot pass the V11 Pro output gate.");
        Check(Rejects(new Link(packet => Answer(packet, 0x19, level: 0)), proPlus),
            "A zero battery placeholder does not become an empty battery reading.");
        Check(Rejects(new Link(packet => Answer(packet, 0x19, level: 255)), proPlus), "Out-of-range battery percentage is rejected.");
        var wrongModel = new Link(packet => Answer(packet, 0x11));
        Check(Rejects(wrongModel, original) && wrongModel.Sent.Count == 2, "A foreign headset stops the transaction before reading battery.");
        int statuses = 0;
        var disconnected = new Link(packet => packet[1] == 7 && ++statuses == 2 ?
            StatusReply(0, false) : Answer(packet, 0x19));
        Check(Rejects(disconnected, proPlus), "A disconnect after sampling invalidates both percentages.");

        byte[] frame = App(9, 0xFA, 12, 72, 0, 0);
        var composite = Transport([0xAA, 8], App(8, 12, 63, 0, 0), frame);
        Check(HeadsetExpansionIkf.AppReply(composite, 9, 12) is [72, 0, 0] &&
            HeadsetExpansionIkf.AppReply(composite, 10, 12) == null, "A batched battery response must match the command and current sequence.");
        Check(HeadsetExpansionIkf.AppReply(Transport(frame, frame), 9, 12) == null &&
            HeadsetExpansionIkf.AppReply(Transport(frame, [0xFF, 1, 6]), 9, 12) == null,
            "Duplicated or truncated application frames cannot supply battery.");
        byte[] damagedStatus = StatusReply(1, true);
        damagedStatus[7] ^= 1;
        Check(HeadsetExpansionIkf.Status(damagedStatus) == null &&
            HeadsetExpansionIkf.Status(StatusReply(1, false)) == 1, "Receiver status requires the expected CRC.");

        foreach (string name in new[] { "iKF-V11 Pro", "Speakers (2- iKF V11 Pro 2.0)",
            "扬声器 (iKF-V11 Pro⁺)", "扬声器 (iKF-V11 Pro (7.1))" })
            Check(new AudioEndpointInfo("out", name, false, Guid.Empty, 1, null, null).IsHeadset,
                "Named iKF speaker-form playback endpoints appear among the headsets.");
        Check(!new AudioEndpointInfo("mic", "iKF V11 Pro", true, Guid.Empty, 5, null, null).IsHeadset &&
            !HeadsetAudioPolicy.IsHeadsetOutput("Speakers (iKF V11 Pro Monitor)", 1), "Capture and unrelated model suffixes are excluded.");

        InstanceScope.BeginScan();
        var control = Channel("ikf-control");
        var auxiliary = Channel("ikf-aux", 0xFF02);
        var duplicate = Channel("ikf-duplicate");
        var other = Channel("ikf-other");
        var unidentifiedParent = Channel("ikf-no-usb");
        var parent = new[] { (@"USB\VID_38B1&PID_3419\SYNTHETIC_A", "usbccgp") };
        string instance = InstanceScope.Register(control.Path, parent);
        InstanceScope.Register(auxiliary.Path, parent);
        InstanceScope.Register(duplicate.Path, parent);
        InstanceScope.Register(other.Path, [(@"USB\VID_38B1&PID_3419\SYNTHETIC_B", "usbccgp")]);
        string fallback = InstanceScope.Register(unidentifiedParent.Path, []);
        Check(HeadsetExpansionProfiles.Matches(family, control) && !HeadsetExpansionProfiles.Matches(family, auxiliary),
            "Only FF00/0001 is the V11 Pro control collection.");
        using (InstanceScope.Enter(instance))
        {
            Check(VendorProtocol.ReadExtraHeadset(vid, proPlus, "", [control, duplicate], null!).Level == -1 &&
                VendorProtocol.ReadExtraHeadset(vid, proPlus, "", [auxiliary, other], null!).Level == -1,
                "Neither ambiguous channels nor auxiliary or foreign channels reach native I/O.");
        }
        using (InstanceScope.Enter(fallback))
            Check(VendorProtocol.ReadExtraHeadset(vid, proPlus, "", [unidentifiedParent], null!).Level == -1,
                "An HID path with no matching native USB parent cannot issue a query.");

        var bucket = new HidDiscovery.Bucket { Vid = vid, Pid = proPlus, Product = "USB Audio", InstanceId = instance };
        var buckets = new Dictionary<string, HidDiscovery.Bucket> { [instance] = bucket };
        int calls = 0;
        Reading Query(ExtraDeviceRoutes.Route route, ushort v, ushort pid, string name,
            IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels, BatteryReplay.Trace trace)
        {
            calls++;
            Check(InstanceScope.MatchesUsbInstance(InstanceScope.Current, control.Path, vid, proPlus) &&
                channels.Count == 1 && channels[0].Path == control.Path, "Discovery binds the reading to its own USB parent.");
            return Read(new Link(packet => Answer(packet, 0x19)), pid);
        }
        HidDiscovery.QueryExtraDevices(buckets, [control, other], false, null, Query);
        Check(bucket.ToDevice() is { Kind: DeviceKind.Headset, Name: "iKF V11 Pro 2.0", Transport: "2.4G",
            Level: 72, ReceiverDiscovered: true, PeripheralConfirmed: true }, "A confirmed 2.4G reading reaches the headset UI.");
        HidDiscovery.QueryExtraDevices(buckets, [control, other], true, null, Query);
        Check(calls == 1 && bucket.ToDevice() is { Level: -1, ReceiverDiscovered: true, PeripheralConfirmed: false },
            "Safe mode shows receiver discovery and skips private battery I/O.");
        return assertions;
    }

    private static HidDiscovery.VendorCollectionInfo Channel(string path, ushort page = 0xFF00) =>
        new() { Path = path, Vid = 0x38B1, Pid = 0x3419, UsagePage = page,
            Usage = page == 0xFF00 ? (ushort)1 : (ushort)2, Input = 64, Output = 64 };

    private static Reading Read(Link link, ushort pid) => HeadsetExpansionIkf.Read(new ExpansionWire(link, 64, 64), pid);

    private static bool Rejects(Link link, ushort pid)
    {
        try { return Read(link, pid).Level < 0; }
        catch (InvalidDataException) { return true; }
    }

    private static byte[] Answer(byte[] request, byte mid, bool bundled = false, byte level = 72)
    {
        if (request[1] == 7) return StatusReply(1, bundled);
        byte seq = request[7];
        if (request[9] == 0xEF) return Transport(App(seq, 0xEF, 0x1F, 0x38, mid, 0x34));
        var app = bundled ? App(seq, 12, level, 0, 0) : App(seq, 0xFA, 12, level, 0, 0);
        return bundled ? Transport([0xAA, seq], App(unchecked((byte)(seq - 1)), 12, 45, 0, 0), app) : Transport(app);
    }

    private static byte[] StatusReply(byte value, bool prefixed)
    {
        var raw = new byte[64];
        raw[0] = 3;
        (prefixed ? new byte[] { 9, 0xD6, 0xBE, 0, 2, 0 } : [0xD6, 0xBE, 0, 1, 0, 10]).CopyTo(raw, 1);
        if (prefixed) raw[9] = 10;
        raw[prefixed ? 10 : 9] = value;
        ushort crc = HeadsetExpansionIkf.Crc(raw.AsSpan(9, prefixed ? 2 : 1));
        raw[7] = (byte)crc;
        raw[8] = (byte)(crc >> 8);
        return raw;
    }

    private static byte[] App(byte sequence, params byte[] data) => [0xFF, sequence, (byte)data.Length, .. data, 0xAA];

    private static byte[] Transport(params byte[][] frames)
    {
        var raw = new byte[64];
        raw[0] = 3;
        raw[1] = 0x55;
        raw[2] = 0x80;
        var data = frames.SelectMany(frame => frame).ToArray();
        raw[4] = (byte)data.Length;
        data.CopyTo(raw, 6);
        return raw;
    }

    private sealed class Link(Func<byte[], byte[]> response) : ReferenceBatteryProtocol.ILink
    {
        private byte[]? pending;
        internal List<byte[]> Sent { get; } = new();
        public long Now { get; private set; }
        public byte[] Read(int timeoutMs) { Now += timeoutMs; var result = pending; pending = null; return result!; }
        public bool Write(byte[] request, int timeoutMs) { Sent.Add(request); pending = response(request); return true; }
        public bool SetFeature(byte[] request) => throw new NotSupportedException();
        public byte[] GetFeature(byte reportId, int length) => throw new NotSupportedException();
        public void Delay(int milliseconds) => throw new NotSupportedException();
    }
}
