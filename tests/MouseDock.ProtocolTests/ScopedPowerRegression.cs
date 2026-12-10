using System.Buffers.Binary;
using System.Text;
using MouseDock.Models;
using MouseDock.Services.Detection;
using static MouseDock.Services.Detection.AdditionalPeripheralPower;
using static MouseDock.Services.Detection.ExpansionFacts;

internal static class ScopedPowerRegression
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool condition, string detail)
        {
            if (!condition) throw new InvalidOperationException("Scoped battery: " + detail);
            checks++;
        }

        foreach (var original in ScopedPowerProfiles.Where(p => p.Model != null))
        {
            var (page, usage) = original.Family switch
            {
                "SavageMousePower" => ((ushort)0xFF02, (ushort)1),
                "SteelSeriesAeroxMousePower" => ((ushort)0xFFC0, (ushort)1),
                RazerWiredHeadsetFamily => ((ushort)0xFF14, (ushort)1),
                _ => ((ushort)0xFF00, (ushort)1)
            };
            var p = original.BindReportLength(original.Output, original.Output);
            var route = ExtraDeviceRoutes.Find(p.Vid, p.Pid, p.Model);
            Check(route?.Reader == p.Reader && route.LiveSampleName == p.Model && route.Kind == p.Kind &&
                route.Transport == (p.Wired ? "USB" : "2.4G") && DeviceRoutes.IsKnown(p.Vid, p.Pid, p.Model),
                p.Model + " exact device route");
            int featureLength = p.FeatureOnly ? p.Output : 0;
            int inputLength = p.FeatureOnly ? 8 : p.Output;
            int outputLength = p.FeatureOnly ? 0 : p.Output;
            string label = $"MI_{p.Interface ?? 1:X2}/COL_01";
            Check(p.Matches(label, page, usage, inputLength, outputLength, featureLength) &&
                !p.Matches(label, 0x84, usage, inputLength, outputLength, featureLength), p.Model + " HID geometry");
            var link = new Link
            {
                Reply = (q, _) =>
                {
                    Check(QueryAllowed(p, q), p.Model + " read-only query");
                    var changed = (byte[])q.Clone(); changed[^2] ^= 1;
                    Check(!QueryAllowed(p, changed), p.Model + " rejects an altered query");
                    return Reply(p, q);
                }
            };
            var trace = new BatteryReplay.Trace();
            var reading = ReadWire(p, new(link, p.Input, p.Output, featureLength), trace);
            Check(reading.Level == (p.Family == "SteelSeriesAeroxMousePower" ? 15 : p.Family == RazerBoard ? 80 : 67) &&
                reading.Model == p.Model && link.Sends == p.Exchanges, p.Model + " live reply");
            string reports = p.FeatureOnly ? $"IN[] OUT[] FEATURE[{p.FeatureId:X2}]" :
                $"IN[{p.InputReport:X2}] OUT[{p.Report:X2}] FEATURE[]";
            var collection = new BatteryReplay.Collection("receiver", 2, p.Vid, p.Pid, p.Model, page, usage,
                inputLength, outputLength, featureLength, false, false, InterfaceLabel: label, ReportIds: reports);
            var query = new BatteryReplay.Query(collection.Receiver, collection.Interface, p.Reader,
                reading.Status.ToString(), reading.Model, reading.IsBatteryEstimated ? null : reading.Level, trace.Snapshot());
            Check(BatteryReplay.Replay(query, [collection]).Percent == reading.Level, p.Model + " diagnostic replay");
            var silent = new Link();
            Check(ReadWire(p, new(silent, p.Input, p.Output, featureLength), null).Level < 0 && silent.Sends == 1,
                p.Model + " missing response supplies no level");
        }

        var endgame = Find(0x3367, 0x1970);
        var egRoute = ExtraDeviceRoutes.Find(0x3367, 0x1970, "4K Dongle");
        Check(egRoute is { Kind: DeviceKind.Mouse, DiscoveredKind: DeviceKind.Other, DynamicModel: true },
            "Endgame receiver awaits a live mouse model");
        foreach (ushort paired in new ushort[] { 0x1972, 0x1984, 0x1968, 0x1982 })
        {
            var wire = new Link { Reply = (q, _) => EndgameReply(q, paired) };
            var trace = new BatteryReplay.Trace();
            var reading = ReadWire(endgame, new(wire, 64, 64, 64), trace);
            Check(reading.Level == 73 && reading.Model == EndgameModel(paired) && reading.MouseTypeConfirmed &&
                wire.Sends == 4 && !reading.ChargingKnown, "Endgame binds the readout to both identity checks");
            var collection = new BatteryReplay.Collection("endgame", 1, 0x3367, 0x1970, "4K Dongle", 0xFF01, 2,
                0, 0, 64, false, false, ReportIds: "IN[] OUT[] FEATURE[A1]");
            var query = new BatteryReplay.Query("endgame", 1, endgame.Reader, "Online", reading.Model, 73, trace.Snapshot());
            Check(BatteryReplay.Replay(query, [collection]) is { Percent: 73, Charging: null } &&
                BatteryReplay.Replay(query with { Model = "4K Dongle" }, [collection]).Percent == null,
                "Endgame replays the paired mouse only");
        }
        var switched = new Link { Reply = (q, sends) => EndgameReply(q, sends < 4 ? (ushort)0x1972 : (ushort)0x1982) };
        var unlisted = new Link { Reply = (q, _) => EndgameReply(q, 0x1234) };
        Check(ReadWire(endgame, new(switched, 64, 64, 64), null).Level < 0 &&
            ReadWire(endgame, new(unlisted, 64, 64, 64), null).Level < 0 && unlisted.Sends == 1,
            "Pairing changes and unidentified receivers do not publish a number");
        Check(Find(0x38C4, 0xC795) == null, "The shared SAVAGE receiver does not imply a specific model");

        var jabra = Find(0x0B0E, 0x2E51);
        foreach (ushort pid in new ushort[] { 0x2E50, 0x2E51, 0x2E56, 0x2E57 })
            Check(ExtraDeviceRoutes.Find(0x0B0E, pid, "Jabra Link 390") is { DiscoveredKind: DeviceKind.Other, DynamicModel: true },
                "Each Link 390 channel requires live headset evidence");
        foreach (string model in new[] { "Evolve 65 SE", "Evolve 65 TE", "Evolve2 Buds", "Evolve2 55", "Evolve2 65",
            "Evolve2 65 Flex", "Evolve2 75", "Evolve2 85", "Evolve3 75", "Evolve3 85" })
        {
            var link = new Link { Reply = (q, _) => JabraReply(q, model) };
            var trace = new BatteryReplay.Trace();
            var reading = ReadWire(jabra, new(link, 64, 64), trace, 17);
            Check(reading.Level == 67 && reading.Model == "Jabra " + model && reading.Charging &&
                link.Sends == 4, "Link 390 name and battery are both correlated");
            var c = new BatteryReplay.Collection("jabra", 1, jabra.Vid, jabra.Pid, "Jabra Link 390", 0xFF00, 5,
                64, 64, 0, false, false, InterfaceLabel: "MI_03", ReportIds: "IN[05] OUT[05] FEATURE[]");
            var query = new BatteryReplay.Query("jabra", 1, jabra.Reader, "Charging", reading.Model, 67, trace.Snapshot());
            Check(BatteryReplay.Replay(query, [c]) is { Percent: 67, Charging: true } &&
                BatteryReplay.Replay(query, [c with { Receiver = "other" }]).Percent == null &&
                query.Samples.All(s => s.Hex?.Contains("DEADBEEF") != true), "Jabra collects only known identity and fresh power");
        }
        var mismatchedName = new Link { Reply = (q, sends) => JabraReply(q, sends < 4 ? "Evolve3 75" : "Evolve2 85") };
        var wrongSequence = new Link { Reply = (q, _) => { var b = JabraReply(q, "Evolve3 75"); b[3] ^= 1; return b; } };
        Check(ReadWire(jabra, new(mismatchedName, 64, 64), null, 17).Level < 0 &&
            ReadWire(jabra, new(wrongSequence, 64, 64), null, 17).Level < 0 &&
            !QueryAllowed(jabra, JabraRequest(18, true), 17), "Reject altered pairing and responses for another sequence");
        CheckEndgameDiscovery(endgame, Check);
        return checks;
    }

    private static void CheckEndgameDiscovery(Profile profile, Action<bool, string> check)
    {
        InstanceScope.BeginScan();
        var buckets = new Dictionary<string, HidDiscovery.Bucket>();
        var channels = new List<HidDiscovery.VendorCollectionInfo>();
        foreach (string token in new[] { "A", "B" })
        {
            string path = $@"\\?\hid#vid_3367&pid_1970&mi_01&col01#{token}";
            string instance = InstanceScope.Register(path, [($@"USB\VID_3367&PID_1970\{token}", "usbccgp")]);
            buckets.Add(instance, new()
            {
                Vid = profile.Vid, Pid = profile.Pid, InstanceId = instance, Path = path, Product = "4K Dongle"
            });
            channels.Add(new()
            {
                Vid = profile.Vid, Pid = profile.Pid, Path = path, UsagePage = 0xFF01, Usage = 2, Feature = 64
            });
        }
        string first = buckets.Keys.First();
        int calls = 0;
        ReferenceBatteryProtocol.Reading Query(ExtraDeviceRoutes.Route route, ushort vid, ushort pid, string product,
            IReadOnlyList<HidDiscovery.VendorCollectionInfo> selected, BatteryReplay.Trace trace)
        {
            calls++;
            check(selected.Count == 1 && SelectChannel(profile, InstanceScope.Current, channels) == selected[0],
                "Endgame reads only the collection of the current receiver instance");
            ushort model = InstanceScope.Current == first ? (ushort)0x1984 : (ushort)0;
            var link = new Link { Reply = (q, _) => EndgameReply(q, model) };
            return ReadWire(profile, new(link, 64, 64, 64), trace);
        }
        HidDiscovery.QueryExtraDevices(buckets, channels, true, null, Query);
        check(calls == 0 && buckets.Values.All(b => b.ToDevice() == null), "Safe mode leaves the receiver hidden");
        HidDiscovery.QueryExtraDevices(buckets, channels, false, null, Query);
        check(calls == 2 && buckets[first].ToDevice() is { Name: "Endgame Gear OP1w 4k v2", Kind: DeviceKind.Mouse } &&
            buckets.Values.Count(b => b.ToDevice() != null) == 1, "Only the responding mouse receives a device card");
        InstanceScope.BeginScan();
    }

    private const string RazerWiredHeadsetFamily = "RazerWiredHeadsetPower";

    private static byte[] Reply(Profile p, byte[] q)
    {
        if (p.Family == RazerBoard)
        {
            var r = RazerBatteryFeature.Request(p.Variant, q[8]);
            r[1] = 2; r[10] = q[8] == 0x80 ? (byte)204 : (byte)1; r[89] ^= r[10];
            return r;
        }
        return p.Family switch
        {
            "SavageMousePower" => Packet(p.Input, 0x8B, 67),
            "HyperXPulsefirePower" => Packet(p.Input, 0x51, 0, 0, 3, 67, 1),
            "SteelSeriesAeroxMousePower" => Packet(p.Input, q[1], 4),
            RogBoard => Packet(p.Input, 0x12, 1, 0, 0, 0, 67, 0, 0, 1),
            RazerWiredHeadsetFamily => KrakenFixture(p.Input),
            _ => throw new InvalidOperationException("Unknown test family")
        };
    }

    private static byte[] KrakenFixture(int length)
    {
        var r = Packet(length, 2, 2, 0x60, 0, 0, 0, 5, 0, 0, 0, 0x21, 1, 1, 67);
        for (int i = 0; i < 62; i++) r[62] ^= r[i];
        return r;
    }

    private static byte[] EndgameReply(byte[] request, ushort pid)
    {
        var response = Packet(64, 0xA1, 1);
        if (request[1] == 0x0E)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(response.AsSpan(16), 0x3367);
            BinaryPrimitives.WriteUInt16LittleEndian(response.AsSpan(18), pid);
        }
        else response[16] = 73;
        return response;
    }

    private static byte[] JabraReply(byte[] request, string model)
    {
        bool name = request[5] == 2;
        var reply = Packet(64, 5, 0, 4, request[3], 0xC8, request[5], request[6], 1, 67);
        if (name)
        {
            byte[] text = Encoding.UTF8.GetBytes("Jabra " + model);
            reply[4] = (byte)(0xC0 | (7 + text.Length + 4));
            reply[7] = (byte)text.Length;
            text.CopyTo(reply, 8);
            new byte[] { 0xDE, 0xAD, 0xBE, 0xEF }.CopyTo(reply, 8 + text.Length);
        }
        return reply;
    }

    private sealed class Link : ReferenceBatteryProtocol.ILink, IExpansionOutputReport
    {
        internal Func<byte[], int, byte[]>? Reply;
        private byte[]? pending;
        internal int Sends;
        public long Now { get; private set; }
        public bool Write(byte[] request, int timeout)
        {
            Sends++;
            pending = Reply?.Invoke(request, Sends);
            return true;
        }
        public bool SetOutputReport(byte[] request) => Write(request, 300);
        public bool SetFeature(byte[] request) => Write(request, 300);
        public byte[]? Read(int ms)
        {
            var reply = pending;
            pending = null;
            Now += reply == null ? ms : 1;
            return reply;
        }
        public byte[]? GetFeature(byte id, int size) => Read(1);
        public void Delay(int ms) => Now += ms;
    }
}
