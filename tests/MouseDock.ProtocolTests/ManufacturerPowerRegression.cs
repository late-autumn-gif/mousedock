using System.Buffers.Binary;
using MouseDock.Models;
using MouseDock.Services.Detection;
using static MouseDock.Services.Detection.AdditionalPeripheralPower;
using static MouseDock.Services.Detection.ExpansionFacts;

internal static class ManufacturerPowerRegression
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool ok, string detail)
        {
            if (!ok) throw new InvalidOperationException("Manufacturer battery: " + detail);
            checks++;
        }

        Check(NewManufacturerProfiles.Where(p => p.Kind == DeviceKind.Mouse).Select(p => p.Model).Distinct().Count() == 22,
            "twenty-two USB mouse models");
        Check(NewManufacturerProfiles.Where(p => p.Kind == DeviceKind.Keyboard).Select(p => p.Model).Distinct().Count() == 20,
            "twenty keyboard models");
        Check(NewLamzuAuroraProfiles.Select(p => p.Model).Distinct().Count() == 15 &&
            NewLamzuAuroraProfiles.All(p => p.Wired && p.Kind == DeviceKind.Mouse), "fifteen LAMZU direct USB models");
        Check(new ushort[] { 0x0001, 0x0003, 0x0036, 0x0048, 0x0054 }.All(pid => Find(0x37B0, pid) == null),
            "shared LAMZU 1K and 8K receivers cannot inherit a direct model");
        foreach (var original in NewManufacturerProfiles.Concat(NewLamzuAuroraProfiles))
        {
            var lengths = original.Family == AjazzWireless ? new[] { 33, 65 } : new[] { original.Output };
            foreach (int length in lengths)
            {
                var profile = original.BindReportLength(length, length);
                var (page, usage) = profile.Family switch
                {
                    GWolvesWired or LamzuAuroraWired => ((ushort)0xFFFF, (ushort)0),
                    "AulaHfdKeyboardPower" => ((ushort)0xFF68, (ushort)0x61),
                    Compx or LofreeFlowLite => ((ushort)0xFF02, (ushort)2),
                    _ => ((ushort)0xFF60, (ushort)0x61)
                };
                string product = profile.Product ?? profile.Model;
                var route = ExtraDeviceRoutes.Find(profile.Vid, profile.Pid, product);
                Check(route?.Reader == profile.Reader && route.LiveSampleName == profile.Model &&
                    route.Transport == (profile.Wired ? "USB" : "2.4G"), profile.Model + " live identity route");
                int input = profile.FeatureOnly ? 0 : length, feature = profile.FeatureOnly ? length : 0;
                string label = $"MI_{profile.Interface ?? 2:X2}/COL_01";
                Check(profile.Matches(label, page, usage, input, input, feature) &&
                    !profile.Matches(label, 1, usage, input, input, feature), profile.Model + " collection shape");
                if (profile.Product != null)
                    Check(Find(profile.Vid, profile.Pid, "Generic Receiver")?.Reader != profile.Reader, "reject shared PID without product");

                var link = new TestLink(q =>
                {
                    Check(QueryAllowed(profile, q), profile.Model + " known read command");
                    var modified = q.ToArray(); modified[^2] ^= 1;
                    Check(!QueryAllowed(profile, modified), profile.Model + " rejects writes outside the listed commands");
                    return Reply(profile, q);
                });
                var trace = new BatteryReplay.Trace();
                var sample = ReadWire(profile, new(link, profile.Input, profile.Output, feature), trace);
                Check(sample.Level == 76 && sample.Model == profile.Model && link.Sends == profile.Exchanges,
                    profile.Model + " reads valid battery");
                Check(sample.ChargingKnown == (profile.ChargingConfirmed || profile.Family is LofreeFlowLite or GWolvesWired or LamzuAuroraWired),
                    profile.Model + " correct charging capability");
                var collection = new BatteryReplay.Collection("receiver", 1, profile.Vid, profile.Pid, product, page, usage,
                    input, input, feature, false, false, InterfaceLabel: label,
                    ReportIds: profile.FeatureOnly ? "IN[] OUT[] FEATURE[00]" : $"IN[{profile.InputReport:X2}] OUT[{profile.Report:X2}] FEATURE[]");
                var query = new BatteryReplay.Query("receiver", 1, profile.Reader, sample.Status.ToString(), sample.Model, 76, trace.Snapshot());
                Check(BatteryReplay.Replay(query, [collection]).Percent == 76, profile.Model + " diagnostic replay");
                var silent = new TestLink(_ => null);
                Check(ReadWire(profile, new(silent, profile.Input, profile.Output, feature), null).Level < 0, profile.Model + " silent device");
            }
        }

        var gw = Find(0x33E4, 0x3808);
        foreach (byte[] invalid in new[] { Packet(64, 0, 0xA1, 0, 2, 2, 0, 0x83, 1, 76),
            Packet(65, 0, 0xA0, 0, 2, 2, 0, 0x83, 1, 76), Packet(65, 0, 0xA1, 0, 2, 2, 0, 0x83, 1, 101) })
            Check(ReadWire(gw, new(new TestLink(_ => invalid), 65, 65, 65), null).Level < 0, "G-Wolves malformed or sleeping frame");
        Check(Find(0x33E4, 0x3854) == null, "G-Wolves shared receiver is outside the new wired routes");
        var mini = Find(0x33E4, 0x2119);
        var lupine = Find(0x33E4, 0x9929);
        Check(mini is { Family: Compx, Wired: true, Model: "G-Wolves VUK Mini" } &&
            lupine is { Family: Compx, Wired: true, Model: "G-Wolves Lupine II" } &&
            !mini.Matches("MI_01/COL_01", 0xFF02, 2, 65, 65, 0),
            "G-Wolves CompX selects exact USB identities and report lengths");
        var battery = CompxReply(100, 0);
        Check(Decode(mini!, battery) is { Level: 100, Charging: false } &&
            Decode(lupine!, CompxReply(0, 1)) is { Level: 0, Charging: true } &&
            Decode(lupine!, CompxReply(101, 1)) == null &&
            Decode(lupine!, CompxReply(76, 2)) == null &&
            Decode(lupine!, battery[..^1]) == null,
            "G-Wolves CompX battery and charging boundaries");
        battery[^1] ^= 1;
        Check(Decode(mini!, battery) == null && Decode(mini!, CompxMouseBattery.CreateQuery()) == null,
            "G-Wolves CompX rejects corruption and command echo");
        var aurora = Find(0x37B0, 0x0011);
        Check(!aurora.Matches("MI_03/COL_01", 0xFFFF, 0, 0, 0, 65) &&
            !aurora.Matches("MI_02/COL_01", 0xFFFF, 0, 0, 0, 64), "LAMZU rejects unrelated interfaces and sizes");
        foreach (byte[] invalid in new[] { Packet(65, 0, 0xA1, 0, 2, 2, 0, 0x83, 1, 0),
            Packet(65, 0, 0xA1, 0, 0, 2, 0, 0x83, 0, 70), Packet(65, 0, 0xA1, 0, 2, 2, 0, 0x83, 2, 70) })
            Check(ReadWire(aurora, new(new TestLink(_ => invalid), 65, 65, 65), null).Level < 0,
                "LAMZU rejects empty, wrong target and malformed charging reply");
        var aula = Find(0x38A6, 0x2737);
        Check(ReadWire(aula, new(new TestLink(q =>
        {
            var reply = Reply(aula, q)!;
            reply[14] ^= 1;
            return reply;
        }), 64, 65, 0), null).Level < 0, "AULA does not accept a different board PID");
        var flow = Find(0x3554, 0xFA0A, "2.4G Wireless Receiver");
        int reads = 0;
        Check(ReadWire(flow, new(new TestLink(q => ++reads == 4 ? null : Reply(flow, q)), 17, 17, 0), null).Level < 0,
            "Lofree discards battery when the wireless link ends mid-read");
        var ajazz = Find(0x0C45, 0xFEFE, "AJAZZ AK980 PRO 2.4G");
        var fallback = new TestLink(q => q[1] == 0x20 ? null : Reply(ajazz, q));
        Check(ReadWire(ajazz, new(fallback, 32, 33, 0), null).Level == 76 && fallback.Sends == 3,
            "AJAZZ 33-byte HFD fallback after no Sonix response");
        var sleeping = new TestLink(q =>
        {
            if (q[1] != 0x20) return Reply(ajazz, q);
            var reply = Packet(32, 0x20, 1, 0, 0, 1);
            reply[^1] = 0x22;
            return reply;
        });
        Check(ReadWire(ajazz, new(sleeping, 32, 33, 0), null).Level < 0 && sleeping.Sends == 1,
            "AJAZZ asleep Sonix receiver does not fall back to HFD");
        var otherBoard = new TestLink(q =>
        {
            if (q[1] == 0x20) return null;
            var reply = Reply(ajazz, q)!;
            reply[14] ^= 1;
            return reply;
        });
        Check(ReadWire(ajazz, new(otherBoard, 32, 33, 0), null).Level < 0, "AJAZZ 33-byte HFD rejects an unrelated board PID");
        ajazz = ajazz.BindReportLength(65, 65);
        Check(ReadWire(ajazz, new(new TestLink(q =>
        {
            var reply = Reply(ajazz, q)!;
            reply[24] = 0;
            return reply;
        }), 64, 65, 0), null).Level < 0, "AJAZZ does not attribute a wired response to its receiver");
        return checks;
    }

    private static byte[] CompxReply(byte level, byte charging)
    {
        var report = Packet(17, 8, 4, 0, 0, 0, 4, level, charging, 0x0F, 0xA0);
        report[^1] = (byte)(0x55 - report.Sum(b => (int)b));
        return report;
    }

    private static byte[] Reply(Profile profile, byte[] q)
    {
        switch (profile.Family)
        {
            case Compx:
                return CompxReply(76, 1);
            case GWolvesWired:
                return profile.Variant == 1 ? Packet(65, 0, 0xA2, 0, 2, 2, 0, 0x83, 1, 76) : Packet(65, 0, 0xA1, 2, 0x8F, 0, 1, 76);
            case LamzuAuroraWired:
                return Packet(65, 0, 0xA1, 0, 2, 2, 0, 0x83, 1, 76);
            case "AulaHfdKeyboardPower":
            case AjazzWireless when q[1] == 0xAA:
                var info = Packet(profile.Input, 0x55, 0x10, q[3]);
                BinaryPrimitives.WriteUInt16LittleEndian(info.AsSpan(12), profile.Vid);
                BinaryPrimitives.WriteUInt16LittleEndian(info.AsSpan(14), profile.Family == AjazzWireless ? (ushort)0x8039 : profile.Pid);
                info[24] = profile.Wired ? (byte)0 : (byte)2;
                info[25] = 76;
                return info;
            case VgnV4Cable:
                return Packet(64, 9, 0x87, 0, 0, 1, 0, 2, 76);
            case LofreeFlowLite:
                var flow = Packet(17, 8, q[1], 0, 0, 0, 0, q[1] == 3 ? (byte)1 : (byte)76, 1);
                flow[^1] = (byte)(0x55 - flow.Sum(b => (int)b));
                return flow;
            default:
                var sonix = Packet(profile.Input, 0x20, 1, 0, 76);
                sonix[^1] = 0x20 + 1 + 76;
                return sonix;
        }
    }

    private sealed class TestLink(Func<byte[], byte[]?> respond) : ReferenceBatteryProtocol.ILink
    {
        private byte[]? pending;
        internal int Sends;
        public long Now { get; private set; }
        public bool Write(byte[] request, int timeoutMs) { Sends++; pending = respond(request); return true; }
        public bool SetFeature(byte[] request) => Write(request, 0);
        public byte[]? Read(int timeoutMs) { var result = pending; pending = null; Now += result == null ? timeoutMs : 1; return result; }
        public byte[]? GetFeature(byte reportId, int length) => Read(1);
        public void Delay(int milliseconds) => Now += milliseconds;
    }
}
