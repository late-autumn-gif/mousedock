using System.IO;
using MouseDock.Models;
using MouseDock.Services.Detection;
using static MouseDock.Services.Detection.BeitongKp70Protocol;

internal static class BeitongKp70Regression
{
    internal static int Run()
    {
        const ushort vid = 0x20BC, pid = 0x5130;
        const string product = "BTP-KP70A XINPUT DONGLE";
        int count = 0;
        void Check(bool ok, string description)
        {
            if (!ok) throw new InvalidOperationException("KP70: " + description);
            count++;
        }

        // 90% 与 95% 来自 #212 的实机记录。只补齐原贴未公开的尾部字节。
        var at90 = Report("02155A00500100F00F0000D472E70000");
        var at95 = Report("02155F0050");
        var command = Report("0215");
        Check(Decode(at90) == 90 && Decode(at95) == 95, "published hardware percentages");
        Check(IsBatteryRequest(command) && !IsBatteryRequest(Report("0216")) &&
            !IsBatteryRequest(Report("021501")) && !IsBatteryRequest(command[..^1]), "only exact 02 15 read is permitted");
        Check(Decode(command) == null && Decode(at90[..63]) == null && Decode([0, ..at90]) == null &&
            Decode(Report("03155A0050")) == null && Decode(Report("02AD5A0050")) == null,
            "reject echo, wrong framing, and incompatible command encoding");
        foreach (var (reported, expected) in new (byte, int?)[] { (0, null), (1, 1), (100, 100), (101, null), (255, null) })
        {
            var copy = (byte[])at90.Clone();
            copy[2] = reported;
            Check(Decode(copy) == expected, "unconfirmed zero and percentage boundaries");
        }

        Check(DeviceRoutes.IsKnown(vid, pid, product) &&
            DeviceRoutes.Find(vid, pid, product) is { Kind: DeviceKind.Other, Reader: Reader, Transport: "2.4G" } &&
            HidDiscovery.TryDeviceKind(vid, pid, 1, 5, out var kind, product) && kind == DeviceKind.Other,
            "generic gamepad HID collection alone does not identify a connected KP70");
        foreach (ushort sibling in new ushort[] { 0x5128, 0x515C, 0x20DD })
            Check(DeviceRoutes.Find(vid, sibling, product)?.Reader != Reader, "the same command is not assumed for adjacent models");
        var samples = ControllerExpansionSystem.Normalize([
            new("kp70-xinput", product, vid, pid, false, "Idle", 100, 100, null, null),
            new("other-controller", "Xbox Wireless Controller", 0x045E, 0x0B13, true, "Unknown", null, null, null, null)]);
        Check(samples.Count == 1 && samples[0].Name == "Xbox Wireless Controller",
            "Windows enumeration skips the dedicated receiver without hiding a different controller");

        InstanceScope.BeginScan();
        HidDiscovery.VendorCollectionInfo Channel(string receiver, string label = "mi_01&col01",
            ushort page = 0x00FF, ushort parentPid = pid)
        {
            string path = $@"\\?\hid#vid_20bc&pid_5130&{label}#{receiver}";
            InstanceScope.Register(path, [($@"USB\VID_20BC&PID_{parentPid:X4}\{receiver}", "USB")]);
            return new() { Path = path, Vid = vid, Pid = pid, Product = product, UsagePage = page, Usage = 3,
                Input = ReportLength, Output = ReportLength };
        }
        var channel = Channel("receiver1");
        var second = Channel("receiver2");
        var instance = InstanceScope.ForPath(channel.Path, "");
        var secondId = InstanceScope.ForPath(second.Path, "");
        Check(instance != secondId && SelectChannel(instance, [channel, second]) == channel &&
            SelectChannel(secondId, [channel, second]) == second, "two receivers with the same PID are independent");
        var unrelatedParent = Channel("receiver1", "mi_01&col01", parentPid: 0x20DD);
        Check(SelectChannel(instance, [unrelatedParent]) == null, "vendor channel requires real USB ancestry");
        channel = Channel("receiver1");
        Check(SelectChannel(instance, [second]) == null &&
            SelectChannel(instance, [Channel("receiver1", "mi_01&col02")]) == null &&
            SelectChannel(instance, [Channel("receiver1", "mi_02&col01")]) == null &&
            SelectChannel(instance, [channel, channel]) == null &&
            ReadDevice(vid, pid, product, [channel], new()).Level == -1, "wrong or ambiguous collection stays unopened");

        var trace = new BatteryReplay.Trace();
        var link = new Link([command, Report("0216000000"), at90], [at95]);
        var result = Read(new ExpansionWire(link, ReportLength, ReportLength), trace);
        Check(link.Writes == 2 && result is { Level: 95, Model: Model, ChargingKnown: false,
            Status: ReferenceBatteryProtocol.State.Online }, "two fresh replies confirm the reported level");
        Check(trace.Snapshot()[1].Hex == "02155A" + new string('0', 122), "unknown payload is removed from diagnostic evidence");
        var silent = new Link([at90]);
        bool timedOut = false;
        try { Read(new ExpansionWire(silent, ReportLength, ReportLength), new()); }
        catch (IOException) { timedOut = true; }
        Check(timedOut && silent.Writes == 2 && silent.Now == ReplyTimeoutMs + 2, "missing second reply cannot create a reading");

        HidDiscovery.Bucket Bucket(string id, HidDiscovery.VendorCollectionInfo c) =>
            new() { InstanceId = id, Vid = vid, Pid = pid, Product = product, Path = c.Path, Kind = DeviceKind.Controller };
        var a = Bucket(instance, channel);
        var b = Bucket(secondId, second);
        var buckets = new Dictionary<string, HidDiscovery.Bucket> { [instance] = a, [secondId] = b };
        bool invoked = false;
        HidDiscovery.QueryExtraDevices(buckets, [channel, second], true, null, (_, _, _, _, _, _) =>
        {
            invoked = true;
            return result;
        });
        Check(!invoked && buckets.Values.All(x => x.ToDevice() == null), "safe mode sends no queries");
        HidDiscovery.QueryExtraDevices(buckets, [channel, second], false, null, (_, _, _, _, channels, _) =>
            channels.Single() == channel ? result : ReferenceBatteryProtocol.Reading.Failed("silent"));
        Check(b.ToDevice() == null && a.ToDevice() is { Name: Model, ConfirmedModel: Model, Transport: "2.4G",
            Level: 95, Kind: DeviceKind.Controller, PeripheralConfirmed: true }, "show only the responding KP70 by its correct name");

        var collection = new BatteryReplay.Collection("receiver-1", 1, vid, pid, product, 0x00FF, 3, ReportLength,
            ReportLength, 0, false, false, InterfaceLabel: "MI_01/COL_01", ReportIds: "IN[02] OUT[02] FEATURE[]");
        var query = new BatteryReplay.Query("receiver-1", null, Reader, "Online", "untrusted", 1, trace.Snapshot());
        Check(BatteryReplay.Replay(query, [collection]) is { Percent: 95, Charging: null, Model: Model,
            ValueKind: "captured-redacted" }, "replay independently verifies the percentage");
        Check(BatteryReplay.Replay(query, [collection with { Receiver = "receiver-2" }]).Percent == null &&
            BatteryReplay.Replay(query, [collection with { InterfaceLabel = "MI_01/COL_02" }]).Percent == null &&
            BatteryReplay.Replay(query, [collection with { ReportIds = "IN[02] OUT[01] FEATURE[]" }]).Percent == null &&
            BatteryReplay.Replay(query with { Status = "Charging" }, [collection]).Percent == null,
            "replay checks the physical collection and does not infer charging");
        var late = query.Samples[3] with { At = query.Samples[2].At!.Value.AddMilliseconds(ReplyTimeoutMs + 1) };
        Check(BatteryReplay.Replay(query with { Samples = [..query.Samples[..3], late] }, [collection]).Percent == null &&
            BatteryReplay.Replay(query with { Samples = query.Samples[..2] }, [collection]).Percent == null,
            "partial and late captures contain no valid reading");
        InstanceScope.BeginScan();
        return count;
    }

    private static byte[] Report(string header)
    {
        var result = new byte[ReportLength];
        Convert.FromHexString(header).CopyTo(result, 0);
        return result;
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
