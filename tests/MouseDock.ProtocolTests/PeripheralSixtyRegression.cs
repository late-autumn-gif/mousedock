using System.Buffers.Binary;
using MouseDock.Models;
using MouseDock.Services.Detection;
using static MouseDock.Services.Detection.AdditionalPeripheralPower;
using static MouseDock.Services.Detection.ExpansionFacts;
using Headset = MouseDock.Services.Detection.HeadsetReceiverPower;
using State = MouseDock.Services.Detection.ReferenceBatteryProtocol.State;

internal static class PeripheralSixtyRegression
{
    internal static int Run()
    {
        int assertions = 0;
        void Check(bool valid, string label)
        {
            if (!valid) throw new InvalidOperationException("Sixty peripheral models: " + label);
            assertions++;
        }

        (ushort Vid, ushort Pid)[] separateHeadsets =
            [(0x3329, 0x4B18), (0x3329, 0x4B28), (0x3329, 0x4B29), (0x0B05, 0x18D6), (0x0B05, 0x194F)];
        int Models(DeviceKind kind) => BatchProfiles.Where(p => p.Kind == kind).Select(p => p.Model).Distinct().Count();
        Check(Models(DeviceKind.Mouse) == 20 && Models(DeviceKind.Keyboard) == 20 &&
            Models(DeviceKind.Headset) + separateHeadsets.Length == 20, "20 distinct models per category");

        foreach (var p in BatchProfiles)
        {
            string product = p.Product ?? "USB test descriptor";
            string label = p.Interface is { } mi ? $"MI_{mi:X2}/COL_02" : "MI_00/COL_02";
            var (page, usage) = Geometry(p);
            var route = ExtraDeviceRoutes.Find(p.Vid, p.Pid, product);
            Check(route?.Kind == p.Kind && route.Reader == p.Reader &&
                route.Transport == (p.Wired ? "USB" : "2.4G") && route.LiveSampleName == p.Model &&
                DeviceRoutes.Find(p.Vid, p.Pid, product)?.Reader == p.Reader &&
                DeviceRoutes.IsKnown(p.Vid, p.Pid, product), p.Model + " entry point route");
            Check(p.Matches(label, page, usage, p.Output, p.Output, 0) &&
                !p.Matches(label, page, usage, p.Output - 1, p.Output, 0) &&
                !p.Matches(label, (ushort)(page ^ 0x10), usage, p.Output, p.Output, 0),
                p.Model + " HID collection geometry");
            var metadata = new ExpansionHidMetadata
            {
                InputSizes = new() { [p.InputReport] = p.Input }, OutputSizes = new() { [p.Report] = p.Input },
                FeatureSizes = new()
            };
            Check(MatchesReports(p, metadata), p.Model + " requires the report ID and exact length");
            metadata.InputSizes[p.InputReport]--;
            Check(!MatchesReports(p, metadata), p.Model + " rejects shortened descriptor");
            if (p.Product != null)
                Check(!p.MatchesProduct("Wireless Gaming Keyboard"), p.Model + " rejects generic identity on shared USB IDs");

            var link = new Link();
            link.Response = request =>
            {
                Check(QueryAllowed(p, request, 11), p.Model + " sends whitelisted query");
                var foreign = (byte[])request.Clone();
                foreign[^1] ^= 1;
                Check(!QueryAllowed(p, foreign, 11), p.Model + " blocks altered output");
                return Fixture(p, request);
            };
            var trace = new BatteryReplay.Trace();
            var reading = ReadWire(p, new(link, p.Input, p.Output), trace, 11);
            int expected = p.Family == G533 ? 50 : 63;
            Check(reading.Level == expected && reading.Model == p.Model && link.Sends == p.Exchanges,
                p.Model + " live frame transaction");
            var samples = trace.Snapshot();
            var collection = new BatteryReplay.Collection("r1", 7, p.Vid, p.Pid, product, page, usage,
                p.Output, p.Output, 0, false, false, InterfaceLabel: label,
                ReportIds: p.Family == Kc2 ? "IN[B4,B6] OUT[B3,B5] FEATURE[]" :
                    $"IN[{p.InputReport:X2}] OUT[{p.Report:X2}] FEATURE[]");
            var query = new BatteryReplay.Query("r1", 7, p.Reader, reading.Status.ToString(), p.Model,
                reading.IsBatteryEstimated ? null : expected, samples);
            var replay = BatteryReplay.Replay(query, [collection]);
            Check(replay.Percent == expected && replay.Model == p.Model &&
                replay.ValueKind == (reading.IsBatteryEstimated ? "captured-estimated" : "captured-redacted") &&
                samples.All(sample => sample.Hex?.Contains("DEADBEEF") != true), p.Model + " replay and private bytes removed");
            Check(BatteryReplay.Replay(query, [collection with { Receiver = "r2" }]).Percent == null &&
                BatteryReplay.Replay(query, [collection, collection]).Percent == null &&
                BatteryReplay.Replay(query with { Samples = samples[..^1] }, [collection]).Percent == null &&
                BatteryReplay.Replay(query with { ObservedPercent = 101 }, [collection]).Percent == null,
                p.Model + " replay rejects mixed instances and invalid evidence");

            var unrelated = new Link { Response = request => Fixture(p, request)[..^1] };
            Check(ReadWire(p, new(unrelated, p.Input, p.Output), null, 11).Level < 0 &&
                unrelated.Sends == 1 && unrelated.Now <= p.WaitMs + 5, p.Model + " truncated replies time out");
        }

        foreach (var (vid, pid) in separateHeadsets)
        {
            var p = Headset.Find(vid, pid);
            var route = ExtraDeviceRoutes.Find(vid, pid, p.Product);
            Check(route?.Kind == DeviceKind.Headset && route.LiveSampleName == p.Model &&
                route.Reader == p.Reader && route.Transport == "2.4G", p.Model + " entry point route");
            var trace = new BatteryReplay.Trace();
            var link = new Link();
            int level;
            if (p.IsStrixGo)
            {
                level = 50;
                var cached = Packet(64, 0xFF, 1, 5, 0xFE);
                var live = Packet(64, 0xFF, 0x1B, 5, 0xFE, 0x12, 4, 0x1F, 0x14, 1, 3, 5, 0xA0, 0x0E, 0xDE, 0xAD, 0xBE, 0xEF);
                link.Features.Enqueue(cached);
                link.Features.Enqueue(live);
                Check(Headset.Decode(p, cached[..13]) == null &&
                    Headset.Decode(p, live[..13]) is { Level: 50, IsBatteryEstimated: true }, p.Model + " excludes stale feature copy");
            }
            else
            {
                level = 63;
                link.Response = _ =>
                {
                    link.Current.Enqueue(Packet(62, 7, 16, 0x80, 5, 0x5B, 3, 0, 0xD6, 0x0C, 0,
                        5, 0x5D, 5, 0, 0xD6, 0x0C, 0, 0, 63, 0xDE, 0xAD, 0xBE, 0xEF));
                    return null;
                };
                Check(!p.Matches("MI_00/COL_02", "Audeze Maxwell Dongle", 0xFF13, 1, 62, 62, 0),
                    p.Model + " disconnected dongle descriptor rejected");
            }
            var reading = Headset.Read(new(link, p.Input ?? 0, p.Output ?? 0, p.Feature ?? 0), p, trace);
            Check(reading.Level == level && reading.Model == p.Model, p.Model + " live headset reading");
            string reports = p.IsStrixGo ? "IN[] OUT[] FEATURE[FF]" : "IN[07] OUT[06] FEATURE[]";
            var channel = new BatteryReplay.Collection("r1", 2, vid, pid, p.Product, p.Page!.Value, p.Usage,
                p.Input ?? 0, p.Output ?? 0, p.Feature ?? 0, false, false, InterfaceLabel: p.Interface, ReportIds: reports);
            var samples = trace.Snapshot();
            var q = new BatteryReplay.Query("r1", 2, p.Reader, reading.Status.ToString(), p.Model,
                reading.IsBatteryEstimated ? null : level, samples);
            Check(BatteryReplay.Replay(q, [channel]).Percent == level &&
                BatteryReplay.Replay(q with { Model = "Another headset" }, [channel]).Percent == null &&
                samples.All(s => s.Hex?.Contains("DEADBEEF") != true), p.Model + " scoped headset replay");
        }

        var turbo = Find(0x391D, 0x1A20);
        var real = Convert.FromHexString("B40600222262900178054006080700199106040A3F10A400000000BB0000010404040404040404040410A4010001020304050705FF0197010000060000DB0100");
        for (int level = 0; level <= 101; level++)
        {
            real[20] = (byte)(level | 0x80);
            var result = Read(turbo, (_, match) => match(real) ? real : null);
            Check(result.Level == (level is >= 1 and <= 100 ? level : -1) && !result.ChargingKnown,
                "KC2 percent masks power bit and rejects zero/stale or out-of-range");
        }
        var bragi = Find(0x1B1C, 0x0A6B);
        foreach (bool drop in new[] { false, true })
        {
            int ids = 0;
            var reading = Read(bragi, (request, match) =>
            {
                var response = Fixture(bragi, request);
                if (request[3] == 0x12 && (!drop || ++ids > 2))
                    BinaryPrimitives.WriteUInt32LittleEndian(response.AsSpan(4), 0x1B5E);
                return match(response) ? response : null;
            });
            Check(reading.Level == -1, "Bragi rejects paired Harpoon or changed identity");
        }
        var caps = new byte[144];
        caps[2] = 0xB4; caps[4] = 2; caps[18] = 8; caps[20] = 63;
        caps[74] = 0xB6; caps[76] = 2; caps[90] = 8; caps[92] = 20;
        var proven = VendorProtocol.NumberedByteArraySizes(caps, 2, 64);
        Check(proven.Count == 1 && proven[0xB4] == 64, "Windows maximum length does not certify the shorter report");
        caps[74] = 0xB4;
        Check(VendorProtocol.NumberedByteArraySizes(caps, 2, 64).Count == 0, "duplicate descriptor entries cannot prove length");
        Check(Find(0x320F, 0x5055, "Rainy75") == null && Find(0x1A2C, 0x8FFF) == null &&
            Find(0x19F5, 0x2620, "2.4G Receiver") == null && Find(0x38A6, 0x001A) == null,
            "ambiguous receiver identities remain unclaimed");
        Check(Find(0x320F, 0x5055, "VXE V75 Pro")?.Model == "VXE V75 Pro" &&
            Find(0x0C45, 0xFEFE, "Wireless Gaming Keyboard") == null &&
            Find(0x342D, 0xE411, "ONIONITE87_2.4G")?.Family == Gsky &&
            Find(0x342D, 0xE411, "RSQ_20055_2.4G")?.Family == Alumix,
            "shared catalog keeps existing route isolated from the newly supported models");
        CheckDiscovery(turbo, Check);
        CheckDiscovery(Find(0x0C45, 0xFEFE, "X66 2.4G"), Check);
        CheckDiscovery(Find(0x38A6, 0x0025), Check);
        return assertions;
    }

    private static void CheckDiscovery(Profile profile, Action<bool, string> check)
    {
        InstanceScope.BeginScan();
        var buckets = new Dictionary<string, HidDiscovery.Bucket>();
        var channels = new List<HidDiscovery.VendorCollectionInfo>();
        var (page, usage) = Geometry(profile);
        string product = profile.Product ?? "Wireless receiver";
        foreach (string suffix in new[] { "first", "second" })
        {
            string usbId = $"VID_{profile.Vid:X4}&PID_{profile.Pid:X4}";
            string path = $@"\\?\hid#{usbId}&mi_{profile.Interface ?? 1:X2}&col02#{suffix}";
            string instance = InstanceScope.Register(path, [($@"USB\{usbId}\{suffix}", "usbccgp")]);
            channels.Add(new()
            {
                Path = path, Vid = profile.Vid, Pid = profile.Pid, Product = product, UsagePage = page, Usage = usage,
                Input = (ushort)profile.Output, Output = (ushort)profile.Output
            });
            buckets.Add(instance, new()
            {
                InstanceId = instance, Path = path, Vid = profile.Vid, Pid = profile.Pid, Product = product
            });
        }

        string first = buckets.Keys.First();
        check(SelectChannel(profile, first, channels) == channels[0] &&
            SelectChannel(profile, first, [channels[0], channels[0]]) == null, profile.Model + " physical instance isolation");
        int queried = 0;
        ReferenceBatteryProtocol.Reading ReadScoped(ExtraDeviceRoutes.Route _, ushort vid, ushort pid, string _product,
            IReadOnlyList<HidDiscovery.VendorCollectionInfo> selected, BatteryReplay.Trace trace)
        {
            queried++;
            check(selected.Count == 1 && SelectChannel(profile, InstanceScope.Current, selected) == selected[0],
                profile.Model + " normal discovery passes one HID parent");
            var link = new Link { Response = InstanceScope.Current == first ? tx => Fixture(profile, tx) : null };
            return ReadWire(profile, new(link, profile.Input, profile.Output), trace);
        }

        HidDiscovery.QueryExtraDevices(buckets, channels, true, null, ReadScoped);
        check(queried == 0 && buckets.Values.All(b => b.ToDevice() == null), profile.Model + " safe mode sends zero queries");
        HidDiscovery.QueryExtraDevices(buckets, channels, false, null, ReadScoped);
        var displayed = buckets[first].ToDevice();
        check(queried == 2 && displayed?.Name == profile.Model && displayed.Kind == profile.Kind && displayed.Level == 63 &&
            buckets.Values.Count(b => b.ToDevice() != null) == 1, profile.Model + " silent dongle does not appear as a device");
        InstanceScope.BeginScan();
    }

    private static (ushort, ushort) Geometry(Profile p) => p.Family switch
    {
        Compx or Semico or HecateWired => (0xFF02, 2), Kc2 => (0xFFC1, 1),
        CherryK63 or Evision => (0xFF1C, 0x92), NuPhyIo => (1, 0),
        RainyV2 or Alumix or Ganss or Sonix => (0xFF60, 0x61), Aula55 or Xiberia55 => (0xFF90, 1),
        RazerMediaTek => (0xFF14, 1), BragiHeadset => (0xFF42, 1),
        G533 => (0xFF43, 0x0202), EposWired => (0xFFFF, 1),
        _ => throw new ArgumentOutOfRangeException(nameof(p))
    };

    private static byte[] Fixture(Profile p, byte[] tx)
    {
        byte[] r = p.Family switch
        {
            Compx when tx[1] == 3 => Packet(17, 8, 3, 0, 0, 0, 1, 1),
            Compx => Packet(17, 8, 4, 0, 0, 0, 2, 63, 0, 0x0F, 0x44),
            Kc2 => Packet(64, 0xB4, 6),
            Evision => Packet(64, 4, tx[1], tx[2], 0x1A, 0, 0, 0, 0, 63, 2),
            CherryK63 => Packet(64, 4, 0, 0, tx[3], 6, 0, 0, 0, tx[3] == 0xAA ? (byte)0xFF : (byte)63, 1),
            NuPhyIo when tx[2] == 4 => Packet(64, 0xAA, 4, 0, 0, 0, 0, 0, 0, 3),
            NuPhyIo => Packet(64, 0xAA, 5, 0, 0, 1, tx[6], tx[7], 0, 63),
            Alumix => Packet(33, 7, 5, 0xA1, 1, 0x0A, 7, 0x8B, 0, 0, 63),
            Ganss => Packet(32, 0x55, 0x10, 0x18),
            Sonix => Packet(32, 0x20, 1, 0, 63),
            Semico => Packet(64, 0xAA, 0x55, 0xCC, 0x33, 0x0E, 63, 1),
            RainyV2 => Packet(256, 0xBE, 0xBB, 6, 63, 2, 0xED),
            Aula55 => Packet(64, 0x55, 0x65, 63, 3),
            Xiberia55 => Packet(64, 0x55, 0x65, 0, 63),
            HecateWired => Packet(64, 0xE0, 0x35, 0xBB, 7, 0, 1, 63, 1),
            RazerMediaTek => Packet(64, 2, 2, 0x60, 0, 0, 0, 5, 0, p.Variant == 0 ? (byte)0x80 : (byte)0,
                0x80, tx[10], 1, 1, tx[10] == 0x2A ? (byte)1 : (byte)63),
            BragiHeadset => Packet(64, p.InputReport, (byte)(tx[1] - 8), 2),
            EposWired => Packet(107, 1, 0xEB, 0xFE, 1, 0, 4, 0, 0, 0, 6, 0, 0, 0, 0x12, 0, 3, 0, 63, 0),
            G533 => Packet(20, 0x11, 0xFF, 7, 1, 0x0F, 0x0A, 3),
            _ => throw new ArgumentOutOfRangeException(nameof(p))
        };
        new byte[] { 0xDE, 0xAD, 0xBE, 0xEF }.CopyTo(r, r.Length - 5);
        if (p.Family == Compx) r[^1] = CompxMouseBattery.ChecksumFor(r.AsSpan(0, 16));
        if (p.Family == Kc2) r[20] = 0xBF;
        if (p.Family == Ganss) { r[25] = 63; r[26] = 2; }
        if (p.Family == EposWired) r[11] = HeadsetExpansionEpos.Crc(r.AsSpan(13, 6));
        if (p.Family == NuPhyIo)
        {
            byte sum = 0;
            foreach (byte b in r.AsSpan(4)) sum = unchecked((byte)(sum + b));
            r[3] = sum;
        }
        if (p.Family == RazerMediaTek)
        {
            for (int i = p.Variant == 0 ? 1 : 0; i < 62; i++) r[62] ^= r[i];
            // 清理测试尾部注入，避免覆盖真实校验字节。
            r[62] ^= 0xEF;
        }
        if (p.Family == BragiHeadset)
        {
            uint id = p.Pid switch { 0x0A64 => 0x0A63u, 0x0A3E => 0x0A3Cu, 0x0A42 => 0x0A41u, 0x0A6B => 0x0A69u, _ => 0x0A96u };
            BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(4), tx[3] switch { 0x36 => 2u, 0x12 => id, 0x0F => 630u, _ => 1u });
        }
        return r;
    }

    private sealed class Link : ReferenceBatteryProtocol.ILink, IExpansionOutputReport, IExpansionInputReport
    {
        private readonly Queue<byte[]> queue = new();
        internal readonly Queue<byte[]> Current = new();
        internal readonly Queue<byte[]> Features = new();
        internal Func<byte[], byte[]?>? Response;
        internal int Sends;
        public long Now { get; private set; }
        public byte[]? Read(int timeout)
        {
            if (queue.TryDequeue(out var raw)) return raw;
            Now += timeout;
            return null;
        }
        public bool Write(byte[] request, int timeout)
        {
            Sends++;
            queue.Enqueue(request);
            var response = Response?.Invoke(request);
            if (response != null) queue.Enqueue(response);
            return true;
        }
        public bool SetOutputReport(byte[] request) => Write(request, 0);
        public byte[] GetInputReport(byte reportId) =>
            Current.TryDequeue(out var raw) ? raw : Packet(62, reportId);
        public bool SetFeature(byte[] request) => true;
        public byte[]? GetFeature(byte reportId, int length) => Features.TryDequeue(out var raw) ? raw : null;
        public void Delay(int ms) => Now += ms;
    }
}
