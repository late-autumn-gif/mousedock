using System.IO;
using MouseDock.Models;
using MouseDock.Services.Detection;
using static MouseDock.Services.Detection.IoAuroraProtocol;

internal static class IoAuroraRegression
{
    internal static int Run()
    {
        const string receiverName = "IO Aurora Receiver";
        int count = 0;
        void Check(bool ok, string description)
        {
            if (!ok) throw new InvalidOperationException("IO Aurora: " + description);
            count++;
        }

        // 百分比与充电字段使用公开布局，具体应答由测试构造。
        var percent = Reply(100, 0);
        var plugged = Reply(54, 1);
        var full = Reply(100, 2);
        var unknown = Reply(82, 3);
        Check(Decode(percent) is { Level: 100, ChargingKnown: true, Charging: false } &&
            Decode(plugged) is { Level: 54, Charging: true, ChargingKnown: true, Model: Model }, "known power states");
        Check(Decode(full) is { Status: ReferenceBatteryProtocol.State.Full, Level: 100 } &&
            Decode(Reply(93, 2)) is { Level: 93, Status: ReferenceBatteryProtocol.State.Charging } &&
            Decode(unknown) is { Level: 82, ChargingKnown: false }, "reported percentage and unknown charge");
        Check(Decode(Reply(0, 1))?.Level == 0 && Decode(Reply(0, 0))?.Level == -1 &&
            Decode(Reply(101, 0)) == null && Decode(Reply(53, 4)) == null, "bounds and silent zero");
        var command = CompxMouseBattery.CreateQuery();
        Check(Decode(command) == null && Decode(percent[..16]) == null &&
            Decode([..percent[..16], (byte)(percent[16] ^ 0x80)]) == null &&
            IsBatteryRequest(command) && !IsBatteryRequest(CompxMouseBattery.CreateCommand(3)) && !IsBatteryRequest(plugged),
            "exact read-only request, checksum, and framing");
        Check(IsDevice(Vid, ReceiverPid, receiverName) && IsDevice(Vid, WiredPid, Model) &&
            !IsDevice(Vid, ReceiverPid, Model) && !IsDevice(Vid, ReceiverPid, "IO Aurora Pro Receiver") &&
            !IsDevice(Vid, 0xFB40, receiverName), "both product strings are explicit and separate from the Pro");
        Check(DeviceRoutes.Find(Vid, ReceiverPid, receiverName) is
            { Kind: DeviceKind.Other, Reader: ReceiverReader, Transport: "2.4G" } &&
            DeviceRoutes.Find(Vid, WiredPid, Model) is { Reader: WiredReader, Transport: "USB" },
            "real application routes are scoped before identifying the peripheral");

        InstanceScope.BeginScan();
        HidDiscovery.VendorCollectionInfo Channel(ushort pid, string serial, string product, string label = "mi_01&col01")
        {
            string path = $@"\\?\hid#vid_3554&pid_{pid:X4}&{label}#{serial}";
            InstanceScope.Register(path, [($@"USB\VID_3554&PID_{pid:X4}\{serial}", "USB")]);
            return new() { Path = path, Pid = pid, Vid = Vid, Product = product, UsagePage = 0xFF02, Usage = 2,
                Input = ReportLength, Output = ReportLength };
        }
        var receiver = Channel(ReceiverPid, "dongle1", receiverName);
        var second = Channel(ReceiverPid, "dongle2", receiverName);
        var wired = Channel(WiredPid, "dongle1", Model);
        var rxId = InstanceScope.ForPath(receiver.Path, "");
        var wiredId = InstanceScope.ForPath(wired.Path, "");
        Check(rxId != wiredId && SelectChannel(ReceiverPid, rxId, [receiver, second, wired]) == receiver &&
            SelectChannel(WiredPid, wiredId, [receiver, second, wired]) == wired &&
            SelectChannel(ReceiverPid, rxId, [second, wired]) == null, "each physical USB parent is checked");
        Check(SelectChannel(ReceiverPid, rxId, [Channel(ReceiverPid, "dongle1", Model, "mi_01&col02")]) == null &&
            SelectChannel(ReceiverPid, rxId, [Channel(ReceiverPid, "dongle1", receiverName, "mi_02")]) == null &&
            SelectChannel(ReceiverPid, rxId, [receiver, Channel(ReceiverPid, "dongle1", receiverName, "mi_01&col03")]) == null,
            "wrong product, MI and ambiguous collections never transact");

        var trace = new BatteryReplay.Trace();
        var link = new Link([command, percent], [plugged]);
        var cable = Read(new ExpansionWire(link, ReportLength, ReportLength), trace);
        Check(link.Writes == 2 && cable is { Level: 54, Charging: true, Model: Model }, "two fresh readings after draining");
        var samples = trace.Snapshot();
        var redacted = Convert.FromHexString(samples[3].Hex!);
        Check(redacted.AsSpan(8, 8).IndexOfAnyExcept((byte)0) < 0 && CompxMouseBattery.HasChecksum(redacted),
            "voltage and unused fields are masked and the checksum is recomputed");
        var silent = new Link([percent]);
        bool timedOut = false;
        try { Read(new ExpansionWire(silent, ReportLength, ReportLength, feature: 17), null); }
        catch (IOException) { timedOut = true; }
        Check(timedOut && silent.Writes == 2 && silent.Now == ReplyTimeoutMs + 2,
            "do not count a prior result or an unproven feature snapshot as fresh");

        HidDiscovery.Bucket Bucket(string id, HidDiscovery.VendorCollectionInfo c) =>
            new() { Path = c.Path, InstanceId = id, Vid = Vid, Pid = c.Pid, Product = c.Product, Kind = DeviceKind.Mouse };
        var receiverBucket = Bucket(rxId, receiver);
        var wiredBucket = Bucket(wiredId, wired);
        var buckets = new Dictionary<string, HidDiscovery.Bucket> { [rxId] = receiverBucket, [wiredId] = wiredBucket };
        bool queried = false;
        HidDiscovery.QueryExtraDevices(buckets, [receiver, wired], true, null, (_, _, _, _, _, _) =>
        {
            queried = true;
            return cable;
        });
        Check(!queried && buckets.Values.All(x => x.ToDevice() == null), "safe mode does not send output");
        HidDiscovery.QueryExtraDevices(buckets, [receiver, wired], false, null,
            (_, _, _, _, selected, _) => selected.Single() == wired ? cable : ReferenceBatteryProtocol.Reading.Failed("silent"));
        Check(receiverBucket.ToDevice() == null && wiredBucket.ToDevice() is { Name: Model, Transport: "USB", Level: 54, Charging: true },
            "only the responding path displays a current reading during cable switching");

        var channel = new BatteryReplay.Collection("r1", 1, Vid, WiredPid, Model, 0xFF02, 2, ReportLength, ReportLength,
            0, false, false, InterfaceLabel: "MI_01/COL_01", ReportIds: "IN[08] OUT[08] FEATURE[]");
        var report = new BatteryReplay.Query("r1", null, WiredReader, "Charging", Model, 88, samples);
        Check(BatteryReplay.Replay(report, [channel]) is { Percent: 54, Charging: true, Model: Model },
            "replay independently derives percent and charging");
        Check(BatteryReplay.Replay(report, [channel with { Product = "IO Aurora Pro" }]).Percent == null &&
            BatteryReplay.Replay(report, [channel with { Pid = ReceiverPid, Product = receiverName }]).Percent == null &&
            BatteryReplay.Replay(report with { Protocol = ReceiverReader }, [channel]).Percent == null &&
            BatteryReplay.Replay(report with { Samples = samples[..2] }, [channel]).Percent == null,
            "wrong product, channel or incomplete trace cannot create a reading");
        InstanceScope.BeginScan();
        return count;
    }

    private static byte[] Reply(byte level, byte power)
    {
        var packet = CompxMouseBattery.CreateQuery();
        packet[5] = 2;
        packet[6] = level;
        packet[7] = power;
        packet[8] = 0x0E;
        packet[9] = 0x85;
        packet[^1] = CompxMouseBattery.ChecksumFor(packet.AsSpan(0, ReportLength - 1));
        return packet;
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
