using System;
using System.Collections.Generic;
using static MouseDock.Services.Detection.ExpansionFacts;
using Reading = MouseDock.Services.Detection.ReferenceBatteryProtocol.Reading;

namespace MouseDock.Services.Detection;

internal static partial class AdditionalPeripheralPower
{
    private const string NordicMouse = "NordicMousePower";
    private const string VgnHubMouse = "VgnHubMousePower";
    private const string DareuMouse = "DareuTogranMousePower";
    private const string AlienwareAw610m = "AlienwareAw610mPower";
    private const string AulaHfdBoard = "AulaHfdKeyboardPower";
    private const string RogHeadset = "RogDedicatedHeadsetPower";
    private const string MchoseTurboHeadset = "MchoseTurboHeadsetPower";
    private const byte CetraStatus = 0x12;
    private const byte N5Layout = 1;
    private const byte OrbitalLayout = 2;

    private static readonly Profile[] ExtendedProfiles =
    [
        new(0x1915, 0x073C, "Darmoshark N5", NordicMouse, Wired: true, Variant: N5Layout),
        new(0x1915, 0x0725, "Darmoshark M3 PRO", NordicMouse),
        new(0x1915, 0x0734, "Darmoshark M3 PRO", NordicMouse),
        new(0x1915, 0x072D, "Darmoshark M3 PRO", NordicMouse, Wired: true),
        new(0x1915, 0x0746, "Orbital Pathfinder V1", NordicMouse, Variant: OrbitalLayout),
        new(0x1915, 0x0747, "Orbital Pathfinder V1", NordicMouse, Wired: true, Variant: OrbitalLayout),
        new(0x373E, 0x0047, "Attack Shark R5 Ultra", Sinowealth, Interface: 2),
        new(0x260D, 0x1148, "DAREU A980 Pro", DareuMouse, Wired: true),
        new(0x3554, 0xF523, "Teevolution Terra Pro", Compx, Interface: 2, Product: "RapidSync"),
        new(0x391D, 0x1A03, "VGN Dragonfly 3 Pro", VgnHubMouse),
        new(0x373B, 0x11B6, "ATK A9 Ultimate", Compx, Wired: true, Interface: 1),
        new(0x0461, 0x4E9D, "Alienware AW610M", AlienwareAw610m, Wired: true, Interface: 2, ReportLength: 65),
        new(0x0461, 0x4EC0, "Alienware AW610M", AlienwareAw610m, Interface: 2, ReportLength: 65),
        new(0x38A6, 0x2712, "AULA F87 Pro V2 C", AulaHfdBoard, Wired: true, Interface: 2,
            Product: "AULA F87ProV2C", ReportLength: 65),
        new(0x38A6, 0x273B, "AULA NOVA98", AulaHfdBoard, Wired: true, Interface: 2,
            Product: "AULA NOVA98", ReportLength: 65),
        new(0x19F5, 0x8F01, "NuPhy WH80", NuPhyIo, Product: "NuPhy WH80 Dongle", Variant: 1),
        RazerKeyboard(0x02D2, "BlackWidow V4 Low Profile Tenkeyless HyperSpeed", 2),
        RazerKeyboard(0x02D4, "BlackWidow V4 Low Profile Tenkeyless HyperSpeed", 3, 0x1F, true),
        RazerKeyboard(0x02CD, "Joro", 3, 0x1F, true),
        new(0x3837, 0x600D, "MCHOSE V9 Turbo", MchoseTurboHeadset),
        new(0x0B05, 0x1CAC, "ROG Cetra Open Wireless", RogHeadset, Interface: 3, Variant: CetraStatus),
        new(0x0B05, 0x1E6B, "ROG Delta II Phantom Blade Zero Edition", RogHeadset, Interface: 3),
        new(0x0B05, 0x1B82, "ROG Pelta", RogHeadset, Wired: true, Interface: 3),
    ];
    internal static IReadOnlyList<Profile> LatestProfiles { get; } = Array.AsReadOnly(ExtendedProfiles);

    private static byte[] ExtendedRequest(Profile p, byte argument) => p.Family switch
    {
        NordicMouse => NordicRequest(p),
        VgnHubMouse => Packet(p.Output, 0, 0x55, 0x30),
        AlienwareAw610m => Packet(p.Output, 0, 0xC0, 0x0A),
        AulaHfdBoard => Packet(p.Output, 0, 0xAA, 0x10, 0x38, 0, 0, 0, 1),
        RogHeadset => Packet(p.Output, 0xCC, 0x12, p.Variant == CetraStatus ? CetraStatus :
            argument == 8 ? (byte)8 : (byte)7),
        _ => SelectedRequest(p, argument)
    };

    private static byte[] NordicRequest(Profile p)
    {
        var packet = Packet(p.Output, 0, p.Wired ? (byte)1 : (byte)0x41, 0, 0x81, 1);
        packet[^1] = (byte)(0xA1 - Sum8(packet.AsSpan(1, packet.Length - 2)));
        return packet;
    }

    private static byte Sum8(ReadOnlySpan<byte> bytes)
    {
        int sum = 0;
        foreach (byte value in bytes) sum += value;
        return (byte)sum;
    }

    private static Reading DecodeExtended(Profile p, byte[] request, byte[] raw)
    {
        switch (p.Family)
        {
            case NordicMouse:
                bool orbital = p.Variant == OrbitalLayout;
                if (raw[0] != request[1] || raw[2] != (orbital ? 0x8E : 0x8C) || raw[3] != 1 ||
                    Sum8(raw) != 0xA1) return null;
                if (orbital) return raw[6] <= 100 && raw[5] <= 3 ? Value(raw[6], raw[5] is 1 or 3) : null;
                // N5 的新布局用 15 19 标记，电量仍需独立通过范围校验。
                byte battery = p.Variant == N5Layout && raw[6] == 0x15 && raw[7] == 0x19 ? raw[11] : raw[6];
                return battery is >= 1 and <= 100 ? Value(battery) : null;
            case VgnHubMouse:
                // 保守拒绝零电量占位以及 HUB 报告未连接的响应。
                return raw[1] == 0x30 && raw[9] != 1 && raw[8] is >= 1 and <= 100 ? Value(raw[8]) : null;
            case AlienwareAw610m:
                // 0x03 是未就绪应答。0x04 的充电位与百分比按 AWCC 对照帧验证。
                return raw is [0xC0, 0x0A, 0x04, 0, 1, 0x46, var charge, 0, _, _, var awLevel, ..] &&
                    charge <= 1 && awLevel is >= 1 and <= 100 ? Value(awLevel, charge == 1) : null;
            case AulaHfdBoard:
                return raw[0] == 0x55 && raw[1] == 0x10 && raw[2] == request[3] && raw[3] == 0 &&
                    raw[4] == 0 && U16(raw, 12) == p.Vid && U16(raw, 14) == p.Pid && raw[25] is >= 1 and <= 100 ?
                    Value(raw[25]) : null;
            case RogHeadset:
                if (!IsRogResponse(raw, request[2])) return null;
                if (p.Variant != CetraStatus) return raw[6] <= 100 ? Value(raw[6]) : null;
                // 充电盒的电量不能替代已连接耳塞的电量。
                int left = raw[5] is >= 1 and <= 100 ? raw[5] : 101;
                int right = raw[6] is >= 1 and <= 100 ? raw[6] : 101;
                int level = Math.Min(left, right);
                return level <= 100 ? Value(level) : null;
            default:
                return DecodeSelected(p, request, raw);
        }
    }

    private static bool IsRogResponse(byte[] raw, byte command) =>
        raw[0] == 0xCC && raw[1] == 0x12 && raw[2] == command && raw[3] == 0 && raw[4] == 0 &&
        (raw[5] != 0xFF || raw[6] != 0xAA);

    private static bool IsRogChargeResponse(byte[] raw) => IsRogResponse(raw, 8) && raw[5] <= 1;

    private static byte[] RedactExtended(Profile p, byte[] raw)
    {
        switch (p.Family)
        {
            case NordicMouse:
                var sample = p.Variant == N5Layout && raw[6] == 0x15 && raw[7] == 0x19
                    ? PassiveBatteryNotifications.Mask(raw, 0, 2, 3, 6, 7, 11)
                    : PassiveBatteryNotifications.Mask(raw, 0, 2, 3, 5, 6);
                sample[^1] = (byte)(0xA1 - Sum8(sample));
                return sample;
            case VgnHubMouse:
                return PassiveBatteryNotifications.Mask(raw, 1, 8, 9);
            case AlienwareAw610m:
                return PassiveBatteryNotifications.Mask(raw, 0, 1, 2, 4, 5, 6, 10);
            case AulaHfdBoard:
                return PassiveBatteryNotifications.Mask(raw, 0, 1, 2, 3, 12, 13, 14, 15, 25);
            case RogHeadset:
                return PassiveBatteryNotifications.Mask(raw, 0, 1, 2, 3, 4, 5, 6);
            default:
                return RedactSelected(p, raw);
        }
    }
}
