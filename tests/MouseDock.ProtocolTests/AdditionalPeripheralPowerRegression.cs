using MouseDock.Models;
using MouseDock.Services.Detection;
using static MouseDock.Services.Detection.AdditionalPeripheralPower;
using static MouseDock.Services.Detection.ExpansionFacts;

internal static class AdditionalPeripheralPowerRegression
{
    internal static int Run()
    {
        int assertions = 0;
        void Check(bool valid, string label)
        {
            if (!valid) throw new InvalidOperationException("Additional peripheral power: " + label);
            assertions++;
        }

        (ushort Vid, ushort Pid, string Model, string Family, bool Wired, int? Mi, bool? OnPower)[] cases =
        [
            (0x3554, 0xF5CC, "Force One Phantom PRO", Compx, false, 1, true),
            (0x3554, 0xF5CA, "Force One Phantom PRO", Compx, true, 1, true),
            (0x3554, 0xFB50, "VGN DragonFly F1 SE", Compx, false, 1, true),
            (0x3554, 0xFB49, "VGN DragonFly F2 Ultra+", Compx, false, 1, null),
            (0x3554, 0xF575, "GravaStar Mercury X", Compx, false, 1, null),
            (0x3554, 0xF52D, "ARDOR GAMING Phantom Pro V2", Compx, false, 1, null),
            (0x046A, 0x00EA, "CHERRY MX 3.0S Wireless", Cherry, false, null, null),
            (0x046A, 0x00E3, "CHERRY MX 3.0S Wireless", Cherry, true, null, null),
            (0x046A, 0x01DB, "CHERRY XTRFY MX 8.3 TKL Wireless", Cherry, false, null, null),
            (0x046A, 0x01DA, "CHERRY XTRFY MX 8.3 TKL Wireless", Cherry, true, null, null),
            (0x342D, 0xE489, "EPOMAKER Galaxy100", Sonix, false, 2, null),
            (0x19F5, 0x3245, "NuPhy Air75 V2", Sonix, false, null, null),
            (0x19F5, 0x32F5, "NuPhy Halo75 V2", Sonix, false, null, null),
            (0x3554, 0xFB2A, "Akko Pulse01", Compx, false, 1, null),
            (0x3554, 0xF5A2, "玄派 玄熊猫 P1", Compx, false, 1, null),
            (0x3554, 0xF54F, "雷神 ML6 PRO", Compx, false, 1, null),
            (0x3554, 0xF5E1, "IROK HE3", Compx, false, 1, null),
            (0x3554, 0xFB5A, "Red Square Kiro", Compx, false, 1, null),
            (0x3554, 0xF5C4, "ARDOR GAMING Phantom Pro", Compx, false, 1, null),
            (0x391D, 0x1005, "VGN Dragonfly 3 Master+", Compx, true, 1, null),
            (0x3554, 0xF520, "Teevolution Terra Pro", Compx, false, null, null),
            (0x260D, 0x1114, "Zenith Pro", Compx, false, null, null),
            (0x3299, 0x00A7, "ENDORFY LIV Plus Wireless", Compx, false, null, null),
            (0x342D, 0xE479, "EPOMAKER P75", Sonix, false, null, null),
            (0x342D, 0xE471, "EPOMAKER TIDE 75", Sonix, false, null, null),
            (0x342D, 0xE4BC, "Redragon Arlokks K742B", Sonix, false, null, null),
            (0x342D, 0xE485, "Royal Kludge R75", Sonix, false, null, null),
            (0x342D, 0xE537, "WEIKAV MAX102", Sonix, false, null, null),
            (0x0DB0, 0x8A8F, "MSI FORGE GK600 TKL WIRELESS", Sonix, false, null, null),
            (0x36B0, 0x3122, "CIDOO QK104 PRO", Sonix, false, null, null),
            (0x388D, 0x0003, "Lofree Flow2", Sonix, false, null, null),
            (0x36B0, 0x3035, "CIDOO QK61", Sonix, false, null, null),
            (0x046A, 0x01C3, "CHERRY XTRFY MX 8.2 TKL Wireless XAGA", Cherry, false, null, null),
            (0x3554, 0xF57C, "Kysona M600", Compx, false, null, null),
            (0x3554, 0xF57D, "Kysona M600", Compx, true, null, null),
            (0x3554, 0xF53E, "Dark Project Nexus", Compx, false, null, null),
            (0x3554, 0xFB0A, "Dark Project Novus", Compx, false, null, true),
            (0x373B, 0x103F, "VXE MAD R", Compx, true, 1, true),
            (0x3554, 0xF539, "ARDOR GAMING Alpha", Compx, false, null, null),
            (0x3554, 0xF567, "AJAZZ AJ199 4K", Compx, false, 1, null),
            (0x3554, 0xFB16, "Lofree Hypace", Compx, false, null, true),
            (0x3554, 0xFB14, "Lofree Hypace", Compx, true, null, null),
            (0x3554, 0xFB5C, "Kreo Anzu", Compx, false, null, null),
            (0x379A, 0x3328, "HATOR Quasar 3 PRO", Compx, false, null, null),
            (0x379A, 0x0CEC, "HATOR Quasar 3 Ultra", Compx, false, null, null),
            (0x379A, 0x3319, "HATOR Quasar 3 Ultima", Compx, false, null, null),
            (0x260D, 0x1115, "DAREU A950 PRO", Compx, false, 1, null),
            (0x6D66, 0x8572, "Meletrix Zoom64", Sonix, false, null, null),
            (0x342D, 0xE407, "Lucky65 V2", Sonix, false, null, null),
            (0x362D, 0xD028, "SKN Qinglong", Sonix, false, null, null),
            (0x55D4, 0x0664, "W-SOFLE", Sonix, false, null, null),
            (0xFFFE, 0x0047, "Vortex NS75", Sonix, false, null, null),
            (0x373B, 0x1193, "REKT Hiro 60", Sonix, false, null, null),
            (0x342D, 0xEA80, "IO Custom 68", Sonix, false, null, null),
            (0x373B, 0x111F, "ATK A87 Pro", Sonix, false, null, null),
            (0x373B, 0x1151, "ATK A98 Pro", Sonix, false, null, null),
            (0x373B, 0x11FF, "ATK YOGO 75 PRO", Sonix, false, null, null),
            (0x379A, 0x3901, "HATOR Pulsar 3 Ultra", Compx, false, null, null),
            (0x379A, 0x3904, "HATOR Pulsar 3 PRO", Compx, false, null, null),
            (0x379A, 0x0CF0, "HATOR Quasar 3WL", Compx, false, null, null),
            (0x260D, 0x1156, "DAREU CM610 MAX", Compx, false, null, null),
            (0x260D, 0x1261, "DAREU AE6 V2", Compx, false, null, null),
            (0x260D, 0x1154, "DAREU A950 Wing", Compx, false, null, null),
            (0x3554, 0xF514, "AJAZZ AJ179 V2", Compx, false, null, null),
            (0x3554, 0xF548, "GravaStar Mercury M1 Pro", Compx, false, null, null),
            (0x3662, 0x2012, "Pwnage Symm 3", Compx, false, null, null),
            (0x3554, 0xFB4A, "VGN UFO Pro", Compx, false, null, null),
            (0x342D, 0xE4C2, "MonsGeek M1 V5 VIA", Sonix, false, null, null),
            (0x0DB0, 0x0CA0, "MSI FORGE TKL W FRIEREN EDITION", Sonix, false, null, null),
            (0x36B0, 0x30BD, "Essential75", Sonix, false, null, null),
            (0x342D, 0xE49F, "Spade65", Sonix, false, null, null),
            (0xFFFE, 0x003D, "CM81 Zeno", Sonix, false, null, null),
            (0x373B, 0x1053, "ATK MAD60", Sonix, false, null, null),
            (0x6D66, 0x8888, "Meletrix Zoom75", Sonix, false, null, null),
            (0x362D, 0xD107, "JZM5", Sonix, false, null, null),
            (0x046A, 0x01CF, "CHERRY MX 3.0S Wireless Pokémon Edition", Cherry, false, null, null),
            (0x342D, 0xE411, "Dark Project ALU87A Onionite", Gsky, false, null, null)
        ];
        foreach (var (vid, pid, name, family, wired, mi, charging) in cases)
        {
            var profile = Find(vid, pid) ?? throw new InvalidOperationException("Missing peripheral profile");
            string id = $"{vid:X4}:{pid:X4}";
            string product = profile.Product ?? "USB peripheral";
            var route = ExtraDeviceRoutes.Find(vid, pid, product);
            Check(profile.Family == family && profile.Interface == mi &&
                route.Kind == (family == Compx ? DeviceKind.Mouse : DeviceKind.Keyboard) &&
                route.DiscoveredKind == DeviceKind.Other && route.LiveSampleName == name &&
                route.Transport == (wired ? "USB" : "2.4G") && DeviceRoutes.Find(vid, pid, product)?.Reader == route.Reader,
                id + " exact primary route");

            var trace = new BatteryReplay.Trace();
            var link = new FakeLink(profile);
            var sample = ReadWire(profile, new(link, profile.Input, profile.Output), trace);
            var command = Request(profile);
            byte[] expectedCommands = family == Compx && !wired ? [3, 4, 3] :
                family == Compx ? [4, 4] : family == Cherry ? [0x72, 0x72] : family == Gsky ? [5, 5] : [0x20, 0x20];
            Check(sample.Level == 65 && sample.Model == name && sample.ChargingKnown == charging.HasValue &&
                sample.Charging == (charging == true) && sample.MouseTypeConfirmed == (family == Compx) &&
                link.Commands.Select(c => c[1]).SequenceEqual(expectedCommands), id + " battery exchange rejects echo and stale input");
            Check(command.SequenceEqual(family switch
            {
                Compx => Packet(17, 8, 4).Select((b, i) => i == 16 ? (byte)0x49 : b),
                Cherry => Packet(64, 4, 0x72, 0, 0x1A, 3, 0, 0, 0x55),
                Gsky => Packet(33, 0, 5, 1, 1, 0x0A, 7, 0x8B),
                _ => Packet(33, 0, 0x20, 1).Select((b, i) => i == 32 ? (byte)0x21 : b)
            }), id + " all bytes of documented read query");
            command[^1] ^= 1;
            Check(!QueryAllowed(profile, command) && !QueryAllowed(profile, CompxMouseBattery.CreateCommand(0x10)),
                id + " report allowlist rejects changed query and identity opcode");

            var (page, usage) = Geometry(profile);
            var descriptor = new ExpansionHidMetadata
            {
                InputSizes = new() { [profile.Report] = profile.Input },
                OutputSizes = new() { [profile.Report] = profile.Input }
            };
            Check(MatchesReports(profile, descriptor), id + " runtime report geometry");
            descriptor.InputSizes[profile.Report]--;
            Check(!MatchesReports(profile, descriptor), id + " wrong input report length");

            var collection = new BatteryReplay.Collection("receiver-1", 1, vid, pid, product,
                page, usage, profile.Output, profile.Output, 0, false, mi == 2,
                InterfaceLabel: mi.HasValue ? $"MI_{mi:X2}/COL_02" : null,
                ReportIds: $"IN[{profile.Report:X2}] OUT[{profile.Report:X2}] FEATURE[]");
            var frames = trace.Snapshot();
            var query = new BatteryReplay.Query("receiver-1", null, route.Reader, sample.Status.ToString(), name, 65, frames);
            var replay = BatteryReplay.Replay(query, [collection]);
            Check(replay.Percent == 65 && replay.Model == name && replay.Charging == charging &&
                replay.ValueKind == "captured-redacted" && frames.All(f => f.Hex?.Contains("DEADBEEF") != true),
                id + " diagnostic replay and data minimization");
            var late = (BatteryReplay.Sample[])frames.Clone();
            late[1] = late[1] with { At = late[0].At?.AddSeconds(4) };
            Check(BatteryReplay.Replay(query with { Model = "another device" }, [collection]).Percent == null &&
                BatteryReplay.Replay(query, [collection with { ReportIds = "IN[09] OUT[09] FEATURE[]" }]).Percent == null &&
                BatteryReplay.Replay(query, [collection with { Receiver = "receiver-2" }]).Percent == null &&
                BatteryReplay.Replay(query, [collection, collection with { Interface = 2 }]).Percent == null &&
                BatteryReplay.Replay(query with { Samples = late }, [collection]).Percent == null &&
                BatteryReplay.Replay(query with { Samples = frames[..^1] }, [collection]).Percent == null &&
                BatteryReplay.Replay(query with { ObservedPercent = 66 }, [collection]).Percent == null,
                id + " replay rejects mismatched identity, report metadata, output, timing and completeness");

            Check(Decode(profile, Power(profile, 100, false))?.Level == 100 &&
                Decode(profile, Power(profile, 101, false)) == null &&
                Decode(profile, Power(profile, 50, false)[..^1]) == null, id + " input lengths and battery bounds");
            var silent = new FakeLink(profile) { Silent = true };
            Check(ReadWire(profile, new(silent, profile.Input, profile.Output), null).Level == -1 &&
                silent.Commands.Count == 1 && silent.Now <= ReplyMs + 5, id + " read timeout with no carried-over level");
        }

        var cable = Find(0x373B, 0x103F, "MAD R");
        var novus = Find(0x3554, 0xFB0A, "Dark Project Novus Receiver");
        Check(cable != null && novus != null && Find(0x3554, 0xFB0A, "Wireless Receiver") == null &&
            Find(0x373B, 0x103F, "MAD R MAJOR") == null, "exact product identity for MAD R USB and Novus");
        var recorded = Convert.FromHexString("0804000000025F01107A0000000000005D");
        Check(Decode(cable!, recorded) is { Level: 95, ChargingKnown: true, Charging: true, Millivolts: 4218 } &&
            Decode(novus!, recorded) is { Level: 95, ChargingKnown: true, Charging: true, Millivolts: null },
            "CompX charge flag does not authorize MAD R voltage for Novus");
        var mouse = new HidDiscovery.Bucket
        {
            Vid = 0x373B, Pid = 0x103F, Product = "MAD R", Kind = DeviceKind.Mouse,
            ExtraRoute = ExtraDeviceRoutes.Find(0x373B, 0x103F, "MAD R"), ExtraModel = "VXE MAD R",
            Battery = 95, Charging = true, Millivolts = 4218
        };
        Check(mouse.ToDevice() is { Level: -1, Charging: true, Millivolts: 4218 }, "MAD R suppresses voltage jump while charging");
        var shown = new AutoDetectSource().UpdateFromDetection([mouse.ToDevice()!]).Single();
        Check(shown.Level == -1 && shown.StatusText.Contains("4.218 V") && shown.StatusText.Contains("充电中"),
            "MAD R keeps charging voltage without fake SOC");
        shown.IsStale = true;
        Check(!shown.StatusText.Contains("4.218"), "stale voltage never displayed");
        mouse.Battery = 100;
        Check(mouse.ToDevice()?.Level == 100, "MAD R reports the terminal percentage");
        mouse.Battery = 70;
        mouse.Charging = false;
        Check(mouse.ToDevice() is { Level: 70, Charging: false }, "MAD R recovers after charging");

        var f1 = Find(0x3554, 0xFB50);
        foreach ((byte level, bool charging, byte hi, byte lo, byte checksum) in
            new (byte, bool, byte, byte, byte)[] { (95, true, 0x10, 0x36, 0xA1), (50, false, 0x0F, 0x0C, 0xFA) })
        {
            var raw = Packet(17, 8, 4, 0, 0, 0, 2, level, charging ? (byte)1 : (byte)0, hi, lo);
            raw[^1] = checksum;
            Check(Decode(f1, raw) is { ChargingKnown: true } fresh && fresh.Level == level && fresh.Charging == charging,
                "F1 SE public battery format");
            raw[^1] ^= 1;
            Check(Decode(f1, raw) == null, "F1 SE checksum rejection");
        }

        var wiredCherry = Find(0x046A, 0x01DA);
        Check(Decode(wiredCherry, Packet(64, 4, 0x72, 0, 0x1A, 3, 0, 0, 0x55, 15, 1))
            is { Level: 15, ChargingKnown: false }, "public MX 8.3 USB power response is not a charge flag");
        Check(Decode(Find(0x046A, 0x01DB), Power(wiredCherry, 0, true)) == null &&
            Decode(Find(0x19F5, 0x3245), Packet(32, 0x20, 1, 0, 0)) == null &&
            Decode(f1, CompxFrame(4, 2, 0, 0, 0, 0)) == null, "receiver idle and placeholder zero are not battery");
        Check(Decode(f1, Power(f1, 0, false)) is { Level: 0, ChargingKnown: true, Charging: false },
            "mouse zero with an actual voltage keeps 0%");

        var offline = new FakeLink(f1) { LinkBefore = false };
        var dropped = new FakeLink(f1) { LinkAfter = false };
        Check(ReadWire(f1, new(offline, 17, 17), null).Status == ReferenceBatteryProtocol.State.Sleep &&
            offline.Commands.Count == 1, "offline receiver never asks for battery");
        Check(ReadWire(f1, new(dropped, 17, 17), null).Level == -1 && dropped.Commands.Count == 3,
            "link lost after battery discards the level");
        Check(Find(0x3554, 0xFB3E) == null && Find(0x3554, 0xF53C) == null &&
            Find(0x3554, 0xF5D5) == null && Find(0x391D, 0x1A05) == null && Find(0x046A, 0x01CE) == null,
            "shared receivers and other editions are outside these adapters");
        Check(Find(0x3554, 0xF5C4).Model != Find(0x3554, 0xF52D).Model &&
            Find(0x1532, 0x00A7) == null,
            "Phantom editions and vendor-specific PIDs retain distinct identities");

        var dareu = Find(0x260D, 0x1115);
        var dareuReport = Convert.FromHexString("0804000000025F000FEC000000000000ED");
        Check(Decode(dareu, dareuReport) is { Level: 95, ChargingKnown: false },
            "DAREU A950 PRO public battery capture preserves the reported 95 percent");

        var onionite = Find(0x342D, 0xE411);
        Check(ExtraDeviceRoutes.Find(0x342D, 0xE411, "RSQ_20055_2.4G")?.Reader != onionite.Reader &&
            ExtraDeviceRoutes.Find(0x342D, 0xE411, null)?.Reader != onionite.Reader,
            "Onionite does not claim other keyboards using the shared ID");
        Check(Decode(onionite, Power(onionite, 0, false)) == null, "Onionite rejects zero placeholders");

        CheckIsolation(f1, Check);
        CheckIsolation(Find(0x19F5, 0x3245), Check);
        return assertions;
    }

    private static void CheckIsolation(Profile profile, Action<bool, string> check)
    {
        InstanceScope.BeginScan();
        var channels = new List<HidDiscovery.VendorCollectionInfo>();
        var buckets = new Dictionary<string, HidDiscovery.Bucket>();
        var (page, usage) = Geometry(profile);
        foreach (string suffix in new[] { "one", "two" })
        {
            string id = $"vid_{profile.Vid:X4}&pid_{profile.Pid:X4}";
            string path = $@"\\?\hid#{id}&mi_{profile.Interface ?? 1:X2}&col02#{suffix}";
            string instance = InstanceScope.Register(path, [($@"USB\{id.ToUpperInvariant()}\{suffix}", "usbccgp")]);
            channels.Add(new() { Vid = profile.Vid, Pid = profile.Pid, UsagePage = page, Usage = usage,
                Input = (ushort)profile.Output, Output = (ushort)profile.Output, Path = path, Product = "USB Receiver" });
            buckets.Add(instance, new() { Vid = profile.Vid, Pid = profile.Pid, InstanceId = instance,
                Path = path, Product = "USB Receiver" });
        }
        string first = buckets.Keys.First();
        check(SelectChannel(profile, first, channels) == channels[0] &&
            SelectChannel(profile, first, [channels[0], channels[0]]) == null &&
            SelectChannel(profile, first, [channels[1]]) == null, profile.Model + " instance selection");

        int called = 0;
        ReferenceBatteryProtocol.Reading Query(ExtraDeviceRoutes.Route route, ushort vid, ushort pid, string name,
            IReadOnlyList<HidDiscovery.VendorCollectionInfo> selected, BatteryReplay.Trace trace)
        {
            called++;
            check(selected.Count == 1 && SelectChannel(profile, InstanceScope.Current, selected) == selected[0],
                profile.Model + " real discovery callback restricts collection");
            return InstanceScope.Current == first
                ? ReadWire(profile, new(new FakeLink(profile), profile.Input, profile.Output), trace)
                : ReferenceBatteryProtocol.Reading.Failed("Silent receiver");
        }
        HidDiscovery.QueryExtraDevices(buckets, channels, true, null, Query);
        check(called == 0 && buckets.Values.All(bucket => bucket.ToDevice() == null), profile.Model + " safe mode");
        HidDiscovery.QueryExtraDevices(buckets, channels, false, null, Query);
        var visible = buckets[first].ToDevice();
        check(called == 2 && visible?.Kind == profile.Kind && visible.Level == 65 && visible.Name == profile.Model &&
            buckets.Values.Count(bucket => bucket.ToDevice() != null) == 1, profile.Model + " live device name without empty receiver card");
        InstanceScope.BeginScan();
    }

    private static (ushort Page, ushort Usage) Geometry(Profile profile) => profile.Family switch
    {
        Compx => (0xFF02, 2),
        Cherry => (0xFF1C, 0x92),
        _ => (0xFF60, 0x61)
    };

    private static byte[] CompxFrame(byte command, byte length, params byte[] data)
    {
        var raw = Packet(17, 8, command, 0, 0, 0, length);
        data.CopyTo(raw, 6);
        raw[^1] = CompxMouseBattery.ChecksumFor(raw.AsSpan(0, 16));
        return raw;
    }

    private static byte[] Power(Profile profile, byte level, bool charging) => profile.Family switch
    {
        Compx => CompxFrame(4, 2, level, charging ? (byte)1 : (byte)0, 0x0F, 0x44, 0xDE, 0xAD, 0xBE, 0xEF),
        Cherry => Packet(64, 4, 0x72, 0, 0x1A, 3, 0, 0, 0x55, level, charging ? (byte)1 : (byte)0, 0xDE, 0xAD, 0xBE, 0xEF),
        Gsky => Packet(32, 5, 0xA1, 1, 0x0A, 7, 0x8B, 0xDE, 0xAD, level, 0x37, 0xBE, 0xEF),
        _ => Packet(32, 0x20, 1, 0, level, 0xDE, 0xAD, 0xBE, 0xEF)
    };

    private sealed class FakeLink(Profile profile) : ReferenceBatteryProtocol.ILink
    {
        private readonly Queue<byte[]> replies = new([Power(profile, 98, false)]);
        internal readonly List<byte[]> Commands = [];
        internal bool Silent;
        internal bool LinkBefore = true;
        internal bool LinkAfter = true;
        public long Now { get; private set; }

        public bool Write(byte[] request, int timeoutMs)
        {
            Commands.Add(request);
            if (!QueryAllowed(profile, request)) throw new InvalidOperationException("Unexpected output");
            if (Silent) return true;
            replies.Enqueue(profile.Unnumbered ? request[1..] : request);
            replies.Enqueue(profile.Family == Compx && request[1] == 3
                ? CompxFrame(3, 4, (Commands.Count == 1 ? LinkBefore : LinkAfter) ? (byte)1 : (byte)0, 0xDE, 0xAD, 0xBE, 0xEF)
                : Power(profile, 65, true));
            return true;
        }

        public byte[]? Read(int timeoutMs)
        {
            Now += replies.Count > 0 ? 1 : timeoutMs;
            return replies.TryDequeue(out var reply) ? reply : null;
        }

        public void Delay(int milliseconds) => Now += milliseconds;
        public bool SetFeature(byte[] request) => throw new InvalidOperationException("Unexpected Feature write");
        public byte[] GetFeature(byte reportId, int length) => throw new InvalidOperationException("Unexpected Feature read");
    }
}
