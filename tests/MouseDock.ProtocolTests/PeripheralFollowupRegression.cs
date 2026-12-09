using System.Buffers.Binary;
using System.IO;
using MouseDock.Models;
using MouseDock.Services.Detection;
using static MouseDock.Services.Detection.AdditionalPeripheralPower;
using static MouseDock.Services.Detection.ExpansionFacts;
using Receiver = MouseDock.Services.Detection.HeadsetReceiverPower;
using Arctis = MouseDock.Services.Detection.HeadsetExpansionSteelSeries;

internal static class PeripheralFollowupRegression
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool result, string label)
        {
            if (!result) throw new InvalidOperationException("Peripheral follow-up: " + label);
            checks++;
        }

        ushort[] jblPids = [0x218D, 0x218E, 0x21A7, 0x21A9, 0x2125, 0x2126, 0x213B, 0x213D,
            0x219A, 0x219B, 0x2127, 0x2128, 0x213E, 0x2140];
        (ushort Vid, ushort Pid)[] racePids = [(0x34F0, 0x3210), (0x34F0, 0x5310), (0x3738, 0x0072), (0x0ECB, 0x20D9)];
        ushort[] arctisPids = [0x227E, 0x2206, 0x22A4, 0x2258, 0x22A5, 0x220A, 0x22A7, 0x223A, 0x22A9,
            0x227A, 0x2232, 0x2253, 0x226D, 0x2317];
        int ModelCount(DeviceKind kind) =>
            FollowupProfiles.Where(p => p.Kind == kind).Select(p => p.Model).Distinct().Count();
        Check(ModelCount(DeviceKind.Mouse) == 20 && ModelCount(DeviceKind.Keyboard) == 20 &&
            jblPids.Select(pid => Receiver.Find(0x0ECB, pid).Model).Distinct().Count() + racePids.Length +
            arctisPids.Select(pid => Arctis.Find(0x1038, pid)!.Value.Model).Distinct().Count() == 20,
            "twenty distinct model names per device kind");

        foreach (var p in FollowupProfiles)
        {
            string product = p.Product ?? "Peripheral";
            var route = ExtraDeviceRoutes.Find(p.Vid, p.Pid, product);
            var (page, usage) = Geometry(p);
            int input = p.FeatureOnly ? 8 : p.Output;
            int output = p.FeatureOnly || p.FeatureQuery ? 0 : p.Output;
            int feature = p.FeatureQuery ? p.Output : 0;
            string label = $"MI_{p.Interface ?? 1:X2}/COL_02";
            Check(route?.Reader == p.Reader && route.DiscoveredKind == DeviceKind.Other && route.Kind == p.Kind &&
                route.LiveSampleName == p.Model && route.Transport == (p.Wired ? "USB" : "2.4G") &&
                DeviceRoutes.Find(p.Vid, p.Pid, product)?.Reader == route.Reader && DeviceRoutes.IsKnown(p.Vid, p.Pid, product),
                p.Model + " normal route");
            Check(p.Matches(label, page, usage, input, output, feature) &&
                !p.Matches(label, 0x84, 1, input, output, feature) &&
                (p.Interface == null || !p.Matches("MI_07", page, usage, input, output, feature)),
                p.Model + " unique documented HID geometry");
            var metadata = new ExpansionHidMetadata
            {
                InputSizes = p.FeatureOnly ? new() : new() { [p.InputReport] = p.Input },
                OutputSizes = p.FeatureQuery ? new() : new() { [p.Report] = p.Input },
                FeatureSizes = p.FeatureQuery ? new() { [p.FeatureId] = p.Output - (p.FeatureId == 0 ? 1 : 0) } : new()
            };
            Check(MatchesReports(p, metadata), p.Model + " per-report shape");
            if (p.FeatureQuery) metadata.FeatureSizes[p.FeatureId]--;
            else metadata.InputSizes[p.InputReport]--;
            Check(!MatchesReports(p, metadata), p.Model + " altered report sizes rejected");

            var link = new Fake
            {
                OnSend = (request, mode, self) =>
                {
                    Check(mode == (p.FeatureQuery ? "feature" : "output") && QueryAllowed(p, request, 11),
                        p.Model + " sends only the documented query");
                    var altered = (byte[])request.Clone();
                    altered[^1] ^= 3;
                    Check(!QueryAllowed(p, altered, 11), p.Model + " refuses altered queries");
                    var raw = Fixture(p, request);
                    if (p.FeatureOnly) self.Feature.Enqueue(raw);
                    else { self.Interrupt.Enqueue(request); self.Interrupt.Enqueue(raw); }
                }
            };
            var trace = new BatteryReplay.Trace();
            var bat = ReadWire(p, new(link, p.Input, p.Output, feature), trace, 11);
            int expected = p.Family == RazerBoard ? 80 : p.Family == Urx ? 76 : p.Family == AlienwareBoard ? 37 : 64;
            Check(bat.Model == p.Model && bat.Level == expected && link.Sends == p.Exchanges &&
                bat.IsBatteryEstimated == (p.Family == RazerBoard), p.Model + " valid transaction");
            var reportMap = $"IN[{(p.FeatureOnly ? "" : $"{p.InputReport:X2}")}] " +
                $"OUT[{(p.FeatureQuery ? "" : $"{p.Report:X2}")}] FEATURE[{(p.FeatureQuery ? $"{p.FeatureId:X2}" : "")}]";
            var c = new BatteryReplay.Collection("rx-a", 2, p.Vid, p.Pid, product, page, usage, input, output, feature,
                false, false, InterfaceLabel: label, ReportIds: reportMap);
            var query = new BatteryReplay.Query(c.Receiver, c.Interface, p.Reader, bat.Status.ToString(), bat.Model,
                bat.IsBatteryEstimated ? null : bat.Level, trace.Snapshot());
            Check(BatteryReplay.Replay(query, [c]).Percent == expected &&
                BatteryReplay.Replay(query with { Model = "Other peripheral" }, [c]).Percent == null &&
                BatteryReplay.Replay(query, [c with { Receiver = "rx-b" }]).Percent == null,
                p.Model + " replay binds the profile and physical collection");
            Check(query.Samples.All(x => x.Hex?.Contains("DEADBEEF") != true) &&
                BatteryReplay.Replay(query with { Samples = query.Samples[..^1] }, [c]).Percent == null,
                p.Model + " empty or private trace data");
            var silent = new Fake();
            Check(ReadWire(p, new(silent, p.Input, p.Output, feature), null, 11).Level < 0 && silent.Sends == 1 &&
                silent.Now <= p.WaitMs + 5, p.Model + " bounded timeout");
        }

        foreach (ushort pid in jblPids)
        {
            var p = Receiver.Find(0x0ECB, pid);
            const int size = 64;
            var frame = Packet(size, 0x86, 0, 0xDD, 1, 0, 1, 0xDE, 0xAD, 0xBE, 0xEF, 0, 0x0D, 0, 1, 0, 0xC0);
            var link = new Fake
            {
                OnSend = (query, mode, l) =>
                {
                    Check(mode == "feature" && query.SequenceEqual(Receiver.JblV3Request(size)), p.Model + " reports only battery query");
                    l.Interrupt.Enqueue(Packet(size, 0x86, 0, 0xDD, 1, 0, 1, 0, 0, 0, 0, 0x80, 0x0D, 0, 1, 0, 0xE4));
                    l.Interrupt.Enqueue(frame);
                }
            };
            var route = ExtraDeviceRoutes.Find(0x0ECB, pid, "JBL");
            Check(route is { Kind: DeviceKind.Headset, DiscoveredKind: DeviceKind.Other } &&
                route.LiveSampleName == p.Model && route.Transport == p.Transport, p.Model + " model-specific JBL route");
            var trace = new BatteryReplay.Trace();
            var reading = Receiver.Read(new(link, size, 0, size), p, trace);
            var c = new BatteryReplay.Collection("jbl", 3, 0x0ECB, pid, "JBL", 0xFF12, 1, size, 0, size, false, false,
                ReportIds: "IN[86] OUT[] FEATURE[88]");
            var query = new BatteryReplay.Query("jbl", 3, p.Reader, "Charging", p.Model, 64, trace.Snapshot());
            Check(reading is { Level: 64, Charging: true } && reading.Model == p.Model && link.Sends == 1 &&
                BatteryReplay.Replay(query, [c]) is { Percent: 64, Charging: true } &&
                BatteryReplay.Replay(query, [c with { ReportIds = "IN[86] OUT[] FEATURE[89]" }]).Percent == null &&
                query.Samples.All(s => s.Hex?.Contains("DEADBEEF") != true), p.Model + " JBL fresh response and replay");
            frame[15] = 101;
            Check(Receiver.Decode(p, frame) == null && Receiver.Decode(p, frame[..15]) == null, p.Model + " JBL percentage and length bounds");
        }

        foreach (var (vid, pid) in racePids)
        {
            var p = Receiver.Find(vid, pid);
            var raw = Packet(62, 7, 16, 0x80, 5, 0x5B, 3, 0, 0xD6, 0x0C, 0,
                5, 0x5D, 5, 0, 0xD6, 0x0C, 0, 0, 70);
            var link = new Fake
            {
                CurrentInput = raw,
                OnSend = (query, mode, l) =>
                {
                    Check(mode == "output" && query.SequenceEqual(Receiver.Request(p)), p.Model + " one RACE query to the headset");
                    l.Interrupt.Enqueue(Packet(62, 7, 10, 0x80, raw[3], raw[4], raw[5], raw[6], raw[7], raw[8],
                        raw[9], raw[10], raw[11], raw[12]));
                    l.Interrupt.Enqueue(Packet(62, 7, 6, 0x80, raw[13], raw[14], raw[15], raw[16], raw[17], raw[18]));
                }
            };
            var trace = new BatteryReplay.Trace();
            var reading = Receiver.Read(new(link, 62, 62), p, trace);
            var c = new BatteryReplay.Collection("race", 3, vid, pid, "Headset dongle", 0xFF13, 1, 62, 62, 0,
                false, false, ReportIds: "IN[07] OUT[06] FEATURE[]");
            var query = new BatteryReplay.Query("race", 3, p.Reader, "Online", p.Model, 70, trace.Snapshot());
            Check(reading.Level == 70 && reading.Model == p.Model && !reading.ChargingKnown &&
                BatteryReplay.Replay(query, [c]) is { Percent: 70, Charging: null }, p.Model + " validates fragmented fresh report");
            var stale = new Fake { CurrentInput = raw };
            Check(Receiver.Read(new(stale, 62, 62), p, null).Level < 0, p.Model + " cached report alone is ignored");
        }

        foreach (ushort pid in arctisPids)
        {
            var p = Arctis.Find(0x1038, pid)!.Value;
            var route = ExtraDeviceRoutes.Find(0x1038, pid, "Arctis Receiver");
            Check(route?.LiveSampleName == p.Model && route.DiscoveredKind == DeviceKind.Other, p.Model + " no receiver-only device card");
            var frame = p.BatteryLayout switch
            {
                Arctis.Layout.GameBuds => Packet(64, 0xB0, 0, 0, 3, 3, 75, 64),
                Arctis.Layout.Nova3P => Packet(64, 0xB0, 3, 0, 64, 1),
                Arctis.Layout.Nova7Steps => Packet(64, 0xB0, 3, 2, 3),
                _ => Packet(64, 0xB0, 3, 64, 1)
            };
            var link = new Fake { OnSend = (_, _, l) => l.Interrupt.Enqueue(frame) };
            var trace = new BatteryReplay.Trace();
            var reading = Arctis.Read(new(link, 64, 65), p, trace);
            int level = p.BatteryLayout == Arctis.Layout.Nova7Steps ? 50 : 64;
            var channel = new BatteryReplay.Collection("a", 1, 0x1038, pid, null, 0xFFC0, 1, 65, 65, 0, false, false,
                InterfaceLabel: "MI_03/COL_02", ReportIds: "IN[00] OUT[00] FEATURE[]");
            var query = new BatteryReplay.Query("a", 1, route!.Reader, reading.Status.ToString(), p.Model,
                reading.IsBatteryEstimated ? null : level, trace.Snapshot());
            Check(reading.Level == level && BatteryReplay.Replay(query, [channel]).Percent == level &&
                BatteryReplay.Replay(query, [channel with { InterfaceLabel = "MI_00" }]).Percent == null,
                p.Model + " new live status and collection-bound replay");
            frame[1] = 2; frame[3] = frame[4] = 2;
            Check(Arctis.Decode(p, frame, frame.Length)?.Level == -1, p.Model + " rejects stale level on an offline link");
        }

        Check(Find(0x36B0, 0x3002, "EVO75") == null &&
            Find(0x3770, 0x0300, "Hitscan 8K Dongle") == null &&
            Find(0x2516, 0x01B7, "Cooler Master Mice Dongle") == null,
            "generic VIA and shared mouse receivers stay outside model-specific routes");
        var urx = Find(0x36B0, 0x3002, "URX Core75 Wireless");
        var rawUrx = Packet(32, 8, 0, 7, 76);
        Check(Read(urx, (_, accept) => accept(rawUrx) ? rawUrx : null) is { Level: 76, ChargingKnown: false },
            "URX public sample confirms 76 percent without a charging flag");
        Check(Read(urx, (request, accept) => accept(request[1..]) ? request[1..] : null).Level < 0,
            "URX query echo must not become zero percent");
        VerifyDiscovery(urx, Check);
        VerifyDiscovery(Find(0x258A, 0x2022), Check);
        return checks;
    }

    private static void VerifyDiscovery(Profile profile, Action<bool, string> check)
    {
        InstanceScope.BeginScan();
        var channels = new List<HidDiscovery.VendorCollectionInfo>();
        var buckets = new Dictionary<string, HidDiscovery.Bucket>();
        var (page, usage) = Geometry(profile);
        string product = profile.Product ?? "Receiver";
        int input = profile.FeatureOnly ? 8 : profile.Output;
        int output = profile.FeatureOnly ? 0 : profile.Output;
        int feature = profile.FeatureOnly ? profile.Output : 0;
        foreach (string suffix in new[] { "one", "two" })
        {
            string id = $"VID_{profile.Vid:X4}&PID_{profile.Pid:X4}";
            string path = $@"\\?\hid#{id}&mi_{profile.Interface:X2}&col02#{suffix}";
            string instance = InstanceScope.Register(path, [($@"USB\{id}\{suffix}", "usbccgp")]);
            channels.Add(new()
            {
                Path = path, Vid = profile.Vid, Pid = profile.Pid, Product = product, UsagePage = page, Usage = usage,
                Input = (ushort)input, Output = (ushort)output, Feature = (ushort)feature
            });
            buckets.Add(instance, new() { Path = path, InstanceId = instance, Vid = profile.Vid, Pid = profile.Pid, Product = product });
        }
        string first = buckets.Keys.First();
        check(SelectChannel(profile, first, channels) == channels[0] &&
            SelectChannel(profile, first, [channels[0], channels[0]]) == null, profile.Model + " unique physical receiver");
        int reads = 0;
        ReferenceBatteryProtocol.Reading Scan(ExtraDeviceRoutes.Route _route, ushort _vid, ushort _pid, string _product,
            IReadOnlyList<HidDiscovery.VendorCollectionInfo> selected, BatteryReplay.Trace trace)
        {
            reads++;
            check(selected.Count == 1 && SelectChannel(profile, InstanceScope.Current, selected) == selected[0],
                profile.Model + " scopes normal discovery");
            if (InstanceScope.Current != first) return ReferenceBatteryProtocol.Reading.Failed("No reply");
            var fake = new Fake
            {
                OnSend = (tx, _, self) =>
                {
                    if (profile.FeatureOnly) self.Feature.Enqueue(Fixture(profile, tx));
                    else self.Interrupt.Enqueue(Fixture(profile, tx));
                }
            };
            return ReadWire(profile, new(fake, profile.Input, profile.Output, feature), trace);
        }
        HidDiscovery.QueryExtraDevices(buckets, channels, true, null, Scan);
        check(reads == 0 && buckets.Values.All(x => x.ToDevice() == null), profile.Model + " safe mode blocks I/O");
        HidDiscovery.QueryExtraDevices(buckets, channels, false, null, Scan);
        var device = buckets[first].ToDevice();
        check(reads == 2 && device?.Name == profile.Model && device?.Kind == profile.Kind &&
            buckets.Values.Count(x => x.ToDevice() != null) == 1, profile.Model + " offline receiver never creates a second card");
        InstanceScope.BeginScan();
    }

    private static (ushort, ushort) Geometry(Profile p) => p.Family switch
    {
        Compx => (0xFF02, 2), Sinowealth => (0xFFFF, 0), RkMg6 => (p.Wired ? (ushort)0xFFF2 : (ushort)0xFF00, 1),
        CherryM50 => (0xFFA0, 2), CoolerMaster => (0xFF0A, 1), Urx => (0xFF60, 0x61),
        RazerBoard or AlienwareBoard or RogBoard => (0xFF00, 1), DareuBoard => (0x000C, 1),
        SxsPad => (0xFF01, 1), AjazzBoard => (0xFF68, 0x61), Evision => (0xFF1C, 0x92),
        _ => throw new ArgumentOutOfRangeException(nameof(p))
    };

    private static byte[] Fixture(Profile p, byte[] request)
    {
        var raw = p.Family switch
        {
            Compx when request[1] == 3 => Packet(p.Input, 8, 3, 0, 0, 0, 1, 1),
            Compx => Packet(p.Input, 8, 4, 0, 0, 0, 2, 64, 0, 0x0F, 0x04),
            Sinowealth => Packet(p.Input, 0, 0xA1, 0, 2, 2, 0, 0x83, 0, 64),
            RkMg6 => Packet(p.Input, 1, 1, 2, 0x10, 0, 0, 64),
            CherryM50 => Packet(p.Input, 0xA1, 2, 4, 1, 0x18, 0, 2, 0x11),
            CoolerMaster => Packet(p.Input, 0x47, 0x81, 0x50),
            Urx => Packet(p.Input, 8, 0, 7, 76),
            RazerBoard => (byte[])request.Clone(),
            DareuBoard => Packet(p.Input, 0x0A, 2, 4, 7, 0x80, 0, 0, 1, 64, 100),
            SxsPad => Packet(p.Input, 6, 0, 1, 0x81, request[4], 0, 0, 0, 3, 1, 0xC0),
            AlienwareBoard => Packet(p.Input, 0x0E, 0xA1, 37, 4),
            AjazzBoard => Packet(p.Input, 0x55, 0x10),
            RogBoard => Packet(p.Input, 0x12, 1),
            Evision => Packet(p.Input, 4, request[1], request[2], 0x1A, 0, 0, 0, 0, 64, 2),
            _ => throw new ArgumentOutOfRangeException(nameof(p))
        };
        if (p.Family != RazerBoard) BinaryPrimitives.WriteUInt32BigEndian(raw.AsSpan(raw.Length - 5), 0xDEADBEEF);
        switch (p.Family)
        {
            case Compx: raw[^1] = CompxMouseBattery.ChecksumFor(raw.AsSpan(0, 16)); break;
            case CherryM50: raw[20] = 2; raw[21] = 0x25; raw[22] = 64; break;
            case CoolerMaster: raw[10] = 64; break;
            case RogBoard: raw[p.Variant] = 64; break;
            case AjazzBoard: BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(12), 0x80390C45); raw[25] = 64; break;
            case RazerBoard:
                raw[1] = 2; raw[10] = request[8] == 0x80 ? (byte)204 : (byte)1; raw[89] ^= raw[10]; break;
        }
        return raw;
    }

    private sealed class Fake : ReferenceBatteryProtocol.ILink, IExpansionInputReport
    {
        internal readonly Queue<byte[]> Feature = new();
        internal readonly Queue<byte[]> Interrupt = new();
        internal byte[]? CurrentInput;
        internal Action<byte[], string, Fake>? OnSend;
        internal int Sends;
        public long Now { get; private set; }
        public bool Write(byte[] request, int timeout) { Sends++; OnSend?.Invoke(request, "output", this); return true; }
        public bool SetFeature(byte[] request) { Sends++; OnSend?.Invoke(request, "feature", this); return true; }
        public byte[]? Read(int ms)
        {
            if (Interrupt.TryDequeue(out var raw)) return raw;
            Now += ms;
            return null;
        }
        public byte[]? GetFeature(byte id, int size) => Feature.TryDequeue(out var raw) ? raw : null;
        public byte[]? GetInputReport(byte id) => CurrentInput;
        public void Delay(int ms) => Now += ms;
    }
}
