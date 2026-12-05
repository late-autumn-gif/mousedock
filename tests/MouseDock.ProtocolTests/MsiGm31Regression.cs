using System.IO;
using System.Text.Json;
using MouseDock.Models;
using MouseDock.Services.Detection;
using static MouseDock.Services.Detection.MsiGm31Protocol;

internal static class MsiGm31Regression
{
    internal static int Run()
    {
        const ushort vid = 0x0DB0, pid = 0x0D3C;
        const string deviceSerial = "GM31-PRIVATE-UNIT";
        int count = 0;
        void Check(bool ok, string description)
        {
            if (!ok) throw new InvalidOperationException("MSI GM31: " + description);
            count++;
        }

        // 上游与 MSI Center 对照的 86% 帧已公开前 15 字节。这里不保留其余未解析字段。
        var captured = Convert.FromHexString("0F20000023057A9100000000058056");
        var at86 = new byte[PayloadLength];
        captured.CopyTo(at86, 0);
        Check(Decode(captured) is { Level: 86, ChargingKnown: true, Charging: false } &&
            Decode(at86) is { Level: 86, Model: Model }, "recorded 86% agrees with MSI Center");
        Check(Decode(Reply(0x80)) is { Level: 0, Charging: true } && Decode(Reply(0xE4)) is { Level: 100, Charging: true } &&
            Decode(Reply(100)) is { Level: 100, Charging: false } && Decode(Reply(0xE5)) == null &&
            Decode(Reply(101)) == null, "charging bit and percentage validation");
        Check(Decode(Reply(0)) is { Level: -1, Status: ReferenceBatteryProtocol.State.Sleep, ChargingKnown: false },
            "0 with no charge indication remains unavailable");
        var wrong = Reply(86);
        wrong[0] = 0xFF;
        Check(Decode(wrong) == null && Decode(at86[..14]) == null && Decode([0, ..at86]) == null,
            "foreign responses, truncated field and native framing are rejected");
        var request = new byte[ReportLength];
        request[1] = 0x0F;
        request[2] = 0x20;
        var remoteControl = (byte[])request.Clone();
        remoteControl[1] = 0x41;
        remoteControl[2] = 0x80;
        Check(IsBatteryRequest(request) && !IsBatteryRequest(remoteControl) && !IsBatteryRequest(request[1..]) &&
            !IsBatteryRequest([..request[..^1], 1]), "only the exact padded query can be sent");

        Check(DeviceRoutes.Find(vid, pid, deviceSerial) is { Kind: DeviceKind.Other, Reader: Reader, Transport: "2.4G" } &&
            DeviceRoutes.Find(vid, 0x0D3B, deviceSerial)?.Reader != Reader &&
            DeviceRoutes.Find(vid, 0x0D4C, deviceSerial)?.Reader != Reader &&
            DeviceRoutes.Find(vid, 0x9E22, deviceSerial)?.Reader != Reader,
            "discovery admits only the GM31 wireless receiver and requires live confirmation");

        InstanceScope.BeginScan();
        HidDiscovery.VendorCollectionInfo Channel(string receiver, string label = "mi_01&col01",
            ushort page = 0xFF00, ushort parentPid = pid)
        {
            string path = $@"\\?\hid#vid_0db0&pid_0d3c&{label}#{receiver}";
            InstanceScope.Register(path, [($@"USB\VID_0DB0&PID_{parentPid:X4}\{receiver}", "USB")]);
            return new() { Path = path, Vid = vid, Pid = pid, Product = deviceSerial, UsagePage = page, Usage = 1,
                Input = ReportLength, Output = ReportLength };
        }
        var channel = Channel("receiver1");
        var other = Channel("receiver2");
        string instance = InstanceScope.ForPath(channel.Path, "");
        string otherId = InstanceScope.ForPath(other.Path, "");
        Check(instance != otherId && SelectChannel(instance, [channel, other]) == channel &&
            SelectChannel(otherId, [channel, other]) == other, "same PID receiver scoped by USB instance");
        Check(SelectChannel(instance, [other]) == null &&
            SelectChannel(instance, [Channel("receiver1", "mi_02")]) == null &&
            SelectChannel(instance, [Channel("receiver1", "mi_01&col02", 0xFF0D)]) == null &&
            SelectChannel(instance, [Channel("receiver1", "mi_01&col03", parentPid: 0x0D3B)]) == null &&
            SelectChannel(instance, [channel, Channel("receiver1", "mi_01&col04")]) == null,
            "wrong or multiple matching interfaces never open");

        var trace = new BatteryReplay.Trace();
        var link = new Link([request[1..], wrong, at86], [Reply(0xD7)]);
        var reading = Read(new ExpansionWire(link, PayloadLength, ReportLength), trace);
        Check(link.Writes == 2 && reading is { Level: 87, Model: Model, Status: ReferenceBatteryProtocol.State.Charging },
            "ignore echo and invalid input, take the second valid reply");
        Check(trace.Snapshot()[1].Hex == "0F20" + new string('0', 24) + "56" + new string('0', 98),
            "record only the status byte and response header");
        var offline = new Link([Reply(0)]);
        Check(Read(new ExpansionWire(offline, PayloadLength, ReportLength), new()).Status ==
            ReferenceBatteryProtocol.State.Sleep && offline.Writes == 1, "offline result stops the query");
        var silent = new Link([at86], [request[1..]]);
        bool timedOut = false;
        try { Read(new ExpansionWire(silent, PayloadLength, ReportLength), new()); }
        catch (IOException) { timedOut = true; }
        Check(timedOut && silent.Writes == 2 && silent.Now == ReplyTimeoutMs + 2,
            "only getting the first valid reply does not publish a battery value");

        HidDiscovery.Bucket Bucket(string id, HidDiscovery.VendorCollectionInfo c) =>
            new() { InstanceId = id, Vid = vid, Pid = pid, Product = c.Product, Path = c.Path, Kind = DeviceKind.Mouse };
        var a = Bucket(instance, channel);
        var b = Bucket(otherId, other);
        var buckets = new Dictionary<string, HidDiscovery.Bucket> { [instance] = a, [otherId] = b };
        bool queriedInSafeMode = false;
        HidDiscovery.QueryExtraDevices(buckets, [channel, other], true, null, (_, _, _, _, _, _) =>
        {
            queriedInSafeMode = true;
            return reading;
        });
        Check(!queriedInSafeMode && a.ToDevice() == null && b.ToDevice() == null,
            "safe mode sends no query and leaves no receiver card");
        int calls = 0;
        HidDiscovery.QueryExtraDevices(buckets, [channel, other], false, null, (_, _, _, _, channels, _) =>
        {
            calls++;
            Check(channels.Single() == (InstanceScope.Current == instance ? channel : other),
                "only this physical instance reaches the reader");
            return InstanceScope.Current == instance ? reading : ReferenceBatteryProtocol.Reading.Failed("silent");
        });
        var device = a.ToDevice();
        Check(calls == 2 && b.ToDevice() == null && device is { Name: Model, RawName: ReceiverLabel,
            ConfirmedModel: Model, Kind: DeviceKind.Mouse, Level: 87, Charging: true } && device.Id == instance,
            "the responding mouse has an exact name, the serial-number product is hidden");

        var scan = new BatteryReplay.Scan();
        scan.AddCollection(instance, channel.Path, vid, pid, deviceSerial, 0xFF00, 1, ReportLength, ReportLength,
            0, false, reportIds: "IN[00] OUT[00] FEATURE[]");
        scan.AddQuery(instance, channel.Path, Reader, "Charging", Model, 87, trace);
        scan.Detected.Add(device);
        var capture = scan.Finish([instance]);
        var evidence = capture.Collections.Single();
        var report = capture.Queries.Single();
        string export = BatteryReplay.Serialize(capture);
        Check(evidence.Product == ReceiverLabel && !export.Contains(deviceSerial, StringComparison.Ordinal),
            "collection and observation descriptions contain no serial number");
        Check(BatteryReplay.Replay(report, [evidence]) is { Percent: 87, Charging: true,
            Model: Model, ValueKind: "captured-redacted" }, "replay recomputes percentage and charging");
        string preview = JsonSerializer.Serialize(BatteryReplay.DescribeCapture(capture));
        Check(preview.Contains("\"Offline\":\"matched\"", StringComparison.Ordinal) &&
            preview.Contains("\"Response\":\"bytes-recorded\"", StringComparison.Ordinal),
            "feedback preview recognizes a revalidated redacted capture");
        Check(BatteryReplay.Replay(report, [evidence with { Excluded = true }]).Percent == null &&
            BatteryReplay.Replay(report, [evidence with { Receiver = "other" }]).Percent == null &&
            BatteryReplay.Replay(report, [evidence with { ReportIds = "IN[01] OUT[00] FEATURE[]" }]).Percent == null &&
            BatteryReplay.Replay(report with { Status = "Online" }, [evidence]).Percent == null,
            "only the same verified interface and replayed status can produce a reading");
        device.Charging = false;
        Check(scan.Finish([instance]).Observations.Single().Charging == false,
            "diagnostics preserve a known noncharging state");
        var late = report.Samples[3] with { At = report.Samples[2].At!.Value.AddMilliseconds(ReplyTimeoutMs + 1) };
        Check(BatteryReplay.Replay(report with { Samples = [..report.Samples[..3], late] }, [evidence]).Percent == null &&
            BatteryReplay.Replay(report with { Samples = report.Samples[..2] }, [evidence]).Percent == null,
            "late and partial captures cannot replay a battery measurement");
        InstanceScope.BeginScan();
        return count;
    }

    private static byte[] Reply(byte flags)
    {
        var raw = new byte[PayloadLength];
        raw[0] = 0x0F;
        raw[1] = 0x20;
        raw[4] = 0x16;
        raw[14] = flags;
        return raw;
    }

    private sealed class Link(params byte[][][] responses) : ReferenceBatteryProtocol.ILink
    {
        private readonly Queue<byte[][]> script = new(responses);
        private readonly Queue<byte[]> queue = new();
        public long Now { get; private set; }
        internal int Writes { get; private set; }

        public bool Write(byte[] packet, int timeoutMs)
        {
            if (!IsBatteryRequest(packet)) throw new InvalidOperationException("Unexpected output");
            Writes++;
            if (script.TryDequeue(out var replies))
                foreach (var reply in replies) queue.Enqueue(reply);
            return true;
        }

        public byte[]? Read(int timeoutMs)
        {
            if (queue.TryDequeue(out var raw)) return raw;
            Now += timeoutMs;
            return null;
        }

        public bool SetFeature(byte[] request) => throw new InvalidOperationException("Unexpected Feature write");
        public byte[]? GetFeature(byte reportId, int length) => throw new InvalidOperationException("Unexpected Feature read");
        public void Delay(int milliseconds) => Now += milliseconds;
    }
}
