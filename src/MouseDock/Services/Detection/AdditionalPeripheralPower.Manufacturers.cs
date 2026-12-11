using System;
using System.Collections.Generic;
using static MouseDock.Services.Detection.ExpansionFacts;
using Reading = MouseDock.Services.Detection.ReferenceBatteryProtocol.Reading;

namespace MouseDock.Services.Detection;

internal static partial class AdditionalPeripheralPower
{
    internal const string GWolvesWired = "GWolvesWiredPower";
    internal const string LamzuAuroraWired = "LamzuAuroraWiredPower";
    internal const string VgnV4Cable = "VgnV4CablePower";
    internal const string AjazzWireless = "AjazzAk980WirelessPower";
    internal const string LofreeFlowLite = "LofreeFlowLitePower";

    private static readonly Profile[] ManufacturerProfiles =
    [
        GWolves(0x3808, "HTM Plus", true), GWolves(0x6808, "HSK Pro 2.0", true),
        GWolves(0x5608, "HTXU", true), GWolves(0x3608, "Fenrir Pro", true),
        GWolves(0x3908, "VUK"), GWolves(0x7904, "HT-S2"),
        GWolves(0x3708, "Fenrir Max"), GWolves(0x5308, "HTS Ultra"),
        GWolves(0x7704, "HTR"), GWolves(0x3508, "Fenrir"),
        GWolves(0x7908, "HT-S2 Pro"), GWolves(0x5808, "HSK Pro"),
        GWolves(0x2708, "HTX Mini"), GWolves(0x5708, "HTX"),
        GWolves(0x5908, "HSK Plus"), GWolves(0x7204, "HSK Lite"),
        GWolves(0x7708, "HTR Pro"), GWolves(0x5804, "HSK Pro ACE"),
        GWolves(0x5704, "HTX ACE"), GWolves(0x5904, "HSK Plus ACE"),
        // 官方驱动对这两款的独立 USB PID 使用 CompX。共用接收器 3854 无法以 PID 区分型号。
        new(0x33E4, 0x2119, "G-Wolves VUK Mini", Compx, Wired: true, ChargingConfirmed: true),
        new(0x33E4, 0x9929, "G-Wolves Lupine II", Compx, Wired: true, ChargingConfirmed: true),

        AulaCable(0x2729, "AULA F75 HE"), AulaCable(0x2742, "AULA F75 HE"),
        AulaCable(0x80A2, "AULA MINI 60 HE PRO", 0x0C45), AulaCable(0x80B2, "AULA MINI 60 HE PRO", 0x0C45),
        AulaCable(0x2723, "AULA MINI 68 HE PRO"),
        AulaCable(0x80A1, "AULA MINI60HE MAX", 0x0C45), AulaCable(0x2724, "AULA MINI68 HE MAX"),
        AulaCable(0x2738, "AULA F87 Pro V2 C"), AulaCable(0x2747, "AULA F87 Pro V2 C"),
        AulaCable(0x2711, "AULA F87 Pro V2 D"), AulaCable(0x2737, "AULA F87 Pro V2 D"), AulaCable(0x2746, "AULA F87 Pro V2 D"),
        AulaCable(0x2710, "AULA F87 Pro V2 Z"), AulaCable(0x2736, "AULA F87 Pro V2 Z"), AulaCable(0x2748, "AULA F87 Pro V2 Z"),
        AulaCable(0x271A, "AULA F108 Pro V2"), AulaCable(0x2739, "AULA F108 Pro V2"),
        AulaCable(0x273A, "AULA F108 Pro V2 C"), AulaCable(0x2749, "AULA F108 Pro V2 C"),
        AulaCable(0x275C, "AULA NOVA75 Pro"),
        AulaCable(0x273F, "EPOMAKER AULA F75 V2"), AulaCable(0x2768, "AULA F75 V2"),
        AulaCable(0x275D, "AULA NOVA98"), AulaCable(0x2758, "AULA F75 Master"),
        VgnCable(0x200B, "VGN V98 Pro V4"), VgnCable(0x200C, "VGN V98 Pro V4"), VgnCable(0x201C, "VGN V98 Pro V4 TIMI"),
        new(0x0C45, 0xFEFE, "AJAZZ AK980 PRO", AjazzWireless, Interface: 3, Product: "AJAZZ AK980 PRO 2.4G", ReportLength: 33),
        new(0x388D, 0x0002, "Lofree Flow2 84", Sonix, Wired: true),
        new(0x3554, 0xFA0A, "Lofree Flow Lite84", LofreeFlowLite, Interface: 1, Product: "2.4G Wireless Receiver", ReportLength: 17),
    ];

    internal static IReadOnlyList<Profile> NewManufacturerProfiles { get; } = Array.AsReadOnly(ManufacturerProfiles);

    private static readonly Profile[] LamzuAuroraProfiles =
    [
        AuroraCable(0x0005, "TACHI"), AuroraCable(0x0009, "INCA"), AuroraCable(0x0011, "Maya"),
        AuroraCable(0x0017, "THORN"), AuroraCable(0x0021, "THORN V2"), AuroraCable(0x001C, "Tachi Lite"),
        AuroraCable(0x001F, "MAYA X V2"), AuroraCable(0x0025, "Atlantis OG Champion"),
        AuroraCable(0x0028, "Atlantis Mini"), AuroraCable(0x002C, "MAYA M"), AuroraCable(0x0042, "ORCUS"),
        AuroraCable(0x0046, "Atlantis Mini V2"), AuroraCable(0x0056, "Orcus V2"),
        AuroraCable(0x0058, "LX11"), AuroraCable(0x005A, "Inca V2")
    ];

    internal static IReadOnlyList<Profile> NewLamzuAuroraProfiles { get; } = Array.AsReadOnly(LamzuAuroraProfiles);

    private static Profile AuroraCable(ushort pid, string model) =>
        new(0x37B0, pid, "LAMZU " + model, LamzuAuroraWired, Wired: true, ReportLength: 65);

    private static Profile GWolves(ushort pid, string model, bool next = false) =>
        new(0x33E4, pid, "G-Wolves " + model, GWolvesWired, Wired: true, Variant: next ? (byte)1 : (byte)0, ReportLength: 65);

    private static Profile AulaCable(ushort pid, string model, ushort vid = 0x38A6) =>
        new(vid, pid, model, AulaHfdBoard, Wired: true, ReportLength: 65);

    private static Profile VgnCable(ushort pid, string model) =>
        new(0x391D, pid, model, VgnV4Cable, Wired: true);

    private static byte[] VgnCableRequest()
    {
        var packet = Packet(64, 9, 0x87, 0, 0, 1);
        packet[^1] = (byte)(255 - Sum8(packet));
        return packet;
    }

    private static byte[] FlowLiteRequest(byte command) =>
        Packet(17, 8, command, 0, 0, 0, 0x80, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, (byte)(0xCD - command));

    private static bool IsFlowLiteReply(byte[] report, byte command) =>
        report is [8, var reply, 0, 0, 0, _, ..] && reply == command && Sum8(report) == 0x55;

    private static bool IsAjazzSonixReply(byte[] raw) => raw is [0x20, 1, 0, <= 100, ..] &&
        Sum8(raw.AsSpan(0, raw.Length - 1)) == raw[^1];

    private static Reading DecodeAjazzWireless(byte[] request, byte[] raw)
    {
        if (request[1] == 0x20)
            return IsAjazzSonixReply(raw) && raw[3] != 0 ? Value(raw[3]) : null;
        if (raw is not [0x55, 0x10, var count, 0, 0, ..] || count != request[3] || raw[25] is < 1 or > 100) return null;
        // 两种 HFD 帧都携带本体编号和无线工作模式。
        if (U16(raw, 12) != 0x0C45 || U16(raw, 14) != 0x8039 || raw[24] != 2) return null;
        return Value(raw[25]);
    }

    private static Reading DecodeGWolves(Profile profile, byte[] report)
    {
        if (profile.Variant == 1)
            return report is [0, 0xA1 or 0xA2, _, 2, 2, 0, 0x83, <= 1, <= 100, ..] ?
                Value(report[8], report[7] == 1) : null;
        return report is [0, 0xA1, 2, 0x8F, _, <= 1, <= 100, ..] ? Value(report[6], report[5] == 1) : null;
    }

    private static Reading DecodeLamzuAurora(byte[] report) =>
        report is [0, 0xA1 or 0xA2, 0, 2, 2, 0, 0x83, <= 1, > 0 and <= 100, ..] ?
            Value(report[8], report[7] == 1) : null;
}
