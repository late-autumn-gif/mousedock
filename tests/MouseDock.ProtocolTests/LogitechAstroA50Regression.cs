using System.IO;
using MouseDock.Models;
using MouseDock.Services.Detection;
using static MouseDock.Services.Detection.LogitechAstroA50Protocol;

internal static class LogitechAstroA50Regression
{
    internal static int Run()
    {
        const string product = "A50 Gen 5 Base Station";
        int count = 0;
        void Check(bool ok, string description)
        {
            if (!ok) throw new InvalidOperationException("ASTRO A50: " + description);
            count++;
        }

        // 按公开的实机布局构造应答，分别覆盖观察到的 00 和兼容实现中的 0C 句柄。
        var undocked = Packet(2, 0x0C, 6, 0, 6, 0, 63, 0x79, 0, 0xAD);
        var docked = Packet(2, 0x0C, 6, 0, 6, 0x0C, 72, 0x79, 1, 0xAD);
        var command = Packet(2, 0x0C, 3, 0, 6, 0x0C);
        Check(Decode(Gen5, undocked[..9]) is { Level: 63, Charging: false, ChargingKnown: true, Model: Gen5Model } &&
            Decode(Gen5, docked) is { Level: 72, Charging: true, ChargingKnown: true, Model: Gen5Model },
            "matches both documented response handles and charging flag");
        Check(Decode(Gen5, Packet(2, 0x0C, 6, 0, 6, 0, 0, 0, 0))?.Level == -1 &&
            Decode(Gen5, Packet(2, 0x0C, 6, 0, 6, 0, 0, 0, 1)) is { Level: 0, Charging: true } &&
            Decode(Gen5, Packet(2, 0x0C, 6, 0, 6, 0, 100, 0, 1)) is { Level: 100, Charging: true } &&
            Decode(Gen5, Packet(2, 0x0C, 6, 0, 6, 0, 101, 0, 0)) == null, "range and ambiguous zero");
        Check(Decode(Gen5, command) == null && Decode(Gen5, docked[..8]) == null && Decode(Gen5, [..docked, 0]) == null &&
            Decode(Gen5, Packet(2, 0x0C, 62, 0, 6, 0x0C, 72, 0, 1)) == null, "echo and incorrect length");
        Check(Decode(Gen5, Packet(2, 0x0C, 6, 0, 0x0A, 0, 12, 0, 1)) == null &&
            Decode(Gen5, Packet(2, 0x0C, 6, 0, 6, 0x1C, 72, 0, 1)) == null &&
            Decode(Gen5, Packet(2, 0x0C, 6, 0, 6, 0, 72, 0, 0xFF)) == null,
            "no chatmix, control handle, or unverified dock state");
        Check(IsBatteryRequest(command) && !IsBatteryRequest(command[..63]) &&
            !IsBatteryRequest(Packet(2, 0x0C, 3, 0, 8, 0x1B)) &&
            !IsBatteryRequest(Packet(2, 0x0C, 3, 0, 6, 0x0C, 1)), "exact read-only output gate");
        Check(DeviceRoutes.IsKnown(Vid, Gen5Pid, product) &&
            DeviceRoutes.Find(Vid, Gen5Pid, product) is { Reader: Gen5Reader, Kind: DeviceKind.Other, Transport: "2.4G" } &&
            HidDiscovery.TryDeviceKind(Vid, Gen5Pid, 0x0C, 1, out var kind, product) && kind == DeviceKind.Other,
            "media controls on a base do not identify an active headset");
        foreach (ushort pid in new ushort[] { 0x0B0B, 0x0A66, 0x0ABA })
            Check(DeviceRoutes.Find(Vid, pid, product)?.Reader != Gen5Reader, "other hardware stays outside this route");

        InstanceScope.BeginScan();
        HidDiscovery.VendorCollectionInfo Channel(string serial, string label = "mi_08&col01",
            ushort page = 0xFF32, ushort parentPid = Gen5Pid)
        {
            string path = $@"\\?\hid#vid_046d&pid_0b1c&{label}#{serial}";
            InstanceScope.Register(path, [($@"USB\VID_046D&PID_{parentPid:X4}\{serial}", "USB")]);
            return new() { Path = path, Vid = Vid, Pid = Gen5Pid, Product = product, UsagePage = page, Usage = 0x74,
                Input = ReportLength, Output = ReportLength };
        }
        var a = Channel("base1");
        var b = Channel("base2");
        string aId = InstanceScope.ForPath(a.Path, "");
        string bId = InstanceScope.ForPath(b.Path, "");
        Check(aId != bId && SelectChannel(Gen5, aId, [a, b]) == a && SelectChannel(Gen5, bId, [a, b]) == b,
            "scope physically distinct bases");
        Check(SelectChannel(Gen5, aId, [b]) == null &&
            SelectChannel(Gen5, aId, [Channel("base1", "mi_07")]) == null &&
            SelectChannel(Gen5, aId, [Channel("base1", "mi_08&col02", page: 0xFF00)]) == null &&
            SelectChannel(Gen5, aId, [Channel("base1", "mi_08&col03", parentPid: 0x0B0B)]) == null &&
            SelectChannel(Gen5, aId, [a, Channel("base1", "mi_08&col04")]) == null,
            "foreign and ambiguous USB collections do not open");

        var trace = new BatteryReplay.Trace();
        var link = new Link([command, undocked], [docked]);
        var reading = Read(Gen5, new ExpansionWire(link, ReportLength, ReportLength), trace);
        Check(link.Writes == 2 && reading is { Level: 72, Status: ReferenceBatteryProtocol.State.Charging, Model: Gen5Model },
            "echo is ignored and the second live response is used");
        var samples = trace.Snapshot();
        Check(samples[3].Hex == "020C0600060C480001" + new string('0', 110),
            "replay contains only protocol header, percentage, and charging state");
        var silent = new Link([undocked], [command]);
        bool timedOut = false;
        try { Read(Gen5, new ExpansionWire(silent, ReportLength, ReportLength), new()); }
        catch (IOException) { timedOut = true; }
        Check(timedOut && silent.Writes == 2 && silent.Now == ReplyTimeoutMs + 2,
            "no second live reply, no confirmed headset");
        var sleep = new Link([Packet(2, 0x0C, 6, 0, 6, 0, 0, 0, 0)]);
        Check(Read(Gen5, new ExpansionWire(sleep, ReportLength, ReportLength), new()).Status ==
            ReferenceBatteryProtocol.State.Sleep && sleep.Writes == 1, "unknown zero stops the live transaction");

        HidDiscovery.Bucket Bucket(string id, HidDiscovery.VendorCollectionInfo c) =>
            new() { Path = c.Path, InstanceId = id, Vid = Vid, Pid = Gen5Pid, Product = product, Kind = DeviceKind.Headset };
        var found = Bucket(aId, a);
        var empty = Bucket(bId, b);
        var buckets = new Dictionary<string, HidDiscovery.Bucket> { [aId] = found, [bId] = empty };
        bool invoked = false;
        HidDiscovery.QueryExtraDevices(buckets, [a, b], true, null, (_, _, _, _, _, _) =>
        {
            invoked = true;
            return reading;
        });
        Check(!invoked && found.ToDevice() == null && empty.ToDevice() == null, "safe mode sends no request");
        HidDiscovery.QueryExtraDevices(buckets, [a, b], false, null,
            (_, _, _, _, channels, _) => channels.Single() == a ? reading : ReferenceBatteryProtocol.Reading.Failed("silent"));
        Check(empty.ToDevice() == null && found.ToDevice() is { Name: Gen5Model, ConfirmedModel: Gen5Model, Level: 72, Charging: true,
            Kind: DeviceKind.Headset, PeripheralConfirmed: true, Transport: "2.4G" }, "normal discovery shows only the measured headset");

        var c = new BatteryReplay.Collection("base-1", 1, Vid, Gen5Pid, product, 0xFF32, 0x74, ReportLength, ReportLength,
            0, false, false, InterfaceLabel: "MI_08/COL_01", ReportIds: "IN[02] OUT[02] FEATURE[]");
        var q = new BatteryReplay.Query("base-1", 1, Gen5Reader, "Charging", "Other model", 99, samples);
        Check(BatteryReplay.Replay(q, [c]) is { Percent: 72, Charging: true, Model: Gen5Model, ValueKind: "captured-redacted" },
            "replay recomputes the measured value");
        var late = samples[3] with { At = samples[2].At!.Value.AddMilliseconds(ReplyTimeoutMs + 1) };
        Check(BatteryReplay.Replay(q, [c with { Pid = 0x0B0B }]).Percent == null &&
            BatteryReplay.Replay(q, [c with { Receiver = "other" }]).Percent == null &&
            BatteryReplay.Replay(q, [c with { ReportIds = "IN[01] OUT[02] FEATURE[]" }]).Percent == null &&
            BatteryReplay.Replay(q with { Samples = [..samples[..3], late] }, [c]).Percent == null &&
            BatteryReplay.Replay(q with { Samples = samples[..2] }, [c]).Percent == null &&
            BatteryReplay.Replay(q with { Status = "Online" }, [c]).Percent == null, "foreign, partial, late and mislabeled replays rejected");
        InstanceScope.BeginScan();
        return count + RunA50X();
    }

    private static int RunA50X()
    {
        const string product = "A50 X Base Station";
        int count = 0;
        void Check(bool ok, string description)
        {
            if (!ok) throw new InvalidOperationException("ASTRO A50 X: " + description);
            count++;
        }

        Check(Find(Vid, XPid) == A50X && FindReader(XReader) == A50X &&
            Find(Vid, Gen5Pid) == Gen5 && FindReader(Gen5Reader) == Gen5 && Find(0x1532, XPid) == null,
            "exact Logitech station IDs select independent readers");
        Check(DeviceRoutes.Find(Vid, XPid, product) is { Reader: XReader, Kind: DeviceKind.Other, Transport: "2.4G" },
            "base station is initially unclassified");
        var wireless = Packet(2, 0x0C, 6, 0, 6, 0, 81, 0, 0);
        var docked = Packet(2, 0x0C, 6, 0, 6, 0x0C, 82, 0, 1);
        Check(Decode(A50X, wireless) is { Level: 81, Model: XModel, Charging: false } &&
            Decode(A50X, docked) is { Level: 82, Model: XModel, Charging: true },
            "battery layout is shared without sharing names");

        InstanceScope.BeginScan();
        HidDiscovery.VendorCollectionInfo Channel(Profile profile, string serial, string label = "mi_08&col01")
        {
            string path = $@"\\?\hid#vid_046d&pid_{profile.Pid:X4}&{label}#{serial}";
            InstanceScope.Register(path, [($@"USB\VID_046D&PID_{profile.Pid:X4}\{serial}", "USB")]);
            return new() { Path = path, Vid = Vid, Pid = profile.Pid, Product = "Fixture", UsagePage = 0xFF32,
                Usage = 0x0074, Input = ReportLength, Output = ReportLength };
        }
        var x = Channel(A50X, "base1");
        var otherX = Channel(A50X, "base2");
        var gen5 = Channel(Gen5, "base1");
        var id = InstanceScope.ForPath(x.Path, "");
        Check(SelectChannel(A50X, id, [x, otherX, gen5]) == x &&
            SelectChannel(A50X, id, [otherX, gen5]) == null && SelectChannel(Gen5, id, [x, gen5]) == null,
            "cannot read the other station or the other model");
        Check(SelectChannel(A50X, id, [Channel(A50X, "base1", "mi_07")]) == null &&
            SelectChannel(A50X, id, [x, Channel(A50X, "base1", "mi_08&col02")]) == null,
            "forbid wrong MI and duplicate collections");

        var trace = new BatteryReplay.Trace();
        var link = new Link([wireless], [docked]);
        var reading = Read(A50X, new ExpansionWire(link, ReportLength, ReportLength), trace);
        Check(link.Writes == 2 && reading is { Level: 82, Charging: true, Model: XModel } &&
            trace.Snapshot()[0].Stage == A50X.RequestStage, "uses X-specific diagnostic stages");
        var offline = new Link([Packet(2, 0x0C, 6, 0, 6, 0, 0, 0, 0)]);
        Check(Read(A50X, new ExpansionWire(offline, ReportLength, ReportLength), null).Level == -1 &&
            offline.Writes == 1, "zero with no dock proof remains unknown");

        var bucket = new HidDiscovery.Bucket { InstanceId = id, Path = x.Path, Vid = Vid, Pid = XPid, Product = product,
            Kind = DeviceKind.Headset };
        var buckets = new Dictionary<string, HidDiscovery.Bucket> { [id] = bucket };
        bool invoked = false;
        HidDiscovery.QueryExtraDevices(buckets, [x, gen5], true, null, (_, _, _, _, _, _) =>
        {
            invoked = true;
            return reading;
        });
        Check(!invoked && bucket.ToDevice() == null, "safe mode does not query the base");
        HidDiscovery.QueryExtraDevices(buckets, [x, gen5], false, null,
            (_, _, _, _, selected, _) => selected.Single() == x ? reading : ReferenceBatteryProtocol.Reading.Failed("crossed wires"));
        Check(bucket.ToDevice() is { Name: XModel, ConfirmedModel: XModel, Level: 82, PeripheralConfirmed: true },
            "normal discovery displays the X model");

        var c = new BatteryReplay.Collection("r1", 1, Vid, XPid, product, 0xFF32, 0x0074, ReportLength, ReportLength,
            0, false, false, InterfaceLabel: "MI_08/COL_01", ReportIds: "IN[02] OUT[02] FEATURE[]");
        var q = new BatteryReplay.Query("r1", null, XReader, "Charging", Gen5Model, 22, trace.Snapshot());
        Check(BatteryReplay.Replay(q, [c]) is { Percent: 82, Charging: true, Model: XModel },
            "replay derives the exact headset model and level");
        Check(BatteryReplay.Replay(q, [c with { Pid = Gen5Pid }]).Percent == null &&
            BatteryReplay.Replay(q with { Protocol = Gen5Reader }, [c]).Percent == null &&
            BatteryReplay.Replay(q with { Protocol = Gen5Reader }, [c with { Pid = Gen5Pid }]).Percent == null,
            "even a relabeled recording cannot cross between the models");
        InstanceScope.BeginScan();
        return count;
    }

    private static byte[] Packet(params byte[] prefix)
    {
        var buffer = new byte[ReportLength];
        prefix.CopyTo(buffer, 0);
        return buffer;
    }

    private sealed class Link(params byte[][][] responses) : ReferenceBatteryProtocol.ILink
    {
        private readonly Queue<byte[][]> script = new(responses);
        private readonly Queue<byte[]> pending = new();
        public long Now { get; private set; }
        internal int Writes { get; private set; }

        public bool Write(byte[] request, int timeoutMs)
        {
            if (!IsBatteryRequest(request)) throw new InvalidOperationException("Unexpected output");
            Writes++;
            if (script.TryDequeue(out var replies))
                foreach (var reply in replies) pending.Enqueue(reply);
            return true;
        }
        public byte[]? Read(int timeoutMs)
        {
            if (pending.TryDequeue(out var raw)) return raw;
            Now += timeoutMs;
            return null;
        }
        public bool SetFeature(byte[] request) => throw new InvalidOperationException("Unexpected Feature write");
        public byte[]? GetFeature(byte reportId, int length) => throw new InvalidOperationException("Unexpected Feature read");
        public void Delay(int milliseconds) => Now += milliseconds;
    }
}
