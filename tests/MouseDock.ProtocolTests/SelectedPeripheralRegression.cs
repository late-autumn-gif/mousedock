using MouseDock.Models;
using MouseDock.Services.Detection;
using static MouseDock.Services.Detection.AdditionalPeripheralPower;
using static MouseDock.Services.Detection.ExpansionFacts;

internal static class SelectedPeripheralRegression
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool ok, string detail)
        {
            if (!ok) throw new InvalidOperationException("Selected peripherals: " + detail);
            checks++;
        }

        int Count(DeviceKind kind) => SelectedPowerProfiles.Where(p => p.Kind == kind).Select(p => p.Model).Distinct().Count();
        ushort[] additionalNova = [0x229E, 0x22AB, 0x22AD];
        Check(Count(DeviceKind.Mouse) == 20 && Count(DeviceKind.Keyboard) == 20 &&
            Count(DeviceKind.Headset) + additionalNova.Select(pid => HeadsetExpansionSteelSeries.Find(0x1038, pid)?.Model)
                .Distinct().Count() == 20, "twenty distinct model names per category");

        foreach (var original in SelectedPowerProfiles)
        {
            var (page, usage, nativeInput, nativeOutput) = Geometry(original);
            var p = original.BindReportLength(nativeOutput, nativeInput);
            string label = $"MI_{p.Interface ?? 1:X2}/COL_01";
            string product = p.Product ?? p.Model;
            string detail = $"{p.Model} {p.Vid:X4}:{p.Pid:X4}";
            var route = ExtraDeviceRoutes.Find(p.Vid, p.Pid, product);
            Check(route?.Kind == p.Kind && route.LiveSampleName == p.Model && route.Reader == p.Reader &&
                route.DiscoveredKind == DeviceKind.Other && route.Transport == (p.Wired ? "USB" : "2.4G"),
                detail + " routes and waits for a live response");
            Check(DeviceRoutes.Find(p.Vid, p.Pid, product)?.Reader == route?.Reader &&
                DeviceRoutes.IsKnown(p.Vid, p.Pid, product), detail + " application entry point");
            int feature = p.FeatureOnly ? p.Output : 0;
            Check(p.Matches(label, page, usage, nativeInput, nativeOutput, feature) &&
                !p.Matches(label, 0x84, usage, nativeInput, nativeOutput, feature) &&
                (p.Interface == null || !p.Matches("MI_07", page, usage, nativeInput, nativeOutput, feature)),
                detail + " collection boundaries");
            if (p.Product != null)
                Check(Find(p.Vid, p.Pid, "Generic USB receiver") == null, detail + " refuses generic shared identity");

            byte inputId = ReplyId(p);
            var metadata = new ExpansionHidMetadata
            {
                InputSizes = p.FeatureOnly ? new() : new() { [inputId] = p.Input },
                OutputSizes = p.FeatureOnly || p.HasConstantOutput ? new() :
                    new() { [p.Report] = p.Family == "HechiMousePower" && p.Output > p.Input ? 64 : p.Unnumbered ? p.Input : p.Output },
                FeatureSizes = p.FeatureOnly ? new() { [p.FeatureId] = p.Output - (p.FeatureId == 0 ? 1 : 0) } : new(),
                OutputIds = p.FeatureOnly || p.HasConstantOutput ? new() : [p.Report],
                ConstantOnlyOutput = p.HasConstantOutput
            };
            Check(MatchesReports(p, metadata), detail + " descriptor proof");
            if (p.FeatureOnly) metadata.FeatureSizes.Clear();
            else metadata.InputSizes.Clear();
            Check(!MatchesReports(p, metadata), detail + " rejects missing descriptor proof");

            var link = new Link
            {
                Reply = q =>
                {
                    Check(QueryAllowed(p, q) && q.AsSpan(0, Header(p, q).Length).SequenceEqual(Header(p, q)),
                        detail + " documented command");
                    var altered = (byte[])q.Clone();
                    altered[^2] ^= 1;
                    Check(!QueryAllowed(p, altered), detail + " rejects variant writes");
                    return Reply(p, q);
                }
            };
            var trace = new BatteryReplay.Trace();
            var reading = ReadWire(p, new(link, p.Input, p.Output, feature), trace);
            int level = ExpectedLevel(p);
            Check(reading.Model == p.Model && reading.Level == level && link.Sends == p.Exchanges &&
                reading.MouseTypeConfirmed == (p.Kind == DeviceKind.Mouse), detail + " valid reading");
            Check(reading.IsBatteryEstimated == IsEstimated(p), detail + " estimation marker");
            var (collection, query) = Capture(p, page, usage, nativeInput, nativeOutput, feature, label, product, reading, trace);
            Check(BatteryReplay.Replay(query, [collection]).Percent == level &&
                BatteryReplay.Replay(query, [collection with { Receiver = "other" }]).Percent == null &&
                BatteryReplay.Replay(query with { Model = "Generic receiver" }, [collection]).Percent == null,
                detail + " trace is replayable only for the reported device");
            Check(query.Samples.All(sample => sample.Hex?.Contains("DEADBEEF") != true), detail + " redacted trace");

            var silent = new Link();
            var invalid = new Link { Reply = q => Reply(p, q)?[..^1] };
            Check(ReadWire(p, new(silent, p.Input, p.Output, feature), null).Level < 0 &&
                silent.Sends == (p.HasSonixFallback ? 2 : 1), detail + " bounded silence");
            Check(ReadWire(p, new(invalid, p.Input, p.Output, feature), null).Level < 0, detail + " short reply rejected");
        }

        var sonix = Find(0x05AC, 0x024F, "GS3104T-PRO 2.4G");
        var fallbackTrace = new BatteryReplay.Trace();
        var fallbackLink = new Link { Reply = q => q[1] == 0x20 ? null : Reply(sonix, q) };
        var fallback = ReadWire(sonix, new(fallbackLink, 32, 33), fallbackTrace);
        Check(fallback.Level == 77 && fallbackLink.Sends == 3, "real Sonix device-info reply used after silent status query");
        var (fallbackCollection, fallbackQuery) = Capture(sonix, 0xFF60, 0x61, 33, 33, 0, "MI_03", sonix.Product, fallback, fallbackTrace);
        Check(BatteryReplay.Replay(fallbackQuery, [fallbackCollection]).Percent == 77, "fallback replays");
        var malformed = (BatteryReplay.Sample[])fallbackQuery.Samples.Clone();
        malformed[1] = malformed[1] with { Hex = "20" };
        Check(BatteryReplay.Replay(fallbackQuery with { Samples = malformed }, [fallbackCollection]).Percent == null,
            "malformed probe cannot authorize fallback in replay");

        var g04 = Find(0x363C, 0xFF9B).BindReportLength(256, 64);
        var badHechi = new Link { Reply = q => { var raw = Reply(g04, q)!; raw[20] = 0; return raw; } };
        Check(ReadWire(g04, new(badHechi, 64, 256), null).Level < 0 &&
            Find(0x363C, 0xFD05) == null && Find(0x363C, 0xFD06) == null,
            "HECHI off-link frames and shared G03 GT/G03 MAX identities are excluded");
        var xiberia = Find(0x36F9, 0xC001, "XIBERIA S21 Wireless 7.1");
        var off = new Link { Reply = _ => Packet(64, 0x55, 0x65, 79, 0x1A) };
        Check(ReadWire(xiberia, new(off, 64, 64), null).Level < 0 &&
            Find(0x36F9, 0xC001, "2.4G Wireless Receiver") == null &&
            Find(0x36F9, 0xC001, "K02S PRO").Model != xiberia.Model, "shared XIBERIA receiver and off-link state");
        var arctis = Find(0x1038, 0x12AD).BindReportLength(64, 8);
        var unlinked = new Link { Reply = _ => Packet(8, 6, 0x14, 1, 70) };
        Check(ReadWire(arctis, new(unlinked, 8, 64), null).Level < 0 && unlinked.Sends == 1,
            "Arctis 7 2019 must confirm the link before querying battery");

        byte[] descriptor = new byte[72];
        descriptor[2] = 0x0B; descriptor[4] = 2; descriptor[18] = 8; descriptor[20] = 63;
        Check(VendorProtocol.NumberedByteArraySizes(descriptor, 1, 256).Count == 0 &&
            VendorProtocol.NumberedByteArraySizes(descriptor, 1, 256, padded: true).GetValueOrDefault((byte)0x0B) == 64,
            "HECHI can prove an individual 64-byte report in a 256-byte write buffer");
        var flightS = Find(0x0951, 0x16EA).BindReportLength(62, 62);
        var flightBoot = new Link { Reply = q => { var raw = Reply(flightS, q)!; raw[7] = 0; return raw; } };
        Check(ReadWire(flightS, new(flightBoot, 62, 62), null).Level < 0, "Flight S start-up 0% is ignored");
        var kraken = Find(0x1532, 0x0567);
        var badCrc = new Link { Reply = q => { var raw = Reply(kraken, q)!; raw[62] ^= 0x80; return raw; } };
        Check(ReadWire(kraken, new(badCrc, 64, 64), null).Level < 0, "Kraken V4 Pro checksum failure");
        VerifyPhysicalScope(Check);
        return checks;
    }

    private static void VerifyPhysicalScope(Action<bool, string> check)
    {
        var p = Find(0x36F9, 0xC001, "XIBERIA S21 Wireless 7.1");
        InstanceScope.BeginScan();
        var buckets = new Dictionary<string, HidDiscovery.Bucket>();
        var channels = new List<HidDiscovery.VendorCollectionInfo>();
        foreach (string suffix in new[] { "SYNTHETIC_1", "SYNTHETIC_2" })
        {
            string path = $@"\\?\hid#vid_36f9&pid_c001&mi_03&col02#{suffix}";
            string instance = InstanceScope.Register(path, [($@"USB\VID_36F9&PID_C001\{suffix}", "usbccgp")]);
            channels.Add(new() { Vid = p.Vid, Pid = p.Pid, UsagePage = 0xFF90, Usage = 1,
                Input = 64, Output = 64, Path = path, Product = p.Product });
            buckets.Add(instance, new() { Vid = p.Vid, Pid = p.Pid, InstanceId = instance, Path = path, Product = p.Product });
        }
        string online = buckets.Keys.First();
        int calls = 0;
        ReferenceBatteryProtocol.Reading Query(ExtraDeviceRoutes.Route route, ushort vid, ushort pid, string product,
            IReadOnlyList<HidDiscovery.VendorCollectionInfo> selected, BatteryReplay.Trace trace)
        {
            calls++;
            check(selected.Count == 1 && SelectChannel(p, InstanceScope.Current, channels) == selected[0],
                "The real discovery entry isolates queries for same-model receivers.");
            var link = new Link { Reply = InstanceScope.Current == online ? q => Reply(p, q) : null };
            return ReadWire(p, new(link, 64, 64), trace);
        }
        HidDiscovery.QueryExtraDevices(buckets, channels, true, null, Query);
        check(calls == 0 && buckets.Values.All(bucket => bucket.ToDevice() == null),
            "Safe mode bypasses all selected vendor reads.");
        HidDiscovery.QueryExtraDevices(buckets, channels, false, null, Query);
        check(calls == 2 && buckets[online].ToDevice() is { Kind: DeviceKind.Headset, Level: 66, Name: "XIBERIA S21" } &&
            buckets.Values.Count(bucket => bucket.ToDevice() != null) == 1,
            "Only the live headset has a card, even when the other receiver enumerates.");
        InstanceScope.BeginScan();
    }

    private static (BatteryReplay.Collection, BatteryReplay.Query) Capture(Profile p, ushort page, ushort usage,
        int input, int output, int feature, string label, string product, ReferenceBatteryProtocol.Reading reading, BatteryReplay.Trace trace)
    {
        string reports = p.FeatureOnly ? $"IN[] OUT[] FEATURE[{p.FeatureId:X2}]" :
            $"IN[{ReplyId(p):X2}] OUT[{(p.HasConstantOutput ? "" : $"{p.Report:X2}")}] FEATURE[]";
        var collection = new BatteryReplay.Collection("unit-a", 2, p.Vid, p.Pid, product,
            page, usage, input, output, feature, false, false, InterfaceLabel: label, ReportIds: reports);
        return (collection, new BatteryReplay.Query(collection.Receiver, collection.Interface, p.Reader, reading.Status.ToString(),
            p.Model, reading.IsBatteryEstimated ? null : reading.Level, trace.Snapshot()));
    }

    private static (ushort, ushort, int, int) Geometry(Profile p) => p.Family switch
    {
        "HechiMousePower" when p.Pid == 0xFF9B => (0xFFA0, 2, 64, 256),
        "HechiMousePower" when p.Vid == 0x363C && p.Pid is 0xED0A or 0xED1C => (0xFFA0, 2, 128, 128),
        "HechiMousePower" => (0xFFA0, 2, 64, 64),
        "SteelSeriesAeroxMousePower" => (0xFFC0, 1, 65, 65),
        "XiaomiGamingMousePower" => (0xFFEF, 1, 8, 0),
        "HfdDeviceInfoBattery" when p.Pid == 0xFEFC => (0xFF80, 1, 33, 33),
        "HfdDeviceInfoBattery" or Gsky => (0xFF60, 0x61, p.Output, p.Output),
        "RongyuanKeyboardPower" => (0xFFFF, 2, 8, 0),
        "CorsairK65Power" => (0xFF42, 1, 65, 65),
        RogBoard => (0xFF00, 1, 65, 65),
        RazerBoard => (0xFF00, 1, 8, 0),
        NuPhyIo => (1, 0, 65, 65),
        DareuBoard => (0x000C, 1, 8, 0),
        "SteelSeriesArctisLegacyPower" => (0xFF43, 0x0202, 8, 64),
        "SteelSeriesArctis9Power" => (0xFF00, 1, 13, 65),
        "XiberiaActionsPower" or "MchoseTurboHeadsetPower" => (0xFF90, 1, 64, 64),
        "HyperXFlightVoltage" => (0xFF90, 0x0303, 20, 20),
        "HyperXFlightPlayStationPower" => (0xFF90, 0x0303, 20, 52),
        "HyperXFlightSPower" => (0xFF13, 1, 62, 62),
        "RazerWiredHeadsetPower" => (0xFF14, 1, 64, 64),
        _ => throw new InvalidOperationException("Missing test collection")
    };

    private static byte ReplyId(Profile p) => p.AlternateInputReport ?? p.InputReport;

    private static bool IsEstimated(Profile p) => p.Family is RazerBoard or "SteelSeriesArctis9Power" or "HyperXFlightVoltage" ||
        p.Family == "SteelSeriesAeroxMousePower" && p.Variant == 0;

    private static int ExpectedLevel(Profile p) => p.Family switch
    {
        "XiaomiGamingMousePower" => 59,
        "SteelSeriesAeroxMousePower" when p.Variant == 0 => 15,
        "SteelSeriesArctis9Power" => 50,
        "HyperXFlightVoltage" => 100,
        RazerBoard => 80,
        _ => 66
    };

    private static byte[] Header(Profile p, byte[] q) => p.Family switch
    {
        "HechiMousePower" => [0x0B, 0x13],
        "SteelSeriesAeroxMousePower" => [0, p.Wired ? (byte)0x92 : (byte)0xD2],
        "XiaomiGamingMousePower" => [5, 1, 0x16],
        "RongyuanKeyboardPower" => [0, 0xF7, 0, 0, 0, 0, 0, 0, 8],
        "CorsairK65Power" => [0, 9, 2, 0x0F],
        RogBoard => [0, 0x12, 1],
        RazerBoard => [0, 0, p.Variant, 0],
        NuPhyIo => [0, 0x55, q[2], 0],
        DareuBoard => [0x0A, 0x10, 3, 7, 0x80],
        Gsky => [0, 5, 1, 1, 0x0A, 7, 0x8B],
        "HfdDeviceInfoBattery" when q[1] == 0x20 => [0, 0x20, 1],
        "HfdDeviceInfoBattery" => [0, 0xAA, 0x10, p.Output == 33 ? (byte)0x18 : (byte)0x30],
        "SteelSeriesArctisLegacyPower" => [6, p.Variant == 1 ? (byte)0x12 : q[1]],
        "SteelSeriesArctis9Power" => [0, 0x20],
        "XiberiaActionsPower" => [0x55, 0x65, p.Variant],
        "MchoseTurboHeadsetPower" => [0x55, 0x65, 1],
        "HyperXFlightVoltage" => [0x21, 0xFF, 5],
        "HyperXFlightPlayStationPower" => [6, 0xFF, 0xBB, 2],
        "HyperXFlightSPower" => [6, 0, 2, 0, 0x9A, 0, 0, 0x68, 0x4A, 0x8E, 0x0A, 0, 0, 0, 0xBB, 2],
        "RazerWiredHeadsetPower" => [2, 0, 0x60, 0, 0, 0, 4, 0, 0, 0, 0x21],
        _ => throw new InvalidOperationException("Missing test request")
    };

    private static byte[]? Reply(Profile p, byte[] q)
    {
        byte sizeStatus = p.Output == 33 ? (byte)0x18 : (byte)0x30;
        byte[]? prefix = p.Family switch
        {
            "HechiMousePower" => [0x0A, 0x13, 55, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 66, 0, p.Wired ? (byte)0 : (byte)1],
            "SteelSeriesAeroxMousePower" when p.Variant == 1 => [q[1], 1, 66],
            "SteelSeriesAeroxMousePower" => [q[1], 4],
            "XiaomiGamingMousePower" => [5, 1, 0x16, 3, 1, 59, 0x19],
            "HfdDeviceInfoBattery" when q[1] == 0x20 => [0x20, 1, 0, 66],
            "HfdDeviceInfoBattery" => [0x55, 0x10, sizeStatus, 0],
            "RongyuanKeyboardPower" => [0, 0, 66, 0, 0, 0, 0, 1, 0, 0],
            "CorsairK65Power" => [1, 2, 0, 0x94, 2],
            RogBoard => [0x12, 1, 0, 0, 0, 66, 0, 0, 1],
            RazerBoard => null,
            NuPhyIo when q[2] == 4 => [0xAA, 4, 0, 0],
            NuPhyIo => [0xAA, 5, 0, (byte)(1 + q[6] + q[7] + 66), 1, q[6], q[7], 0, 66],
            DareuBoard => [0x0A, 0x12, 0, 7, 0x80, 0, 0, 1, 66, 100],
            Gsky => [5, 0xA1, 1, 0x0A, 7, 0x8B, 0, 0, 66],
            "SteelSeriesArctisLegacyPower" when q[1] == 0x14 => [6, 0x14, 3],
            "SteelSeriesArctisLegacyPower" when q[1] == 0x12 => [6, 0x12, 2, 66],
            "SteelSeriesArctisLegacyPower" => [6, 0x18, 66],
            "SteelSeriesArctis9Power" => [0xAA, 1, 0, 0x7F, 1],
            "XiberiaActionsPower" when p.Variant == 1 => [0x55, 0x65, 66, 2],
            "XiberiaActionsPower" => [0x55, 0x65, 0, 66],
            "MchoseTurboHeadsetPower" => [0x55, 0x65, 66, 2],
            "HyperXFlightVoltage" => [0x21, 0xFF, 5, 0x0F, 0xA0],
            "HyperXFlightPlayStationPower" => [6, 0xFF, 0xBB, 2, 0, 0x0F, 0xA0, 66],
            "HyperXFlightSPower" => [0x0B, 0, 0xBB, 2, 0, 0x0F, 0xA0, 66],
            "RazerWiredHeadsetPower" => [2, 2, 0x60, 0, 0, 0, 5, 0, 0, 0, 0x21, 1, 1, 66],
            _ => throw new InvalidOperationException("Missing test frame")
        };
        if (prefix == null)
        {
            var rz = RazerBatteryFeature.Request(p.Variant, q[8]);
            rz[1] = 2; rz[10] = q[8] == 0x80 ? (byte)204 : (byte)1; rz[89] ^= rz[10];
            return rz;
        }
        var frame = Packet(p.Input, prefix);
        if (frame.Length >= 31 && p.Family != NuPhyIo) new byte[] { 0xDE, 0xAD, 0xBE, 0xEF }.CopyTo(frame, 27);
        if (p.Family == "HfdDeviceInfoBattery" && q[1] == 0x20)
            frame[^1] = (byte)frame[..^1].Sum(b => (int)b);
        if (p.Family == "HfdDeviceInfoBattery" && q[1] != 0x20)
            frame[25] = p.Product == "GS3104T-PRO 2.4G" ? (byte)77 : (byte)66;
        if (p.Family == "RazerWiredHeadsetPower")
            for (int i = 0; i < 62; i++) frame[62] ^= frame[i];
        return frame;
    }

    private sealed class Link : ReferenceBatteryProtocol.ILink, IExpansionOutputReport
    {
        internal Func<byte[], byte[]?>? Reply;
        private readonly Queue<byte[]> frames = new();
        private byte[]? feature;
        internal int Sends;
        public long Now { get; private set; }
        public bool Write(byte[] request, int timeout)
        {
            Sends++;
            if (Reply?.Invoke(request) is { } raw) { frames.Enqueue(request); frames.Enqueue(raw); }
            return true;
        }
        public bool SetOutputReport(byte[] request) => Write(request, 300);
        public bool SetFeature(byte[] request) { Sends++; feature = Reply?.Invoke(request); return true; }
        public byte[]? Read(int ms)
        {
            if (frames.TryDequeue(out var raw)) return raw;
            Now += ms;
            return null;
        }
        public byte[]? GetFeature(byte id, int size) => feature;
        public void Delay(int milliseconds) => Now += milliseconds;
    }
}
