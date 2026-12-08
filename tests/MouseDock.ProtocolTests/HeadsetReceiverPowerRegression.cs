using System.IO;
using MouseDock.Models;
using MouseDock.Services.Detection;
using static MouseDock.Services.Detection.HeadsetReceiverPower;
using State = MouseDock.Services.Detection.ReferenceBatteryProtocol.State;

internal static class HeadsetReceiverPowerRegression
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool condition, string what)
        {
            if (!condition) throw new InvalidOperationException("Headset receiver: " + what);
            checks++;
        }
        bool Reject(Action action)
        {
            try { action(); return false; }
            catch (Exception ex) when (ex is IOException or InvalidDataException) { return true; }
        }

        static byte[] Maxwell(int level) =>
            [0x05, 0x5B, 3, 0, 0xD6, 0x0C, 0, 0x05, 0x5D, 5, 0, 0xD6, 0x0C, 0, 0, (byte)level];
        var rows = new (ushort Vid, ushort Pid, string Name, string Product, string Interface,
            ushort Page, ushort Usage, int In, int Out, int Feature, string Reports, int Level, bool? Charging)[]
        {
            (0x413C, 0xA515, "Alienware AW920H", "AW920H Receiver", "MI_05/COL_04", 0xFF13, 1, 62, 62, 0,
                "IN[07] OUT[06] FEATURE[]", 95, false),
            (0x3329, 0x4B19, "Audeze Maxwell", "Audeze Maxwell HID", "MI_00/COL_02", 0xFF13, 1, 62, 62, 0,
                "IN[07] OUT[06] FEATURE[]", 60, null),
            (0x3142, 0x00C3, "FIFINE HT6 Wireless", "FIFINE HT6 USB", "MI_00/COL_02", 0xFF90, 1, 64, 64, 0,
                "IN[55] OUT[55] FEATURE[]", 80, true),
            (0x0ECB, 0x203E, "JBL Quantum 800", "JBL Quantum800", "MI_05/COL_02", 0xFF00, 1, 64, 64, 64,
                "IN[] OUT[] FEATURE[49,68]", 55, null),
            (0x17EF, 0xA07D, "Lenovo Wireless VoIP Headset", "Lenovo Receiver", "MI_03/COL_02", 0xFF07, 0x222, 61, 0, 61,
                "IN[27] OUT[] FEATURE[24]", 42, null)
        };

        byte[] aw95 = [0x07, 0xC0, 0x0A, 0x09, 0, 1, 0x5F, 0, 0, 0x1C, 0x10, 0x5F, 2, 0x06];
        foreach (var row in rows)
        {
            var p = Find(row.Vid, row.Pid);
            var route = ExtraDeviceRoutes.Find(row.Vid, row.Pid, row.Product);
            Check(route is { Kind: DeviceKind.Headset, DiscoveredKind: DeviceKind.Other } &&
                route.Reader == p.Reader && route.LiveSampleName == row.Name &&
                DeviceRoutes.IsKnown(row.Vid, row.Pid, row.Product), row.Name + " uses the scoped normal route");

            var link = new TestLink();
            link.OnSend = (kind, request) =>
            {
                Check(request.SequenceEqual(Request(p)), row.Name + " sends only the exact read command");
                switch (p.Family)
                {
                    case "AlienwareAw920H":
                        Check(kind == "control", "AW920H sends a control Output report");
                        link.Current.Enqueue(Frame(62, 0x07, 0, 0x80));
                        link.Current.Enqueue(Frame(62, aw95));
                        break;
                    case "AudezeMaxwell":
                        Check(kind == "interrupt", "Maxwell uses interrupt Output");
                        byte[] report = Maxwell(row.Level);
                        link.Current.Enqueue(Fragment(report[..11]));
                        link.Current.Enqueue(Fragment(report[11..]));
                        break;
                    case "LenovoVoip":
                        Check(kind == "feature", "Lenovo uses SetFeature on the bound headset status report");
                        link.Input.Enqueue(Frame(61, 0x27, 0x03, 0, 0, 0, 0, 0, 99));
                        link.Input.Enqueue(Frame(61, 0x27, 1, 0, 0, 0, 0, 0, (byte)row.Level));
                        break;
                    default:
                        Check(kind == "interrupt", "HT6 uses interrupt Output");
                        link.Input.Enqueue(Request(p));
                        link.Input.Enqueue(Frame(64, 0x55, 0x65, (byte)row.Level, 3, 0xA5));
                        break;
                }
            };
            link.OnFeature = id => Frame(64, id, id == JblLink ? (byte)1 : (byte)row.Level, 0xA5);
            var trace = new BatteryReplay.Trace();
            var reading = Read(new(link, row.In, row.Out, row.Feature), p, trace);
            Check(reading.Model == row.Name && reading.Level == row.Level &&
                (reading.ChargingKnown ? reading.Charging : (bool?)null) == row.Charging, row.Name + " reads known values");
            Check(p.Family != "JblQuantum800" || link.Queries.SequenceEqual(new byte[] { 0x68, 0x49, 0x68 }) &&
                link.OutputCount == 0, "JBL bounds the battery read with link checks and sends no writes");

            var collection = new BatteryReplay.Collection("r1", 1, row.Vid, row.Pid, row.Product, row.Page, row.Usage,
                row.In, row.Out, row.Feature, false, false, InterfaceLabel: row.Interface, ReportIds: row.Reports);
            var samples = trace.Snapshot();
            Check(samples.Where(s => s.Stage == ResponseStage).All(s => !s.Hex!.Contains("A5", StringComparison.Ordinal)),
                row.Name + " captures only the verified fields");
            var query = new BatteryReplay.Query("r1", 1, p.Reader, reading.Status.ToString(), row.Name, row.Level, samples);
            Check(BatteryReplay.Replay(query, [collection]) is { ValueKind: "captured-redacted" } result &&
                result.Percent == row.Level && result.Charging == row.Charging && result.Model == row.Name,
                row.Name + " replays the validated USB transaction");
            Check(BatteryReplay.Replay(query, [collection with { Receiver = "r2" }]).Percent == null &&
                BatteryReplay.Replay(query, [collection with { ReportIds = "IN[] OUT[] FEATURE[]" }]).Percent == null &&
                BatteryReplay.Replay(query, [collection, collection with { Interface = 2 }]).Percent == null &&
                BatteryReplay.Replay(query with { ObservedPercent = 99 }, [collection]).Percent == null &&
                BatteryReplay.Replay(query with { Samples = samples[..^1] }, [collection]).Percent == null,
                row.Name + " rejects wrong collection, receiver, and incomplete or altered data");
            var late = (Sample: samples[^1], At: samples[0].At!.Value.AddSeconds(3));
            Check(BatteryReplay.Replay(query with { Samples = [.. samples[..^1], late.Sample with { At = late.At }] },
                [collection]).Percent == null, row.Name + " rejects a response after the deadline");
        }

        var aw = Find(0x413C, 0xA515);
        var critical = (byte[])aw95.Clone();
        critical[7] = 1; critical[8] = 1; critical[11] = 5;
        critical[13] = Xor(critical);
        Check(Decode(aw, critical) is { Level: 5, Charging: true }, "Alienware critical level with valid XOR");
        critical[13] ^= 1;
        Check(Decode(aw, critical) == null && Decode(aw, aw95[..13]) == null &&
            Decode(aw, [0x07, 0, 0x80]) == null, "Alienware rejects corrupted, short and placeholder reports");
        var noAw = new TestLink();
        Check(Read(new(noAw, 62, 62), aw, null).Level == -1 && noAw.Now <= 200,
            "Alienware timeout remains bounded");

        var fifine = Find(0x3142, 0x00C3);
        Check(Decode(fifine, [0x55, 0x65, 0, 2]) is { Level: 0, Charging: false, ChargingKnown: true } &&
            Decode(fifine, [0x55, 0x65, 100, 3]) is { Level: 100, Charging: true } &&
            Decode(fifine, [0x55, 0x65, 101, 3]) == null, "FIFINE 0, 100 and invalid percentage");
        Check(Decode(fifine, [0x55, 0x65, 55, 0xFF]) is { Level: 55, ChargingKnown: false } &&
            Decode(fifine, [0x55, 0x0A, 80, 2]) is { Level: -1, Status: State.Sleep } &&
            Decode(fifine, [0x55, 0x23, 80, 0x1A]) is { Level: -1, Status: State.Sleep },
            "FIFINE distinguishes unknown charge from headset-off and link loss");

        var lenovo = Find(0x17EF, 0xA07D);
        Check(Decode(lenovo, [0x27, 1, 1, 0, 0, 0, 0, 88]) is { Level: -1, Status: State.Sleep } &&
            Decode(lenovo, [0x27, 1, 0, 0, 0, 0, 0]) == null, "Lenovo disconnected and truncated responses");
        var noLenovo = new TestLink();
        Check(Reject(() => Read(new(noLenovo, 61, 0, 61), lenovo, null)) && noLenovo.Now is >= 1100 and <= 1150,
            "Lenovo times out with no valid interrupt reply");

        var maxwell = Find(0x3329, 0x4B19);
        TestLink MaxReply(byte[] payload)
        {
            var link = new TestLink();
            link.OnSend = (_, _) => link.Current.Enqueue(Fragment(payload));
            return link;
        }
        Check(Decode(maxwell, Maxwell(101)) == null &&
            Read(new(MaxReply(Maxwell(66)[7..]), 62, 62), maxwell, null).Level == -1, "Maxwell rejects overflow and result without acknowledgement");
        byte[] refused = Maxwell(66);
        refused[6] = 2;
        Check(Read(new(MaxReply(refused), 62, 62), maxwell, null).Status == State.Sleep,
            "Maxwell negative acknowledgement discards trailing battery");
        Check(!maxwell.Matches("MI_00/COL_02", "Audeze Maxwell Dongle", 0xFF13, 1, 62, 62, 0) &&
            Find(0x3329, 0x4B18) == null && Find(0x3329, 0x4B1A) == null,
            "Maxwell unlinked product name and other Xbox or cable IDs never claim readable power");

        var jbl = Find(0x0ECB, 0x203E);
        var offline = new TestLink { OnFeature = id => Frame(64, id, 0) };
        Check(Read(new(offline, 64, 64, 64), jbl, null).Status == State.Sleep && offline.Queries.Count == 1,
            "JBL offline stops before potentially cached battery");
        var unlinked = new TestLink();
        unlinked.OnFeature = id => Frame(64, id, (byte)(unlinked.Queries.Count == 3 ? 0 : id == JblLink ? 1 : 78));
        Check(Read(new(unlinked, 64, 64, 64), jbl, null).Status == State.Sleep && unlinked.Queries.Count == 3,
            "JBL discards percentage when the headset unlinks during a read");

        CheckDiscovery(Check);
        return checks;
    }

    private static void CheckDiscovery(Action<bool, string> check)
    {
        var profile = Find(0x3142, 0x00C3);
        InstanceScope.BeginScan();
        var channels = new List<HidDiscovery.VendorCollectionInfo>();
        var buckets = new Dictionary<string, HidDiscovery.Bucket>();
        foreach (var id in new[] { "one", "two" })
        {
            string path = $@"\\?\hid#vid_3142&pid_00c3&mi_00&col02#{id}";
            string instance = InstanceScope.Register(path, [($@"USB\VID_3142&PID_00C3\{id}", "usbccgp")]);
            channels.Add(new() { Vid = 0x3142, Pid = 0x00C3, UsagePage = 0xFF90, Usage = 1,
                Input = 64, Output = 64, Path = path, Product = "FIFINE Receiver" });
            buckets.Add(instance, new() { Vid = 0x3142, Pid = 0x00C3, InstanceId = instance, Path = path, Product = "FIFINE Receiver" });
        }
        string first = buckets.Keys.First();
        check(SelectChannel(profile, first, channels) == channels[0] &&
            SelectChannel(profile, first, [channels[0], channels[0]]) == null &&
            SelectChannel(profile, first, [channels[1]]) == null, "scope rejects ambiguous or different same-model receivers");
        int called = 0;
        ReferenceBatteryProtocol.Reading Query(ExtraDeviceRoutes.Route route, ushort vid, ushort pid, string name,
            IReadOnlyList<HidDiscovery.VendorCollectionInfo> candidates, BatteryReplay.Trace trace)
        {
            called++;
            check(candidates.Count == 1 && SelectChannel(profile, InstanceScope.Current, candidates) == candidates[0],
                "normal detection uses the same physical receiver as the request");
            return InstanceScope.Current == first ? WithModel(profile, 75, true) : ReferenceBatteryProtocol.Reading.Failed("no valid reply");
        }
        HidDiscovery.QueryExtraDevices(buckets, channels, true, null, Query);
        check(called == 0 && buckets.Values.All(b => b.ToDevice() == null), "safe mode sends no queries");
        HidDiscovery.QueryExtraDevices(buckets, channels, false, null, Query);
        check(called == 2 && buckets[first].ToDevice() is { Name: "FIFINE HT6 Wireless", Kind: DeviceKind.Headset,
            Level: 75, Charging: true, PeripheralConfirmed: true } && buckets.Values.Count(b => b.ToDevice() != null) == 1,
            "online headset gets its precise name and silent receiver has no device card");
        InstanceScope.BeginScan();
    }

    private static byte Xor(byte[] r)
    {
        byte xor = 0;
        foreach (byte b in r.AsSpan(3, 10)) xor ^= b;
        return xor;
    }

    private static byte[] Frame(int length, params byte[] header)
    {
        var report = new byte[length];
        header.CopyTo(report, 0);
        return report;
    }

    private static byte[] Fragment(byte[] payload) => Frame(62, [0x07, (byte)payload.Length, 0x80, .. payload, 0xA5]);

    private sealed class TestLink : ReferenceBatteryProtocol.ILink, IExpansionInputReport, IExpansionOutputReport
    {
        internal readonly Queue<byte[]> Input = new(), Current = new();
        internal readonly List<byte> Queries = [];
        internal Action<string, byte[]>? OnSend;
        internal Func<byte, byte[]>? OnFeature;
        internal int OutputCount { get; private set; }
        public long Now { get; private set; }
        public byte[]? Read(int timeoutMs)
        {
            Now += Input.Count == 0 ? timeoutMs : 1;
            return Input.TryDequeue(out var data) ? data : null;
        }
        public byte[]? GetInputReport(byte id)
        {
            if (id != 0x07) throw new InvalidOperationException("Unexpected input report request");
            return Current.TryDequeue(out var data) ? data : Frame(62, 0x07, 0, 0x80);
        }
        private bool Send(string kind, byte[] report)
        {
            OutputCount++;
            OnSend?.Invoke(kind, report);
            return true;
        }
        public bool Write(byte[] request, int timeoutMs) => Send("interrupt", request);
        public bool SetOutputReport(byte[] request) => Send("control", request);
        public bool SetFeature(byte[] request) => Send("feature", request);
        public byte[]? GetFeature(byte id, int length)
        {
            Queries.Add(id);
            return length == 64 ? OnFeature?.Invoke(id) : null;
        }
        public void Delay(int ms) => Now += ms;
    }
}
