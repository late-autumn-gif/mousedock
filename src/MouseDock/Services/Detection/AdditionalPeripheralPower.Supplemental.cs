using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using static MouseDock.Services.Detection.ExpansionFacts;
using Reading = MouseDock.Services.Detection.ReferenceBatteryProtocol.Reading;

namespace MouseDock.Services.Detection;

internal static partial class AdditionalPeripheralPower
{
    internal const string Sinowealth = "SinowealthMousePower";
    internal const string RkMg6 = "RkMg6MousePower";
    internal const string CherryM50 = "CherryM50Power";
    internal const string CoolerMaster = "CoolerMasterMousePower";
    internal const string Urx = "UrxViaBatteryPower";
    internal const string RazerBoard = "RazerKeyboardFeaturePower";
    internal const string DareuBoard = "DareuTogranKeyboardPower";
    internal const string SxsPad = "SxsW910Power";
    internal const string AlienwareBoard = "AlienwareKeyboardPower";
    internal const string AjazzBoard = "AjazzAk980Power";
    internal const string RogBoard = "RogDedicatedKeyboardPower";

    private static readonly Profile[] ContinuedProfiles =
    [
        new(0x391D, 0x102D, "VGN Dragonfly F2 MasterGT", Compx, Interface: 1, Variant: 1),
        new(0x391D, 0x1A1A, "VGN Dragonfly 3 MasterGT", Compx, Interface: 1, Variant: 1),
        new(0x391D, 0x1A2F, "VGN Dragonfly Y2 V2 MasterGT", Compx, Interface: 1, Variant: 1),
        new(0x391D, 0x1A30, "VGN Dragonfly F2 Turbo", Compx, Interface: 1, Variant: 1),
        new(0x391D, 0x1A31, "VGN Dragonfly F2 Turbo+", Compx, Interface: 1, Variant: 1),
        new(0x391D, 0x1A32, "VGN Dragonfly F1 V2 SE+", Compx, Interface: 1, Variant: 1),
        new(0x3710, 0x5406, "Pulsar TenZ Signature Edition (XS-1)", Compx, Interface: 1),
        new(0x3710, 0x3415, "Pulsar TenZ Signature Edition (XS-1)", Compx, Wired: true, Interface: 1),
        Glorious(0x2022, "Model O"), Glorious(0x2011, "Model O", true),
        Glorious(0x2023, "Model D"), Glorious(0x2012, "Model D", true),
        Glorious(0x2024, "Model O-"), Glorious(0x2013, "Model O-", true),
        Glorious(0x2025, "Model D-"), Glorious(0x2014, "Model D-", true),
        Glorious(0x2027, "Model O PRO"),
        Glorious(0x2033, "Model O 2"),
        Glorious(0x2034, "Model D 2 PRO"), Glorious(0x2036, "Model D 2 PRO"), Glorious(0x201A, "Model D 2 PRO", true),
        new(0x3770, 0x0136, "Hitscan Hyperlight X", Sinowealth, Wired: true),
        new(0x3770, 0x0194, "Hitscan Hyperlight N", Sinowealth, Wired: true),
        new(0x2E3C, 0x00A6, "Royal Kludge MG6 Pro", RkMg6),
        new(0x2E3C, 0x00E6, "Royal Kludge MG6 Pro", RkMg6),
        new(0x2E3C, 0x00A5, "Royal Kludge MG6 Pro", RkMg6, Wired: true),
        new(0x2E3C, 0x00E5, "Royal Kludge MG6 Pro", RkMg6, Wired: true),
        new(0x046A, 0x01D3, "CHERRY XTRFY M50 Wireless", CherryM50),
        new(0x2516, 0x0169, "Cooler Master MM712", CoolerMaster, Wired: true, Interface: 3),
        new(0x2516, 0x0167, "Cooler Master MM731", CoolerMaster, Wired: true, Interface: 3),

        new(0x36B0, 0x3002, "URX Core75", Urx, Interface: 1, Product: "URX Core75 Wireless"),
        new(0x413C, 0x211D, "Alienware Pro Wireless Gaming Keyboard", AlienwareBoard,
            Interface: 1, Product: "Alienware Pro KB Gaming Receiver"),
        RazerKeyboard(0x025A, "BlackWidow V3 Pro", 2, 0x3F, true),
        RazerKeyboard(0x0290, "DeathStalker V2 Pro", 2), RazerKeyboard(0x0292, "DeathStalker V2 Pro", 3, 0x1F, true),
        RazerKeyboard(0x0296, "DeathStalker V2 Pro TKL", 2), RazerKeyboard(0x0298, "DeathStalker V2 Pro TKL", 3, 0x1F, true),
        RazerKeyboard(0x0271, "BlackWidow V3 Mini HyperSpeed", 3), RazerKeyboard(0x0258, "BlackWidow V3 Mini HyperSpeed", 3, 0x1F, true),
        RazerKeyboard(0x02BA, "BlackWidow V4 Mini HyperSpeed", 3), RazerKeyboard(0x02B9, "BlackWidow V4 Mini HyperSpeed", 3, 0x1F, true),
        RazerKeyboard(0x02D5, "BlackWidow V4 Tenkeyless HyperSpeed", 2), RazerKeyboard(0x02D7, "BlackWidow V4 Tenkeyless HyperSpeed", 3, 0x1F, true),
        WiredEvision("VGN S99", "VGN S99"), WiredEvision("VGN S99", "S99"),
        WiredEvision("VGN V98 Pro", "VGN V98Pro"),
        WiredEvision("VGN V98 Pro V2", "VGN V98Pro V2"),
        WiredEvision("VGN N75 Pro", "VGN N75 PRO"),
        WiredEvision("VGN VXE75", "VGN VXE75"),
        WiredEvision("VXE V87", "VXE V87"), WiredEvision("VXE V87", "VXE V87 RGB"),
        new(0x0B05, 0x193C, "ROG Falchion", RogBoard, Interface: 1, Variant: 10),
        new(0x0B05, 0x193E, "ROG Falchion", RogBoard, Interface: 1, Variant: 10),
        new(0x0B05, 0x1B04, "ROG Falchion RX Low Profile", RogBoard, Variant: 10),
        new(0x0B05, 0x1A83, "ROG Azoth", RogBoard, Wired: true, Interface: 1, Variant: 5),
        new(0x260D, 0x0046, "DAREU EK75 Pro", DareuBoard, Wired: true),
        new(0x0C45, 0x8039, "AJAZZ AK980 PRO", AjazzBoard, Wired: true, Interface: 2, Product: "AK980 PRO"),
        new(0xB6A4, 0x4101, "SXS-W910", SxsPad, Interface: 2, Product: "K100 Keyboard")
    ];
    internal static IReadOnlyList<Profile> FollowupProfiles { get; } = Array.AsReadOnly(ContinuedProfiles);

    private static Profile Glorious(ushort pid, string model, bool wired = false) =>
        new(0x258A, pid, "Glorious " + model + (model.EndsWith("D 2 PRO", StringComparison.Ordinal) ? "" : " Wireless"),
            Sinowealth, Wired: wired, Interface: 2);

    private static Profile RazerKeyboard(ushort pid, string model, int mi, byte transaction = 0x9F, bool wired = false) =>
        new(0x1532, pid, "Razer " + model, RazerBoard, Wired: wired, Interface: mi, Variant: transaction);

    private static byte[] SupplementalRequest(Profile p, byte argument) => p.Family switch
    {
        Sinowealth => Packet(p.Output, 0, 0, 0, 2, 2, 0, 0x83),
        RkMg6 => Packet(p.Output, 0, 1, 1, 2, 1),
        CherryM50 => Packet(p.Output, 0xA0, 2),
        CoolerMaster => Packet(p.Output, 0, 0x46, 0x81),
        Urx => Packet(p.Output, 0, 8, 0, 7),
        RazerBoard => RazerBatteryFeature.Request(p.Variant, argument),
        DareuBoard => p.Wired ? Packet(p.Output, 0x0A, 0, 4, 7, 0x80) :
            Packet(p.Output, 0x0A, 0x10, 3, 7, 0x80),
        DareuMouse => Packet(p.Output, 0x0A, 0, 3, 7, 0x80),
        SxsPad => Packet(p.Output, 6, 0, 1, 0x81, argument, 0, 0, 0, 3),
        AlienwareBoard => Packet(p.Output, 0, 0x0E, 0xA1),
        AjazzBoard => Packet(p.Output, 0, 0xAA, 0x10, 0x30, 0, 0, 0, 1),
        RogBoard => Packet(p.Output, 0, 0x12, 1),
        _ => ExtendedRequest(p, argument)
    };

    private static byte[] ReadSupplementalFeature(Profile p, ExpansionWire wire, byte[] request, Func<byte[], bool> accepts)
    {
        wire.CheckTime();
        Require(wire.Feature == request.Length && wire.Link.SetFeature(request), "Battery Feature query failed");
        int delay = p.Family switch
        {
            Endgame4k => 150, Sinowealth => 200, SxsPad => 70, DareuBoard or DareuMouse => 35, StingerCore => 20,
            GWolvesWired => 50, _ => 100
        };
        int attempts = p.Family switch { VaxeePower => 6, StingerCore => 10, GWolvesWired => 15, _ => 3 };
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            wire.Link.Delay(delay);
            wire.CheckTime();
            var response = wire.Link.GetFeature(p.FeatureId, wire.Feature);
            wire.CheckTime();
            if (response?.Length == p.Input && !response.AsSpan().SequenceEqual(request) && accepts(response)) return response;
        }
        return null;
    }

    private static bool ReadRazerKeyboard(Profile p, byte command, byte[] raw, out byte value) =>
        RazerBatteryFeature.TryRead(raw, p.Variant, command, out value) && raw[^1] == 0;

    private static Reading DecodeSupplemental(Profile p, byte[] request, byte[] raw)
    {
        switch (p.Family)
        {
            case Sinowealth:
                return raw is [0, 0xA1 or 0xA2, 0, 2, 2, 0, 0x83, <= 1, <= 100, ..] &&
                    (p.Vid is not (0x258A or 0x373E) || raw[1] == 0xA1) ? Value(raw[8], p.Vid == 0x3770 ? raw[7] == 1 : null) : null;
            case RkMg6:
                if ((raw[0] & 0x1F) != 1 || (raw[1] & 0x0F) != 1 || raw[2] != 2 || (raw[3] & 0x10) == 0) return null;
                int battery = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(6));
                return battery <= 100 ? Value(battery) : null;
            case CherryM50:
                return raw is [0xA1, 2, 4, 1, 0x18, 0, 2, 0x11, ..] &&
                    raw[20] == 2 && raw[21] == 0x25 && raw[22] is >= 1 and <= 100 ? Value(raw[22]) : null;
            case CoolerMaster:
                return raw is [0x47, 0x81, ..] && raw[10] is >= 1 and <= 100 &&
                    raw[11] <= 1 && raw[12] == 0 ? Value(raw[10], raw[11] == 1) : null;
            case Urx:
                return raw is [8, 0, 7, > 0 and <= 100, ..] ? Value(raw[3]) : null;
            case RazerBoard:
                return ReadRazerKeyboard(p, 0x80, raw, out byte value)
                    ? Value((value * 100 + 127) / 255) : null;
            case DareuMouse:
                return raw is [0x0A, 2, _, 7, 0x80, _, _, _, <= 100, 0 or 100, ..] &&
                    (raw[8] != 0 || raw[9] != 0) ? Value(raw[8]) : null;
            case DareuBoard when !p.Wired:
                return raw is [0x0A, 0x12, _, 7, 0x80, _, _, _, >= 1 and <= 100, 0 or 100, ..] ? Value(raw[8]) : null;
            case DareuBoard:
                if (raw is not [0x0A, 2, _, 7, 0x80, _, _, <= 1, _, _, ..] ||
                    raw[9] is not (0 or 100) || raw[8] > 100) return null;
                return Value(raw[8], raw[7] == 1);
            case SxsPad:
                if (raw is not [6, 0, 1, 0x81, _, 0, 0, 0, 3, 1, _, ..] ||
                    raw[4] != request[4] || (raw[10] & 0x7F) > 100) return null;
                return Value(raw[10] & 0x7F, (raw[10] & 0x80) != 0);
            case AlienwareBoard:
                return raw is [0x0E, 0xA1, >= 1 and <= 100, 0 or 4, ..] ? Value(raw[2], raw[3] == 4) : null;
            case AjazzBoard:
                return raw is [0x55, 0x10, _, 0, 0, ..] && raw.AsSpan(12, 4).SequenceEqual(new byte[] { 0x45, 0x0C, 0x39, 0x80 }) &&
                    raw[24] == 0 && raw[25] is >= 1 and <= 100 ? Value(raw[25]) : null;
            case RogBoard:
                return raw is [0x12, 1, ..] && raw[p.Variant] is >= 1 and <= 100 && raw[8] <= 1
                    ? Value(raw[p.Variant], raw[8] == 1) : null;
            default:
                return DecodeExtended(p, request, raw);
        }
    }

    private static byte[] RedactSupplemental(Profile p, byte[] raw)
    {
        if (p.Family == RazerBoard)
        {
            var sample = RazerBatteryFeature.Request(p.Variant, raw[8]);
            sample[1] = 2;
            sample[10] = raw[10];
            sample[89] ^= raw[10];
            return sample;
        }
        return p.Family switch
        {
            CherryM50 => PassiveBatteryNotifications.Mask(raw, 0, 1, 2, 3, 4, 5, 6, 7, 20, 21, 22),
            AjazzBoard => PassiveBatteryNotifications.Mask(raw, 0, 1, 3, 4, 12, 13, 14, 15, 24, 25),
            RkMg6 => PassiveBatteryNotifications.Mask(raw, 0, 1, 2, 3, 6, 7),
            CoolerMaster => PassiveBatteryNotifications.Mask(raw, 0, 1, 10, 11, 12),
            RogBoard => PassiveBatteryNotifications.Mask(raw, 0, 1, 8, p.Variant),
            DareuBoard or DareuMouse => PassiveBatteryNotifications.Mask(raw, 0, 1, 3, 4, 7, 8, 9),
            Sinowealth => Packet(raw.Length, raw[..9]),
            SxsPad => Packet(raw.Length, raw[..11]),
            _ => RedactExtended(p, raw)
        };
    }
}
