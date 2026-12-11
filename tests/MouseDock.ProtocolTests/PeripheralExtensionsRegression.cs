using System.IO;
using MouseDock.Models;
using MouseDock.Services.Detection;
using static MouseDock.Services.Detection.AdditionalPeripheralPower;
using static MouseDock.Services.Detection.ExpansionFacts;

internal static class PeripheralExtensionsRegression
{
    internal static int Run()
    {
        int count = 0;
        void Check(bool passed, string detail)
        {
            if (!passed) throw new InvalidOperationException("Peripheral extensions: " + detail);
            count++;
        }

        foreach (var p in LatestProfiles)
        {
            string label = $"MI_{p.Interface ?? 1:X2}/COL_01";
            var (page, usage) = Geometry(p);
            int input = p.FeatureOnly ? 8 : p.Output;
            int output = p.FeatureOnly ? 0 : p.Output;
            int feature = p.FeatureOnly ? p.Output : 0;
            string product = p.Product ?? "HID product";
            var route = ExtraDeviceRoutes.Find(p.Vid, p.Pid, product);
            Check(route?.LiveSampleName == p.Model && route.Kind == p.Kind && route.DiscoveredKind == DeviceKind.Other &&
                route.Transport == (p.Wired ? "USB" : "2.4G") &&
                DeviceRoutes.Find(p.Vid, p.Pid, product)?.Reader == p.Reader, p.Model + " exact application route");
            Check(p.Matches(label, page, usage, input, output, feature) &&
                !p.Matches(label, 0x84, usage, input, output, feature) &&
                (p.Interface == null || !p.Matches("MI_07", page, usage, input, output, feature)), p.Model + " HID gates");
            if (p.Product != null)
                Check(Find(p.Vid, p.Pid, "Other HID product") == null, p.Model + " product is required");
            var metadata = new ExpansionHidMetadata
            {
                InputSizes = p.FeatureOnly ? new() : new() { [p.InputReport] = p.Input },
                OutputSizes = p.FeatureOnly ? new() : new() { [p.Report] = p.Input },
                FeatureSizes = p.FeatureOnly ? new() { [p.FeatureId] = feature - (p.FeatureId == 0 ? 1 : 0) } : new()
            };
            Check(MatchesReports(p, metadata), p.Model + " report lengths");
            if (p.FeatureOnly) metadata.FeatureSizes.Clear();
            else metadata.InputSizes.Clear();
            Check(!MatchesReports(p, metadata), p.Model + " report proof is mandatory");

            var link = new Link
            {
                Reply = request =>
                {
                    Check(QueryAllowed(p, request), p.Model + " read-only command");
                    var altered = (byte[])request.Clone();
                    altered[^2] ^= 1;
                    Check(!QueryAllowed(p, altered), p.Model + " altered command refused");
                    return Fixture(p, request);
                }
            };
            var trace = new BatteryReplay.Trace();
            var read = ReadWire(p, new(link, p.Input, p.Output, feature), trace);
            int expected = p.Family == RazerBoard ? 80 : p.Pid == 0x2712 ? 16 : 64;
            Check(read.Level == expected && read.Model == p.Model && read.MouseTypeConfirmed == (p.Kind == DeviceKind.Mouse) &&
                link.Sends == p.Exchanges && read.IsBatteryEstimated == (p.Family is RazerBoard or NuPhyIo),
                p.Model + " accepted transaction");
            bool? charging = p.Family == RazerBoard || p.Family == NuPhyIo ||
                p.Pid is 0x1B82 or 0x1E6B or 0x0746 or 0x0747 or 0x4E9D or 0x4EC0 ? true :
                p.Pid == 0x600D ? false : null;
            Check(read.ChargingKnown == charging.HasValue && read.Charging == (charging == true),
                p.Model + " charging semantics");
            string reports = p.FeatureOnly ? $"IN[] OUT[] FEATURE[{p.FeatureId:X2}]" :
                $"IN[{p.InputReport:X2}] OUT[{p.Report:X2}] FEATURE[]";
            var c = new BatteryReplay.Collection("unit-a", 2, p.Vid, p.Pid, product, page, usage, input, output,
                feature, false, false, InterfaceLabel: label, ReportIds: reports);
            var query = new BatteryReplay.Query(c.Receiver, c.Interface, p.Reader, read.Status.ToString(), read.Model,
                read.IsBatteryEstimated ? null : read.Level, trace.Snapshot());
            Check(BatteryReplay.Replay(query, [c]) is { } replay && replay.Percent == expected &&
                replay.Charging == charging && replay.Model == read.Model &&
                BatteryReplay.Replay(query, [c with { Receiver = "unit-b" }]).Percent == null &&
                query.Samples.All(sample => sample.Hex?.Contains("DEADBEEF") != true), p.Model + " redacted instance replay");

            var silent = new Link();
            Check(ReadWire(p, new(silent, p.Input, p.Output, feature), null).Level < 0 &&
                silent.Sends == 1 && silent.Now <= p.WaitMs + 5, p.Model + " timeout does not preserve a read");
            var bad = new Link { Reply = request => Fixture(p, request)[..^1] };
            Check(ReadWire(p, new(bad, p.Input, p.Output, feature), null).Level < 0, p.Model + " short replies are rejected");
        }

        var orbital = Find(0x1915, 0x0746);
        var alienware = Find(0x0461, 0x4EC0);
        var onBattery = Packet(64, 0xC0, 0x0A, 0x04, 0, 1, 0x46, 0, 0, 0xF1, 2, 0x42);
        var chargingFrame = Packet(64, 0xC0, 0x0A, 0x04, 0, 1, 0x46, 1, 0, 0xE2, 2, 0x43);
        var notReady = Packet(64, 0xC0, 0x0A, 0x03, 0, 1, 0xFA, 3);
        Check(ReadWire(alienware, new(new Link { Reply = _ => onBattery }, 64, 65), null) is
            { Level: 66, ChargingKnown: true, Charging: false } &&
            ReadWire(alienware, new(new Link { Reply = _ => chargingFrame }, 64, 65), null) is
            { Level: 67, ChargingKnown: true, Charging: true }, "AW610M published hardware reports");
        Check(ReadWire(alienware, new(new Link { Reply = _ => notReady }, 64, 65), null).Level < 0,
            "AW610M not-ready does not publish a level");
        Check(!alienware.Matches("MI_02/COL_01", 0xFF00, 1, 65, 65, 65),
            "AW610M never opens an unrelated Feature collection");
        byte[] captured = Packet(64, 0x41, 0, 0x8E, 1, 0, 0, 0x3F, 0, 0, 3, 6, 0, 0, 0, 0xFF, 8, 7);
        captured[^1] = 0x7B;
        var orbitalLink = new Link { Reply = _ => captured };
        Check(ReadWire(orbital, new(orbitalLink, 64, 65), null) is { Level: 63, ChargingKnown: true, Charging: false },
            "Pathfinder published receiver report decodes at 63 percent");
        captured[^1] ^= 1;
        Check(ReadWire(orbital, new(orbitalLink, 64, 65), null).Level < 0, "Nordic checksum is required");
        var aula = Find(0x38A6, 0x2712);
        var wrongBoard = new Link { Reply = q => { var raw = Fixture(aula, q); raw[14] = 0x3B; return raw; } };
        Check(ReadWire(aula, new(wrongBoard, 64, 65), null).Level < 0, "F87 cannot publish another board's reading");
        var vgn = Find(0x391D, 0x1A03);
        var unlinkedVgn = new Link { Reply = q => { var raw = Fixture(vgn, q); raw[9] = 1; return raw; } };
        Check(ReadWire(vgn, new(unlinkedVgn, 64, 65), null).Level < 0, "VGN receiver alone supplies no reading");
        var cetra = Find(0x0B05, 0x1CAC);
        var caseOnly = new Link { Reply = _ => Packet(64, 0xCC, 0x12, 0x12, 0, 0, 0, 0, 92) };
        Check(ReadWire(cetra, new(caseOnly, 64, 64), null).Level < 0, "Cetra case cannot supply a headset reading");
        Check(Find(0x1915, 0x0723) == null && Find(0x3151, 0x5006) == null &&
            Find(0x3554, 0xF523, "8K receiver") == null &&
            ExtraDeviceRoutes.Find(0x0C45, 0xFEFC, "AULA F87ProV2C Dongle")?.Reader != aula.Reader,
            "Ambiguous receivers and the existing F87 wireless path retain their routing.");

        InstanceScope.BeginScan();
        var a = Channel(vgn, "a");
        var b = Channel(vgn, "b");
        string first = InstanceScope.Register(a.Path, [(@"USB\VID_391D&PID_1A03\A", "usbccgp")]);
        string second = InstanceScope.Register(b.Path, [(@"USB\VID_391D&PID_1A03\B", "usbccgp")]);
        Check(first != second && SelectChannel(vgn, first, [a, b]) == a &&
            SelectChannel(vgn, second, [a, b]) == b, "Same-model physical receivers are isolated.");
        var buckets = new Dictionary<string, HidDiscovery.Bucket>
        {
            [first] = new() { Vid = a.Vid, Pid = a.Pid, InstanceId = first, Path = a.Path, Product = "2.4G Receiver" },
            [second] = new() { Vid = b.Vid, Pid = b.Pid, InstanceId = second, Path = b.Path, Product = "2.4G Receiver" }
        };
        int calls = 0;
        ReferenceBatteryProtocol.Reading Query(ExtraDeviceRoutes.Route route, ushort vid, ushort pid, string product,
            IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels, BatteryReplay.Trace trace)
        {
            calls++;
            Check(channels.Count == 1 && SelectChannel(vgn, InstanceScope.Current, channels) == channels[0],
                "Discovery passes only the current receiver to the battery reader.");
            var link = new Link { Reply = InstanceScope.Current == first ? request => Fixture(vgn, request) : null };
            return ReadWire(vgn, new(link, vgn.Input, vgn.Output), trace);
        }
        HidDiscovery.QueryExtraDevices(buckets, [a, b], true, null, Query);
        Check(calls == 0 && buckets.Values.All(bucket => bucket.ToDevice() == null), "Safe mode issues no vendor query.");
        HidDiscovery.QueryExtraDevices(buckets, [a, b], false, null, Query);
        Check(calls == 2 && buckets[first].ToDevice() is { Kind: DeviceKind.Mouse, Name: "VGN Dragonfly 3 Pro", Level: 64 } &&
            buckets[second].ToDevice() == null, "Only the receiver with a fresh response produces a named mouse card.");
        InstanceScope.BeginScan();
        return count;
    }

    private static HidDiscovery.VendorCollectionInfo Channel(Profile p, string suffix) =>
        new() { Path = $"test&mi_01#{suffix}", Vid = p.Vid, Pid = p.Pid, Product = p.Product, UsagePage = 0xFF01,
            Usage = 0x10, Input = 65, Output = 65 };

    private static (ushort Page, ushort Usage) Geometry(Profile p) => p.Vid switch
    {
        0x1915 => (0xFF0A, 1),
        0x373E => (0xFFFF, 0),
        0x260D => (0x000C, 1),
        0x391D => (0xFF01, 0x10),
        0x38A6 => (0xFF68, 0x61),
        0x19F5 => (1, 0),
        0x3837 => (0xFF90, 1),
        0x0461 or 0x0B05 or 0x1532 => (0xFF00, 1),
        _ => (0xFF02, 2)
    };

    private static byte[] Fixture(Profile p, byte[] q)
    {
        var raw = new byte[p.Input];
        new byte[] { 0xDE, 0xAD, 0xBE, 0xEF }.CopyTo(raw, 27 < raw.Length - 4 ? 27 : 10);
        if (p.Family == Compx)
        {
            raw = Packet(17, 8, q[1], 0, 0, 0, 2, q[1] == 3 ? (byte)1 : (byte)64, 0, 0x0F, 0xA0);
            if (q[1] == 3) raw.AsSpan(7).Clear();
            raw[^1] = CompxMouseBattery.ChecksumFor(raw.AsSpan(0, 16));
            return raw;
        }
        switch (p.Vid)
        {
            case 0x0461:
                new byte[] { 0xC0, 0x0A, 0x04, 0, 1, 0x46, 1, 0, 0xED, 2, 64 }.CopyTo(raw, 0);
                break;
            case 0x1915:
                raw[0] = q[1]; raw[2] = p.Pid is 0x0746 or 0x0747 ? (byte)0x8E : (byte)0x8C;
                raw[3] = 1; raw[5] = 1; raw[6] = 64;
                if (p.Pid == 0x073C) { raw[6] = 0x15; raw[7] = 0x19; raw[11] = 64; }
                raw[^1] = (byte)(0xA1 - raw.Sum(value => (int)value));
                break;
            case 0x373E:
                new byte[] { 0, 0xA1, 0, 2, 2, 0, 0x83, 0, 64 }.CopyTo(raw, 0);
                break;
            case 0x260D:
                new byte[] { 0x0A, 2, 0, 7, 0x80, 0, 0, 0, 64, 100 }.CopyTo(raw, 0);
                break;
            case 0x391D:
                raw[1] = 0x30; raw[8] = 64;
                break;
            case 0x38A6 when p.Pid == 0x2712:
                Convert.FromHexString("551038000000010000000012A63812276601000066010C110A10").CopyTo(raw, 0);
                break;
            case 0x38A6:
                new byte[] { 0x55, 0x10, 0x38 }.CopyTo(raw, 0);
                new byte[] { 0xA6, 0x38, 0x3B, 0x27 }.CopyTo(raw, 12);
                raw[25] = 64;
                break;
            case 0x19F5:
                raw = q[2] == 4 ? Packet(64, 0xAA, 4, 0, 0) : Packet(64, 0xAA, 5, 0, 0, 1, q[6], q[7], 0, 0xC0);
                raw[3] = (byte)raw[4..].Sum(value => (int)value);
                break;
            case 0x3837:
                new byte[] { 0x55, 0x65, 64, 2 }.CopyTo(raw, 0);
                break;
            case 0x0B05:
                new byte[] { 0xCC, 0x12, q[2], 0, 0, 1, 64 }.CopyTo(raw, 0);
                if (q[2] == 0x12) { raw[5] = 78; raw[7] = 27; }
                break;
            case 0x1532:
                raw = RazerBatteryFeature.Request(p.Variant, q[8]);
                raw[1] = 2;
                raw[10] = q[8] == 0x80 ? (byte)204 : (byte)1;
                raw[89] ^= raw[10];
                break;
        }
        return raw;
    }

    private sealed class Link : ReferenceBatteryProtocol.ILink
    {
        internal Func<byte[], byte[]>? Reply;
        private readonly Queue<byte[]> frames = new();
        private byte[]? feature;
        internal int Sends;
        public long Now { get; private set; }
        public bool Write(byte[] request, int timeout)
        {
            Sends++;
            if (Reply?.Invoke(request) is { } response) { frames.Enqueue(request); frames.Enqueue(response); }
            return true;
        }
        public bool SetFeature(byte[] request) { Sends++; feature = Reply?.Invoke(request); return true; }
        public byte[]? Read(int ms)
        {
            if (frames.TryDequeue(out var frame)) return frame;
            Now += ms;
            return null;
        }
        public byte[]? GetFeature(byte id, int size) => feature;
        public void Delay(int milliseconds) => Now += milliseconds;
    }
}
