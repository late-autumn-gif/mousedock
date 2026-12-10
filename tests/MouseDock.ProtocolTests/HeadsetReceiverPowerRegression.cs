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
            (0x3329, 0x4B1A, "Audeze Maxwell", "Audeze Maxwell Headset", "MI_00/COL_02", 0xFF13, 1, 62, 62, 0,
                "IN[07] OUT[06] FEATURE[]", 85, null),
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
                    case "AudezeMaxwellUsb":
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
            Find(0x3329, 0x4B18)?.Model == "Audeze Maxwell (Xbox)" &&
            ExtraDeviceRoutes.Find(0x3329, 0x4B1A, "Audeze Maxwell Headset")?.Transport == "USB" &&
            ExtraDeviceRoutes.Find(0x3329, 0x4B1A, "Audeze Maxwell Dongle")?.Family != "AudezeMaxwellUsb" &&
            Find(0x3329, 0x4B1E) == null,
            "Use the verified Maxwell cable and reject the disconnected dongle and unconfirmed Xbox cable");

        var jbl = Find(0x0ECB, 0x203E);
        var offline = new TestLink { OnFeature = id => Frame(64, id, 0) };
        Check(Read(new(offline, 64, 64, 64), jbl, null).Status == State.Sleep && offline.Queries.Count == 1,
            "JBL offline stops before potentially cached battery");
        var unlinked = new TestLink();
        unlinked.OnFeature = id => Frame(64, id, (byte)(unlinked.Queries.Count == 3 ? 0 : id == JblLink ? 1 : 78));
        Check(Read(new(unlinked, 64, 64, 64), jbl, null).Status == State.Sleep && unlinked.Queries.Count == 3,
            "JBL discards percentage when the headset unlinks during a read");

        CheckDiscovery(Check);
        CheckAddedHeadsets(Check);
        HeadsetRadioRegression.Run(Check);
        return checks;
    }

    private static void CheckAddedHeadsets(Action<bool, string> check)
    {
        (ushort Vid, ushort Pid, string Name, string Section, ushort Page, ushort Usage, int Input, int Output,
            int Feature, string Reports, byte[] Payload, int Level, bool? Charging)[] rows =
        [
            (0x0ECB, 0x206B, "JBL Quantum 350 Wireless", "MI_03", 1, 0, 0, 0, 65,
                "IN[] OUT[] FEATURE[49,68]", [], 76, null),
            (0x0ECB, 0x2115, "JBL Quantum 360 Wireless", "MI_05", 1, 0, 0, 0, 64,
                "IN[] OUT[] FEATURE[49,68]", [], 76, null),
            (0x0ECB, 0x205C, "JBL Quantum 610 Wireless", "MI_05", 0xFF00, 1, 0, 0, 64,
                "IN[] OUT[] FEATURE[49,68]", [], 76, null),
            (0x0ECB, 0x2069, "JBL Quantum 810 Wireless", "MI_05", 0xFF00, 1, 0, 0, 64,
                "IN[] OUT[] FEATURE[49,68]", [], 76, null),
            (0x36BC, 0x0001, "Fractal Scape", "MI_03", 0xFF00, 1, 64, 64, 0,
                "IN[02] OUT[02] FEATURE[]", [2, 0xF1, 0x21, 0, 0xA5, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 63], 63, null),
            (0x046D, 0x0B39, "Logitech G321 LIGHTSPEED", "MI_03/COL_02", 0xFF00, 0x0212, 61, 0, 67,
                "IN[27] OUT[] FEATURE[24]", [0x27, 0x2B, 0, 0x0B, 0xA5, 0xA5, 0xA5, 0xA5, 0xA5, 0xA5, 0, 0, 1, 2, 74], 74, null),
            (0x046D, 0x0B21, "Logitech G325 LIGHTSPEED", "MI_03", 0xFFA0, 1, 64, 64, 0,
                "IN[50] OUT[50] FEATURE[]", [0x50, 0x23, 0x0B, 0, 3, 0x10, 0, 6, 0, 7, 0x0A, 0x59, 0x5A, 2], 90, true),
            (0x38A6, 0x0001, "AULA A7 Pro", "MI_00", 0xFF90, 1, 64, 64, 0,
                "IN[55] OUT[55] FEATURE[]", [0x55, 0x65, 80, 2], 80, false),
            (0x1532, 0x051C, "Razer Nari", "MI_05", 0xFF00, 1, 0, 0, 64,
                "IN[] OUT[] FEATURE[FF]", [0xFF, 0x0F, 5, 0xFE, 0x12, 4, 0x1F, 8, 5, 3, 5, 2, 0x0D, 0xE0, 30], 30, false),
            (0x1532, 0x051E, "Razer Nari Essential", "MI_05", 0xFF00, 1, 0, 0, 64,
                "IN[] OUT[] FEATURE[FF]", [0xFF, 0x0F, 5, 0xFE, 0x12, 4, 0x1F, 8, 5, 3, 5, 2, 0x0D, 0xE0, 30], 30, false),
            (0x1532, 0x0536, "Razer Barracuda X (2021)", "MI_03", 0xFF00, 1, 0, 0, 64,
                "IN[] OUT[] FEATURE[FF]", [0xFF, 0x0F, 5, 0xFE, 0x12, 4, 0x1F, 8, 5, 2, 3, 6, 0x10, 0x88, 100], 100, false)
        ];
        foreach (var row in rows)
        {
            var profile = Find(row.Vid, row.Pid);
            string name = profile.Product ?? "USB Audio";
            var route = ExtraDeviceRoutes.Find(row.Vid, row.Pid, name);
            check(route is { Kind: DeviceKind.Headset, DiscoveredKind: DeviceKind.Other } &&
                route.LiveSampleName == row.Name && route.Reader == profile.Reader &&
                DeviceRoutes.Find(row.Vid, row.Pid, name)?.Reader == route.Reader, row.Name + " discovery route");

            var link = new TestLink();
            int transmissions = 0;
            link.OnSend = (transport, request) =>
            {
                transmissions++;
                check(!profile.IsJbl && request.SequenceEqual(Request(profile)) &&
                    transport == (profile.Family == G321 || profile.IsRazerStatus ? "feature" : "interrupt"),
                    row.Name + " sends the scoped request via its documented transport");
                if (profile.IsRazerStatus) return;
                if (profile.Family != G321) link.Input.Enqueue(request);
                link.Input.Enqueue(Frame(row.Input, 0xAC));
                link.Input.Enqueue(Frame(row.Input, row.Payload));
            };
            link.OnFeature = id =>
            {
                if (profile.IsJbl) return Frame(row.Feature, id, id == JblLink ? (byte)1 : (byte)row.Level);
                check(profile.IsRazerStatus && id == 0xFF && transmissions == 1, row.Name + " exact status mailbox");
                return link.Queries.Count == 1
                    ? Frame(64, 0xFF, 1, 0, 0xFE, 0x12, 4, 0x1F, 8, 5)
                    : Frame(64, row.Payload);
            };
            var trace = new BatteryReplay.Trace();
            var live = Read(new(link, row.Input, row.Output, row.Feature), profile, trace);
            check(live.Model == row.Name && live.Level == row.Level &&
                (live.ChargingKnown ? live.Charging : (bool?)null) == row.Charging, row.Name + " battery and power state");
            check(profile.IsJbl ? transmissions == 0 && link.Queries.SequenceEqual(new byte[] { 0x68, 0x49, 0x68 }) :
                transmissions == 1, row.Name + " bounded read sequence");

            var collection = new BatteryReplay.Collection("headset", 1, row.Vid, row.Pid, name, row.Page, row.Usage,
                row.Input, row.Output, row.Feature, false, false, InterfaceLabel: row.Section, ReportIds: row.Reports);
            var captures = trace.Snapshot();
            var query = new BatteryReplay.Query("headset", 1, profile.Reader, live.Status.ToString(), row.Name, row.Level, captures);
            check(BatteryReplay.Replay(query, [collection]) is { ValueKind: "captured-redacted" } result &&
                result.Model == row.Name && result.Percent == row.Level && result.Charging == row.Charging &&
                captures.Where(s => s.Stage == ResponseStage).All(s => s.Hex != null && !Convert.FromHexString(s.Hex).Contains((byte)0xA5)),
                row.Name + " redacted replay");
            check(BatteryReplay.Replay(query, [collection with { ReportIds = "IN[] OUT[] FEATURE[]" }]).Percent == null &&
                BatteryReplay.Replay(query with { Receiver = "other" }, [collection]).Percent == null &&
                BatteryReplay.Replay(query with { Model = "other" }, [collection]).Percent == null &&
                BatteryReplay.Replay(query with { Samples = captures[..^1] }, [collection]).Percent == null,
                row.Name + " replay rejects wrong identity, HID reports and incomplete evidence");
        }

        var jbl = Find(0x0ECB, 0x206B);
        var swapped = new TestLink { OnFeature = _ => Frame(65, JblBattery, 50) };
        check(Read(new(swapped, 0, 0, 65), jbl, null).Level == -1 && swapped.Queries.Count == 1,
            "JBL rejects a different HID report ID");
        var aula = Find(0x38A6, 0x0001);
        check(ExtraDeviceRoutes.Find(aula.Vid, aula.Pid, "AULA-A700")?.Reader != aula.Reader &&
            !aula.Matches("MI_00", "USB Audio", 0xFF90, 1, 64, 64, 0) &&
            Decode(aula, [0x55, 0x65, 50, 0]) is { Level: 50, ChargingKnown: false },
            "AULA A700 collision and external power without charging evidence");

        var razer = Find(0x1532, 0x051C);
        byte[] charging = [0xFF, 0x0F, 5, 0xFE, 0x12, 4, 0x1F, 8, 5, 0, 0, 9, 0x10, 0x80, 80];
        check(Decode(razer, charging) is { Level: -1, Charging: true, Status: State.Charging } &&
            Decode(razer, charging[..14]) == null, "Razer charging omits the frozen battery step");
        var chargingOnly = new TestLink { OnFeature = _ => Frame(64, charging) };
        var traceOnly = new BatteryReplay.Trace();
        var chargingStatus = Read(new(chargingOnly, 0, 0, 64), razer, traceOnly);
        var chargingChannel = new BatteryReplay.Collection("headset", 1, razer.Vid, razer.Pid, razer.Model, 0xFF00,
            1, 0, 0, 64, false, false, InterfaceLabel: "MI_05", ReportIds: "IN[] OUT[] FEATURE[FF]");
        check(chargingStatus is { Level: -1, Charging: true } &&
            BatteryReplay.Replay(new("headset", 1, razer.Reader, "Charging", razer.Model, null, traceOnly.Snapshot()),
                [chargingChannel]) is { Percent: null, Charging: true, ValueKind: "captured-redacted" },
            "charging-only replay preserves unknown level");

        InstanceScope.BeginScan();
        const string path = @"\\?\hid#vid_1532&pid_051c&mi_05&col02#nari";
        string instance = InstanceScope.Register(path, [(@"USB\VID_1532&PID_051C\nari", "usbccgp")]);
        var bucket = new HidDiscovery.Bucket { Vid = razer.Vid, Pid = razer.Pid, InstanceId = instance, Path = path, Product = razer.Model };
        var channel = new HidDiscovery.VendorCollectionInfo { Vid = razer.Vid, Pid = razer.Pid, Path = path, Feature = 64,
            UsagePage = 0xFF00, Usage = 1, Product = razer.Model };
        HidDiscovery.QueryExtraDevices(new() { [instance] = bucket }, [channel], false, null,
            (_, _, _, _, _, _) => chargingStatus);
        check(bucket.ToDevice() is { Name: "Razer Nari", Level: -1, Charging: true, PeripheralConfirmed: true },
            "charging-only status identifies the headset while its percent remains unknown");
        InstanceScope.BeginScan();

        charging[1] = 1;
        var stale = new TestLink { OnFeature = _ => Frame(64, charging) };
        check(Read(new(stale, 0, 0, 64), razer, null).Level == -1 && stale.Now == 500 && stale.Queries.Count == 5,
            "Razer stale mailbox reaches its bounded timeout");

        var g325 = Find(0x046D, 0x0B21);
        byte[] overflow = [0x50, 0x23, 0x0B, 0, 3, 0x10, 0, 6, 0, 7, 0x0A, 0x59, 101, 2];
        check(Decode(g325, overflow) == null && Decode(g325, overflow[..12]) == null,
            "G325 rejects out-of-range and truncated battery packets");
        overflow[12] = 50;
        overflow[13] = 7;
        check(Decode(g325, overflow) is { Level: 50, ChargingKnown: false }, "G325 unknown charging code");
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
            return OnFeature?.Invoke(id) is { } report && report.Length == length ? report : null;
        }
        public void Delay(int ms) => Now += ms;
    }
}
