using System;
using System.Collections.Generic;
using static MouseDock.Services.Detection.ExpansionFacts;
using Reading = MouseDock.Services.Detection.ReferenceBatteryProtocol.Reading;
using State = MouseDock.Services.Detection.ReferenceBatteryProtocol.State;

namespace MouseDock.Services.Detection;

internal static partial class AdditionalPeripheralPower
{
    private const string Endgame4k = "EndgameGear4kPower";
    private const string SavageMouse = "SavageMousePower";
    private const string HyperXMouse = "HyperXPulsefirePower";

    private static readonly Profile[] ScopedProfiles =
    [
        new(0x3367, 0x1970, null, Endgame4k),
        new(0x38C4, 0xC746, "SAVAGE SG5 Pro", SavageMouse, Wired: true),
        new(0x38C4, 0xC747, "SAVAGE SG6 Pro", SavageMouse, Wired: true),
        new(0x38C4, 0xC748, "SAVAGE SG7 Pro", SavageMouse, Wired: true),
        new(0x38C4, 0xC750, "SAVAGE SG5 Ultra Dock", SavageMouse, Wired: true),
        new(0x03F0, 0x028E, "HyperX Pulsefire Haste Wireless", HyperXMouse),
        new(0x03F0, 0x048E, "HyperX Pulsefire Haste Wireless", HyperXMouse, Wired: true),
        new(0x0951, 0x16E1, "HyperX Pulsefire Dart", HyperXMouse),
        Aerox(0x1878, "Aerox 3 Wireless CS2 Dragon Lore Edition"), Aerox(0x187A, "Aerox 3 Wireless CS2 Dragon Lore Edition", true),
        Aerox(0x185C, "Aerox 5 Wireless Destiny 2 Lightfall Edition"), Aerox(0x185E, "Aerox 5 Wireless Destiny 2 Lightfall Edition", true),
        Aerox(0x1860, "Aerox 5 Wireless Diablo IV Edition"),
        Aerox(0x1874, "Aerox 9 Wireless World of Warcraft Edition"),

        RazerKeyboard(0x02CC, "BlackWidow V4 Low Profile HyperSpeed", 3, 0x1F, true),
        new(0x0B05, 0x19F8, "ROG Strix Scope NX Wireless Deluxe", RogBoard, Interface: 1, Variant: 5),
        new(0x0B05, 0x1DA2, "ROG Azoth Extreme Edition 20", RogBoard, Wired: true, Interface: 1, Variant: 5),
        new(0x1532, 0x056B, "Razer Kraken V4", RazerWiredHeadset, Wired: true),
        new(0x0B0E, 0x2E50, null, JabraLink390, Interface: 3),
        new(0x0B0E, 0x2E51, null, JabraLink390, Interface: 3),
        new(0x0B0E, 0x2E56, null, JabraLink390, Interface: 3),
        new(0x0B0E, 0x2E57, null, JabraLink390, Interface: 3),
        Vaxee(0x1003, "VAXEE XE Wireless"),
        Vaxee(0x1004, "ZYGEN NP-01S Wireless"),
        Vaxee(0x1005, "VAXEE AX Wireless"),
        Vaxee(0x1006, "ZYGEN NP-01 Wireless"),
        Vaxee(0x1007, "VAXEE XE-S Wireless"),
        Vaxee(0x1008, "VAXEE XE-S-L Wireless"),
        Vaxee(0x1009, "VAXEE x NINJUTSO Sora Wireless"),
        Vaxee(0x1010, "VAXEE E1 Wireless"),
        Vaxee(0x1011, "ZYGEN NP-01S V2 Wireless"),
        Vaxee(0x1012, "VAXEE XE V2 Wireless"),
        Vaxee(0x1013, "ZYGEN NP-01S Ergo Wireless"),
        new(0x0951, 0x170B, "HyperX Cloud Stinger Core Wireless", StingerCore, Interface: 3, Variant: 1),
        new(0x0951, 0x1713, "HyperX Cloud Stinger Core Wireless (PlayStation)", StingerCore, Interface: 3),
        new(0x03F0, 0x0A93, "HyperX Cloud Stinger Core Wireless (PlayStation)", StingerCore, Interface: 3),
        new(0x03F0, 0x0B93, "HyperX Cloud Stinger Core Wireless (PlayStation)", StingerCore, Interface: 3),
        new(0x03F0, 0x0A8E, "HyperX Cloud Stinger Core Wireless DTS", StingerCore, Interface: 3),
    ];
    internal static IReadOnlyList<Profile> ScopedPowerProfiles { get; } = Array.AsReadOnly(ScopedProfiles);

    private static byte[] ScopedRequest(Profile p, byte argument) => p.Family switch
    {
        Endgame4k => Packet(p.Output, 0xA1, argument),
        SavageMouse => Packet(p.Output, 0, 0x8B, 0, 0, 0, 0, 0, 0, 0x74),
        HyperXMouse => Packet(p.Output, 0, 0x51),
        VaxeePower => Packet(p.Output, 0x0E, 0xA5, argument, 1, 1),
        StingerCore => StingerRequest(p.Output, argument),
        GWolvesWired => p.Variant == 1 ? Packet(p.Output, 0, 0, 0, 2, 2, 0, 0x83) : Packet(p.Output, 0, 0, 2, 0x8F, 0),
        LamzuAuroraWired => Packet(p.Output, 0, 0, 0, 2, 2, 0, 0x83),
        _ => SelectedHeadsetRequest(p, argument)
    };

    internal static string EndgameModel(ushort pid) => pid switch
    {
        0x1972 => "Endgame Gear OP1w 4k",
        0x1984 => "Endgame Gear OP1w 4k v2",
        0x1968 => "Endgame Gear XM2w 4k",
        0x1982 => "Endgame Gear XM2w 4k v2",
        _ => null
    };

    private static ushort EndgamePairedPid(byte[] raw) =>
        raw is { Length: 64 } && raw[0] == 0xA1 && raw[1] == 1 && U16(raw, 16) == 0x3367 &&
        EndgameModel((ushort)U16(raw, 18)) != null ? (ushort)U16(raw, 18) : (ushort)0;

    private static Reading ReadEndgame(Func<byte, Func<byte[], bool>, byte[]> poll, Func<byte, Reading> battery)
    {
        // 同一接收器可配四款鼠标。读数前后都从设备确认实际型号，任何离线或换配对都丢弃样本。
        ushort before = EndgamePairedPid(poll(0x0E, r => EndgamePairedPid(r) != 0));
        if (before == 0 || battery(0xB4) == null || battery(0xB4) is not { } sample) return null;
        ushort after = EndgamePairedPid(poll(0x0E, r => EndgamePairedPid(r) != 0));
        return after == before ? sample with { Model = EndgameModel(before), Identity = $"{before:X4}" } : null;
    }

    private static Reading DecodeScoped(Profile p, byte[] request, byte[] raw)
    {
        switch (p.Family)
        {
            case Endgame4k:
                return request[1] == 0xB4 && raw[0] == 0xA1 && raw[1] == 1 && raw[16] is >= 1 and <= 100
                    ? Value(raw[16]) : null;
            case SavageMouse:
                return raw is [0x8B, >= 1 and <= 100, ..] ? Value(raw[1]) : null;
            case HyperXMouse:
                if (raw[0] != 0x51 || raw[4] is < 1 or > 100 || raw[5] > 2) return null;
                if (p.Vid == 0x0951)
                    return raw is [0x51, 0, 0, 3, _, <= 1, ..] ? Value(raw[4], raw[5] == 1) : null;
                return raw[5] == 2
                    ? raw[4] == 100 ? new(100, false, true, State.Full, "Pulsefire battery full") : null
                    : Value(raw[4], raw[5] == 1);
            case VaxeePower:
                return request[2] == 0x0B && VaxeeValue(raw, 0x0B) is byte steps && steps is >= 1 and <= 20
                    ? Value(steps * 5) : null;
            case GWolvesWired:
                return DecodeGWolves(p, raw);
            case LamzuAuroraWired:
                return DecodeLamzuAurora(raw);
            default:
                return DecodeSelectedHeadset(p, request, raw);
        }
    }

    private static byte[] RedactScoped(Profile p, byte[] raw) => p.Family switch
    {
        Endgame4k when EndgamePairedPid(raw) != 0 => PassiveBatteryNotifications.Mask(raw, 0, 1, 16, 17, 18, 19),
        Endgame4k => PassiveBatteryNotifications.Mask(raw, 0, 1, 16),
        SavageMouse => Packet(raw.Length, raw[..2]),
        HyperXMouse => Packet(raw.Length, raw[..6]),
        VaxeePower => Packet(raw.Length, raw[..(raw[3] == 3 ? 7 : 6)]),
        StingerCore => PassiveBatteryNotifications.Mask(raw, 0, 1, 2, 9, 11, 12),
        GWolvesWired => p.Variant == 1 ? PassiveBatteryNotifications.Mask(raw, 0, 1, 3, 4, 5, 6, 7, 8) :
            PassiveBatteryNotifications.Mask(raw, 0, 1, 2, 3, 5, 6),
        LamzuAuroraWired => Packet(raw.Length, raw[..9]),
        JabraLink390 => RedactJabra(raw),
        _ => RedactSelectedHeadset(p, raw)
    };
}
