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
        Check(Decode(undocked[..9]) is { Level: 63, Charging: false, ChargingKnown: true, Model: Model } &&
            Decode(docked) is { Level: 72, Charging: true, ChargingKnown: true, Model: Model },
            "matches both documented response handles and charging flag");
        Check(Decode(Packet(2, 0x0C, 6, 0, 6, 0, 0, 0, 0))?.Level == -1 &&
            Decode(Packet(2, 0x0C, 6, 0, 6, 0, 0, 0, 1)) is { Level: 0, Charging: true } &&
            Decode(Packet(2, 0x0C, 6, 0, 6, 0, 100, 0, 1)) is { Level: 100, Charging: true } &&
            Decode(Packet(2, 0x0C, 6, 0, 6, 0, 101, 0, 0)) == null, "range and ambiguous zero");
        Check(Decode(command) == null && Decode(docked[..8]) == null && Decode([..docked, 0]) == null &&
            Decode(Packet(2, 0x0C, 62, 0, 6, 0x0C, 72, 0, 1)) == null, "echo and incorrect length");
        Check(Decode(Packet(2, 0x0C, 6, 0, 0x0A, 0, 12, 0, 1)) == null &&
            Decode(Packet(2, 0x0C, 6, 0, 6, 0x1C, 72, 0, 1)) == null &&
            Decode(Packet(2, 0x0C, 6, 0, 6, 0, 72, 0, 0xFF)) == null,
            "no chatmix, control handle, or unverified dock state");
        Check(IsBatteryRequest(command) && !IsBatteryRequest(command[..63]) &&
            !IsBatteryRequest(Packet(2, 0x0C, 3, 0, 8, 0x1B)) &&
            !IsBatteryRequest(Packet(2, 0x0C, 3, 0, 6, 0x0C, 1)), "exact read-only output gate");
        Check(DeviceRoutes.IsKnown(Vid, Gen5Pid, product) &&
            DeviceRoutes.Find(Vid, Gen5Pid, product) is { Reader: Reader, Kind: DeviceKind.Other, Transport: "2.4G" } &&
            HidDiscovery.TryDeviceKind(Vid, Gen5Pid, 0x0C, 1, out var kind, product) && kind == DeviceKind.Other,
            "media controls on a base do not identify an active headset");
        foreach (ushort pid in new ushort[] { 0x0B0B, 0x0A66, 0x0ABA })
            Check(DeviceRoutes.Find(Vid, pid, product)?.Reader != Reader, "other hardware stays outside this route");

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
        Check(aId != bId && SelectChannel(aId, [a, b]) == a && SelectChannel(bId, [a, b]) == b,
            "scope physically distinct bases");
        Check(SelectChannel(aId, [b]) == null &&
            SelectChannel(aId, [Channel("base1", "mi_07")]) == null &&
            SelectChannel(aId, [Channel("base1", "mi_08&col02", page: 0xFF00)]) == null &&
            SelectChannel(aId, [Channel("base1", "mi_08&col03", parentPid: 0x0B0B)]) == null &&
            SelectChannel(aId, [a, Channel("base1", "mi_08&col04")]) == null,
            "foreign and ambiguous USB collections do not open");

        var trace = new BatteryReplay.Trace();
        var link = new Link([command, undocked], [docked]);
        var reading = Read(new ExpansionWire(link, ReportLength, ReportLength), trace);
        Check(link.Writes == 2 && reading is { Level: 72, Status: ReferenceBatteryProtocol.State.Charging, Model: Model },
            "echo is ignored and the second live response is used");
        var samples = trace.Snapshot();
        Check(samples[3].Hex == "020C0600060C480001" + new string('0', 110),
            "replay contains only protocol header, percentage, and charging state");
        var silent = new Link([undocked], [command]);
        bool timedOut = false;
        try { Read(new ExpansionWire(silent, ReportLength, ReportLength), new()); }
        catch (IOException) { timedOut = true; }
        Check(timedOut && silent.Writes == 2 && silent.Now == ReplyTimeoutMs + 2,
            "no second live reply, no confirmed headset");
        var sleep = new Link([Packet(2, 0x0C, 6, 0, 6, 0, 0, 0, 0)]);
        Check(Read(new ExpansionWire(sleep, ReportLength, ReportLength), new()).Status ==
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
        Check(empty.ToDevice() == null && found.ToDevice() is { Name: Model, ConfirmedModel: Model, Level: 72, Charging: true,
            Kind: DeviceKind.Headset, PeripheralConfirmed: true, Transport: "2.4G" }, "normal discovery shows only the measured headset");

        var c = new BatteryReplay.Collection("base-1", 1, Vid, Gen5Pid, product, 0xFF32, 0x74, ReportLength, ReportLength,
            0, false, false, InterfaceLabel: "MI_08/COL_01", ReportIds: "IN[02] OUT[02] FEATURE[]");
        var q = new BatteryReplay.Query("base-1", 1, Reader, "Charging", "Other model", 99, samples);
        Check(BatteryReplay.Replay(q, [c]) is { Percent: 72, Charging: true, Model: Model, ValueKind: "captured-redacted" },
            "replay recomputes the measured value");
        var late = samples[3] with { At = samples[2].At!.Value.AddMilliseconds(ReplyTimeoutMs + 1) };
        Check(BatteryReplay.Replay(q, [c with { Pid = 0x0B0B }]).Percent == null &&
            BatteryReplay.Replay(q, [c with { Receiver = "other" }]).Percent == null &&
            BatteryReplay.Replay(q, [c with { ReportIds = "IN[01] OUT[02] FEATURE[]" }]).Percent == null &&
            BatteryReplay.Replay(q with { Samples = [..samples[..3], late] }, [c]).Percent == null &&
            BatteryReplay.Replay(q with { Samples = samples[..2] }, [c]).Percent == null &&
            BatteryReplay.Replay(q with { Status = "Online" }, [c]).Percent == null, "foreign, partial, late and mislabeled replays rejected");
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
