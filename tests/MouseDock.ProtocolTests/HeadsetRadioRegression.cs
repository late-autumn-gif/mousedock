using MouseDock.Models;
using MouseDock.Services.Detection;
using System.Buffers.Binary;
using static MouseDock.Services.Detection.ExpansionFacts;
using static MouseDock.Services.Detection.HeadsetReceiverPower;
using State = MouseDock.Services.Detection.ReferenceBatteryProtocol.State;

internal static class HeadsetRadioRegression
{
    internal static void Run(Action<bool, string> check)
    {
        (ushort Vid, ushort Pid, string Model, ushort Page, ushort Usage, string Label, string Reports, int Level, State Status)[] cases =
        [
            (0x046D, 0x0AF7, "Logitech G PRO X 2 LIGHTSPEED", 0xFFA0, 1, "MI_03", "IN[51] OUT[51] FEATURE[]", 73, State.Charging),
            (0x046D, 0x0B18, "Logitech G522 LIGHTSPEED", 0xFFA0, 1, "MI_03", "IN[50] OUT[50] FEATURE[]", 73, State.Charging),
            (0x046D, 0x0B35, "Logitech ASTRO A20 X", 0xFFA0, 1, "MI_05", "IN[50] OUT[50] FEATURE[]", 73, State.Charging),
            (0x9886, 0x002C, "ASTRO A50 Gen 4", 0xFF32, 0x74, "MI_04", "IN[02] OUT[02] FEATURE[]", 95, State.Charging),
            (0x9886, 0x0015, "ASTRO A50 Gen 3", 0xFF31, 0x74, "MI_04", "IN[02] OUT[02] FEATURE[]", 64, State.Online),
            (0x9886, 0x0014, "ASTRO A50 Gen 3", 0xFF31, 0x74, "MI_04", "IN[02] OUT[02] FEATURE[]", 64, State.Online),
            (0x9886, 0x0018, "ASTRO A50 Gen 3", 0xFF32, 0x74, "MI_04", "IN[02] OUT[02] FEATURE[]", 64, State.Online),
            (0x9886, 0x001D, "ASTRO A50 Gen 3", 0xFF31, 0x74, "MI_04", "IN[02] OUT[02] FEATURE[]", 64, State.Online),
            (0x9886, 0x0026, "ASTRO A50 Gen 3", 0xFF32, 0x74, "MI_04", "IN[02] OUT[02] FEATURE[]", 64, State.Online),
            (0x9886, 0x002A, "ASTRO A50 Gen 4", 0xFF31, 0x74, "MI_04", "IN[02] OUT[02] FEATURE[]", 95, State.Charging),
            (0x9886, 0x002D, "ASTRO A50 Gen 4", 0xFF32, 0x74, "MI_04", "IN[02] OUT[02] FEATURE[]", 95, State.Charging),
            (0x1532, 0x057C, "Razer BlackShark V3 X HyperSpeed", 0xFF82, 1, "MI_00", "IN[] OUT[] FEATURE[07]", 72, State.Online),
            (0x1532, 0x056C, "Razer Kraken V4", 0xFF14, 1, "MI_05", "IN[02] OUT[02] FEATURE[]", 72, State.Charging),
            (0x1532, 0x057D, "Razer BlackShark V3 X HyperSpeed", 0xFF00, 1, "MI_00", "IN[] OUT[] FEATURE[07]", 72, State.Charging),
            (0x3654, 0x6901, "DARKRIM SHADOW", 0xFF02, 2, "MI_03", "IN[00] OUT[00] FEATURE[]", 64, State.Charging)
        ];
        foreach (var row in cases)
        {
            var profile = Find(row.Vid, row.Pid);
            int input = profile.Input ?? 0;
            int output = profile.Output ?? 0;
            int feature = profile.Feature ?? 0;
            var route = ExtraDeviceRoutes.Find(row.Vid, row.Pid, "USB Audio");
            check(route is { Kind: DeviceKind.Headset, DiscoveredKind: DeviceKind.Other } &&
                route.LiveSampleName == row.Model && route.Reader == profile.Reader &&
                DeviceRoutes.Find(row.Vid, row.Pid, "USB Audio")?.Reader == route.Reader,
                row.Model + " normal discovery route");

            var link = new Link(profile);
            var trace = new BatteryReplay.Trace();
            var live = Read(new(link, input == 65 ? 64 : input, output, feature), profile, trace);
            check(live.Level == row.Level && live.Status == row.Status && live.Model == row.Model,
                row.Model + " fresh battery response");
            byte[] bad = (byte[])link.Commands[0].Clone();
            bad[^1] ^= 1;
            check(link.Commands.All(packet => IsRadioQuery(profile, packet)) && !IsRadioQuery(profile, bad),
                row.Model + " only read-only output templates are admitted");

            var channel = new BatteryReplay.Collection("headset", 1, row.Vid, row.Pid, "USB Audio",
                row.Page, row.Usage, input, output, feature, false, false, InterfaceLabel: row.Label, ReportIds: row.Reports);
            var samples = trace.Snapshot();
            var query = new BatteryReplay.Query("headset", 1, profile.Reader, live.Status.ToString(), row.Model, live.Level, samples);
            check(BatteryReplay.Replay(query, [channel]) is { ValueKind: "captured-redacted" } replay &&
                replay.Percent == row.Level && replay.Model == row.Model &&
                samples.Where(sample => sample.Stage == ResponseStage).All(sample =>
                    !Convert.FromHexString(sample.Hex!).AsSpan().Contains((byte)0xAB)),
                row.Model + " redacted replay");
            var wrongSequence = (BatteryReplay.Sample[])samples.Clone();
            wrongSequence[^1] = wrongSequence[^1] with { Sequence = unchecked((byte)(wrongSequence[^1].Sequence + 1)) };
            check(BatteryReplay.Replay(query with { Model = "Other headset" }, [channel]).Percent == null &&
                BatteryReplay.Replay(query with { Samples = wrongSequence }, [channel]).Percent == null &&
                BatteryReplay.Replay(query, [channel with { ReportIds = "IN[] OUT[] FEATURE[]" }]).Percent == null &&
                BatteryReplay.Replay(query, [channel with { Receiver = "different headset" }]).Percent == null,
                row.Model + " rejects the wrong model, report ID, instance and sequence");

            var silent = new Link(profile) { Silent = true };
            check(Read(new(silent, input == 65 ? 64 : input, output, feature), profile, null).Level == -1 &&
                silent.Commands.Count == 1 && silent.Now <= 810, row.Model + " silent receiver does not claim a battery");
        }

        var v3xUsb = Find(0x1532, 0x057C);
        var cable = new Link(v3xUsb);
        check(v3xUsb.Transport == "USB" &&
            Read(new(cable, 0, 0, 64), v3xUsb, null) is { Level: 72, ChargingKnown: false } &&
            cable.Commands.Count == 1 && Read(new(new Link(v3xUsb) { Corrupt = true }, 0, 0, 64), v3xUsb, null).Level < 0,
            "BlackShark cable sends only the verified percentage query and requires the reply checksum");
        var astro = Find(0x9886, 0x002C);
        var dropped = new Link(astro) { Disconnect = true };
        check(Read(new(dropped, 64, 64), astro, null).Level == -1 && dropped.Commands.Count == 3,
            "ASTRO rejects cached battery on link loss after the battery read");
        var darkrim = Find(0x3654, 0x6901);
        var corrupt = new Link(darkrim) { Corrupt = true };
        check(DarkrimCrc("123456789"u8) == 0x29B1 && Read(new(corrupt, 64, 65), darkrim, null).Level == -1,
            "DARKRIM CRC vector and corrupted reply");
        var centurion = Find(0x046D, 0x0B18);
        var ghub = new Link(centurion) { OtherSoftware = true };
        check(Read(new(ghub, 64, 64), centurion, null).Level == -1, "G HUB frames cannot masquerade as a Centurion reply");
        var barracuda = ExtraDeviceRoutes.Find(0x1532, 0x053C, "USB Audio");
        check(barracuda is { Kind: DeviceKind.Headset, LiveSampleName: "Razer Barracuda 2.4" } &&
            HeadsetExpansionProfiles.Find(0x1532, 0x053C, "USB Audio") == "BarracudaPa",
            "Barracuda 2.4 owns the documented PA route");
        byte[] wrong = HeadsetExpansionRazerPa.Request(false);
        wrong[8] = 0xFE;
        check(HeadsetExpansionRazerPa.IsBarracudaQuery(HeadsetExpansionRazerPa.Request(false)) &&
            !HeadsetExpansionRazerPa.IsBarracudaQuery(wrong), "Barracuda accepts only the PA status sequence");
        var pa = new BarracudaLink();
        var paTrace = new BatteryReplay.Trace();
        var data = HeadsetExpansionRazerPa.Read(new(pa, 64, 64, trace: paTrace, budget: 10000), false);
        check(data is { Level: 73, ChargingKnown: false } && pa.Commands.Count == 6 &&
            pa.Commands[2].SequenceEqual(HeadsetExpansionRazerPa.Request(false, false)) &&
            pa.Commands[5].SequenceEqual(HeadsetExpansionRazerPa.Request(false, false)),
            "Barracuda reads fresh battery twice and exits each PA session");
        var paChannel = new BatteryReplay.Collection("pa", 1, 0x1532, 0x053C, "USB Audio",
            0xFF00, 1, 64, 64, 0, false, false, ReportIds: "IN[01] OUT[01] FEATURE[]");
        var paReplay = new BatteryReplay.Query("pa", 1, barracuda.Reader, "Online", barracuda.LiveSampleName, 73, paTrace.Snapshot());
        check(BatteryReplay.Replay(paReplay, [paChannel]) is { Percent: 73, Charging: null, ValueKind: "captured-redacted" } &&
            BatteryReplay.Replay(paReplay with { Samples = paReplay.Samples[..^1] }, [paChannel]).Percent == null,
            "Barracuda replay needs two complete read-only sessions");
    }

    private sealed class BarracudaLink : ReferenceBatteryProtocol.ILink
    {
        internal readonly List<byte[]> Commands = [];
        private byte[]? response;
        public long Now { get; private set; }
        public bool Write(byte[] request, int timeoutMs)
        {
            Commands.Add(request);
            if (request[8] == 0x21)
            {
                response = Packet(64, 1, 0x80, 0, 0x50, 0x49, 8);
                response[13] = 0x21; response[14] = 1; response[15] = 1; response[16] = 73;
            }
            return true;
        }
        public byte[]? Read(int timeoutMs)
        {
            var reply = response;
            response = null;
            Now += reply == null ? timeoutMs : 1;
            return reply;
        }
        public bool SetFeature(byte[] request) => throw new InvalidOperationException();
        public byte[]? GetFeature(byte id, int length) => throw new InvalidOperationException();
        public void Delay(int milliseconds) => Now += milliseconds;
    }

    private sealed class Link(Profile profile) : ReferenceBatteryProtocol.ILink
    {
        private readonly Queue<byte[]> responses = new();
        internal readonly List<byte[]> Commands = [];
        internal bool Silent, Disconnect, Corrupt, OtherSoftware;
        public long Now { get; private set; }

        private bool Send(byte[] packet)
        {
            Commands.Add(packet);
            if (Silent) return true;
            responses.Enqueue(Respond(packet));
            return true;
        }

        private byte[] Respond(byte[] request)
        {
            switch (profile.Radio)
            {
                case RadioProtocol.Centurion:
                    byte software = OtherSoftware ? (byte)1 : (byte)0x0B;
                    byte[] payload = Commands.Count switch
                    {
                        1 => [0, software, 6, 0xAB],
                        2 => [6, 0x10, 0, 4, 0, 0, software, 9, 0xAB],
                        _ => [6, 0x10, 0, 6, 0, 9, software, 73, 0, 1, 0xAB]
                    };
                    return request[0] == 0x51
                        ? Packet(64, [0x51, (byte)(payload.Length + 1), 0, .. payload])
                        : Packet(64, [0x50, 0x23, (byte)(payload.Length + 1), 0, .. payload]);
                case RadioProtocol.AstroGen3:
                case RadioProtocol.AstroGen4:
                    if (request[1] == 0x54) return Packet(64, 2, 2, 1, Disconnect && Commands.Count == 3 ? (byte)0 : (byte)2);
                    if (request[1] == 0x7C) return Packet(64, 2, 2, 1, 0xDF, 0xAB);
                    var gen3 = Packet(64, 2, 2, 16);
                    gen3[15] = 2; gen3[16] = 4; gen3[17] = 64; gen3[22] = 0xAB;
                    return gen3;
                case RadioProtocol.Kraken:
                    var kraken = Packet(64, 2, 0, request[2], 0, 0, 0, 5, 0, 0x80, 0x80,
                        request[10], 1, 1, Commands.Count == 1 ? (byte)72 : (byte)1);
                    kraken[20] = 0xAB;
                    for (int i = 0; i < 62; i++) kraken[62] ^= kraken[i];
                    return kraken;
                case RadioProtocol.BlackSharkV3X:
                    var v3x = Packet(64, 7, 2, request[2], 0, 0, 0, 2, 7, request[8], 0,
                        Commands.Count == 1 ? (byte)72 : (byte)1, 0xAB);
                    for (int i = 3; i < 62; i++) v3x[62] ^= v3x[i];
                    if (Corrupt) v3x[62] ^= 1;
                    return v3x;
                case RadioProtocol.Darkrim:
                    var report = Packet(64, 0xFE, request[2], 0x10, 0, 2, 0, 0, 6, 0, 1, 1, 0xC0, 2, 1, 0xAB);
                    BinaryPrimitives.WriteUInt16BigEndian(report.AsSpan(15), DarkrimCrc(report.AsSpan(0, 15)));
                    if (Corrupt) report[11] ^= 1;
                    return report;
                default:
                    throw new InvalidOperationException();
            }
        }

        public byte[]? Read(int timeoutMs)
        {
            Now += responses.Count == 0 ? timeoutMs : 1;
            return responses.TryDequeue(out var data) ? data : null;
        }

        public bool Write(byte[] request, int timeoutMs) => Send(request);
        public bool SetFeature(byte[] request) => Send(request);
        public byte[]? GetFeature(byte id, int length) => id == 7 && length == 64 && responses.TryDequeue(out var data) ? data : null;
        public void Delay(int milliseconds) => Now += milliseconds;
    }
}
