using System;
using System.Collections.Generic;
using static MouseDock.Services.Detection.ExpansionFacts;
using Reading = MouseDock.Services.Detection.ReferenceBatteryProtocol.Reading;
using State = MouseDock.Services.Detection.ReferenceBatteryProtocol.State;

namespace MouseDock.Services.Detection;

internal static partial class AdditionalPeripheralPower
{
    private const string HechiMouse = "HechiMousePower";
    private const string AeroxMouse = "SteelSeriesAeroxMousePower";
    private const string XiaomiGamingMouse = "XiaomiGamingMousePower";
    private const string HfdDeviceInfo = "HfdDeviceInfoBattery";
    private const string RongyuanBoard = "RongyuanKeyboardPower";
    private const string CorsairK65 = "CorsairK65Power";

    private static readonly Profile[] SelectedProfiles =
    [
        Hechi(0xFD07, "AUSDOM G02", true), Hechi(0xFD08, "AUSDOM G02"),
        Hechi(0xFD09, "AUSDOM G02 Max", true), Hechi(0xFD0A, "AUSDOM G02 Max"),
        Hechi(0xFD01, "AUSDOM G03 SE", true), Hechi(0xFD02, "AUSDOM G03 SE"),
        Hechi(0xFF94, "AUSDOM G03 AIR", true), Hechi(0xFF95, "AUSDOM G03 AIR"),
        Hechi(0xFF98, "AUSDOM G03 Pro", true), Hechi(0xFF99, "AUSDOM G03 Pro"),
        Hechi(0xFF9E, "AUSDOM G03 Ultra", true), Hechi(0xFF9F, "AUSDOM G03 Ultra"),
        Hechi(0xFF93, "AUSDOM G04 AIR"),
        Hechi(0xFF9A, "AUSDOM G04 Pro", true), Hechi(0xFF9B, "AUSDOM G04 Pro"),
        Hechi(0xFF9C, "AUSDOM G04 Ultra", true), Hechi(0xFF9D, "AUSDOM G04 Ultra"),
        Hechi(0xEA03, "AUSDOM M05 Pro"),
        Hechi(0xEA00, "AUSDOM M06 Pro", true), Hechi(0xEA01, "AUSDOM M06 Pro"),
        Hechi(0xED0A, "AJAZZ AJ200"), Hechi(0xED1C, "AJAZZ AJ200P"),
        Aerox(0x1838, "Aerox 3 Wireless"), Aerox(0x183A, "Aerox 3 Wireless", true),
        Aerox(0x1890, "Aerox 3 Wireless Gen 2", directPercent: true), Aerox(0x1892, "Aerox 3 Wireless Gen 2", true, true),
        Aerox(0x1852, "Aerox 5 Wireless"), Aerox(0x1854, "Aerox 5 Wireless", true),
        Aerox(0x1858, "Aerox 9 Wireless"), Aerox(0x185A, "Aerox 9 Wireless", true),
        Aerox(0x1840, "Prime Wireless"), Aerox(0x1842, "Prime Wireless", true),
        Aerox(0x1848, "Prime Mini Wireless"), Aerox(0x184A, "Prime Mini Wireless", true),
        new(0x2717, 0x5110, "Xiaomi Gaming Mouse 2", XiaomiGamingMouse, Wired: true),
        new(0x2717, 0x5111, "Xiaomi Gaming Mouse 2", XiaomiGamingMouse),

        SonixInfo("GANSS GS3104T-PRO", "GS3104T-PRO 2.4G"), SonixInfo("GANSS GS3108T-PRO", "GS3108T-PRO 2.4G"),
        SonixInfo("LANGTU LT95 Pro", "LT95PRO-2.4G"), SonixInfo("LANGTU LT75 Pro", "LT75PRO-2.4G"),
        SonixInfo("LANGTU T88", "T88-2.4G"), SonixInfo("玄派 玄熊猫 PD100M", "PD100M 2.4G"),
        SonixInfo("AULA F-NB98", "KB98 Dongle"),
        new(0x0C45, 0xFEFC, "LANGTU T87 Ultra", HfdDeviceInfo, Interface: 3,
            Product: "T87Ultra-2.4G", ReportLength: 33),
        new(0x0C45, 0xFEF9, "京造 JZ990 Pro V2", HfdDeviceInfo, Product: "JZ990 Pro", ReportLength: 65),
        new(0x0B05, 0x1B3F, "ROG Azoth Extreme", RogBoard, Wired: true, Variant: 5),
        new(0x0B05, 0x1CEF, "ROG Azoth Extreme SE", RogBoard, Wired: true, Variant: 5),
        new(0x0B05, 0x1AAE, "ROG Strix Scope II 96 Wireless", RogBoard, Wired: true, Variant: 5),
        new(0x0B05, 0x1A07, "ROG Strix Scope RX TKL Wireless", RogBoard, Wired: true, Variant: 5),
        new(0x3151, 0x502F, "ZAP68", RongyuanBoard, Interface: 2, Product: "ZAP68"),
        new(0x3151, 0x4011, "AJAZZ AK870", RongyuanBoard, Interface: 2),
        RazerKeyboard(0x02C9, "BlackWidow V4 Low Profile HyperSpeed", 2),
        new(0x1B1C, 0x2B07, "Corsair K65 PLUS Wireless", CorsairK65, Interface: 1),
        new(0x19F5, 0x2620, "NuPhy Node 100 LP", NuPhyIo, Product: "NuPhy Node 100 LP Dongle", Variant: 1),
        new(0x342D, 0xE410, "Dark Project ALU87A Onionite", Gsky, Wired: true, Product: "DPKB_ONIONITE_87_ANSI_WL"),
        new(0x260D, 0x0042, "DAREU EK75 Pro", DareuBoard),

        new(0x1038, 0x12B3, "SteelSeries Arctis 1 Wireless", ArctisLegacy, Interface: 3, Variant: ArctisOne),
        new(0x1038, 0x12B6, "SteelSeries Arctis 1 Wireless for Xbox", ArctisLegacy, Interface: 3, Variant: ArctisOne),
        new(0x1038, 0x12D5, "SteelSeries Arctis 7P", ArctisLegacy, Interface: 3, Variant: ArctisOne),
        new(0x1038, 0x12D7, "SteelSeries Arctis 7X", ArctisLegacy, Interface: 3, Variant: ArctisOne),
        new(0x1038, 0x1260, "SteelSeries Arctis 7", ArctisLegacy, Interface: 5),
        new(0x1038, 0x12AD, "SteelSeries Arctis 7 (2019 Edition)", ArctisLegacy, Interface: 5, Variant: Arctis2019),
        new(0x1038, 0x12C2, "SteelSeries Arctis 9", ArctisNine, Interface: 0),
        Actions(0x36F9, 0xC001, "XIBERIA K03S", "XIBERIA K03S Wireless 7.1", true),
        Actions(0x36F9, 0xC001, "XIBERIA K02S Pro", "K02S PRO", true),
        Actions(0x36F9, 0xC001, "XIBERIA S21", "XIBERIA S21 Wireless 7.1", true),
        Actions(0x10D6, 0x4801, "XIBERIA K02BS", "K02BS"),
        Actions(0x10D6, 0x4801, "XIBERIA WG500S", "XIBERIA WG500S"),
        Actions(0x36F9, 0xF039, "XIBERIA S21GS", "S21GS"),
        new(0x3837, 0x6045, "MCHOSE X9", MchoseTurboHeadset, Product: "MCHOSE X9"),
        new(0x03F0, 0x0C8C, "HyperX Cloud Flight (PlayStation)", HyperXFlightPs, ReportLength: 20),
        new(0x0951, 0x16C4, "HyperX Cloud Flight", HyperXFlight, ReportLength: 20),
        new(0x0951, 0x1723, "HyperX Cloud Flight", HyperXFlight, ReportLength: 20),
        new(0x0951, 0x16EA, "HyperX Cloud Flight S", HyperXFlightS, ReportLength: 62),
        new(0x1532, 0x0567, "Razer Kraken V4 Pro", RazerWiredHeadset, Wired: true),
    ];

    internal static IReadOnlyList<Profile> SelectedPowerProfiles { get; } = Array.AsReadOnly(SelectedProfiles);

    private static Profile SonixInfo(string model, string product) =>
        new(0x05AC, 0x024F, model, HfdDeviceInfo, Interface: 3, Product: product, ReportLength: 33);

    private static Profile Hechi(ushort pid, string model, bool wired = false) =>
        new(0x363C, pid, model, HechiMouse, Wired: wired);

    private static Profile Aerox(ushort pid, string model, bool wired = false, bool directPercent = false) =>
        new(0x1038, pid, "SteelSeries " + model, AeroxMouse, Wired: wired, Interface: 3,
            Variant: directPercent ? (byte)1 : (byte)0);

    private static byte[] SelectedRequest(Profile p, byte argument) => p.Family switch
    {
        HechiMouse => Packet(p.Output, 0x0B, 0x13),
        AeroxMouse => Packet(p.Output, 0, p.Wired ? (byte)0x92 : (byte)0xD2),
        XiaomiGamingMouse => Packet(p.Output, 5, 1, 0x16),
        HfdDeviceInfo when argument == 0x20 => SonixStatusRequest(),
        HfdDeviceInfo => p.Output == 33 ? Packet(33, 0, 0xAA, 0x10, 0x18) : Packet(65, 0, 0xAA, 0x10, 0x30, 0, 0, 0, 1),
        RongyuanBoard => Packet(p.Output, 0, 0xF7, 0, 0, 0, 0, 0, 0, 8),
        CorsairK65 => Packet(p.Output, 0, 9, 2, 0x0F),
        _ => SelectedHeadsetRequest(p, argument)
    };

    private static byte[] SonixStatusRequest()
    {
        byte[] packet = Packet(33, 0, 0x20, 1);
        packet[^1] = 0x21;
        return packet;
    }

    private static Reading DecodeSelected(Profile p, byte[] request, byte[] raw)
    {
        switch (p.Family)
        {
            case HechiMouse:
                if (raw is not [0x0A or 0x0B, 0x13, >= 18, 0, ..] || raw[2] > raw.Length - 4 ||
                    raw[18] is < 1 or > 100 || raw[20] != (p.Wired ? 0 : 1) || raw[17] > 1) return null;
                return Value(raw[18], p.Wired ? raw[17] == 1 : null);
            case AeroxMouse:
                if (raw[0] != request[1]) return null;
                if (p.Variant != 0)
                    return raw[1] <= 2 && raw[2] <= 100 && (p.Wired || raw[1] != 0 || raw[2] != 0)
                        ? Value(raw[2], raw[1] == 1 ? true : raw[1] == 0 ? false : null) : null;
                int step = raw[1] & 0x7F;
                return step is >= 1 and <= 21 ? Value((step - 1) * 5, (raw[1] & 0x80) != 0) with
                    { IsBatteryEstimated = true } : null;
            case XiaomiGamingMouse:
                if (raw is not [5, 1, 0x16, 3, >= 1 and <= 4, <= 100, ..]) return null;
                return raw[4] == 4 ? raw[5] == 100 ? new(100, false, true, State.Full, "Device reports full") : null :
                    Value(raw[5], raw[4] == 2);
            case HfdDeviceInfo when request[1] == 0x20:
                return raw is [0x20, 1, 0, >= 1 and <= 100, ..] && Sum8(raw.AsSpan(0, raw.Length - 1)) == raw[^1]
                    ? Value(raw[3]) : null;
            case HfdDeviceInfo:
                return raw[0] == 0x55 && raw[1] == 0x10 && raw[2] == request[3] && raw[3] == 0 &&
                    raw[25] is >= 1 and <= 100 ? Value(raw[25]) : null;
            case RongyuanBoard:
                if (raw[0] != 0 || raw[1] > 1 || (raw[9] & 1) != 0 || raw[7] is < 1 or > 3) return null;
                int index = raw[7] == 2 ? 3 : 2;
                return raw[index + 2] == 0 && raw[index] is >= 1 and <= 100 ? Value(raw[index]) : null;
            case CorsairK65:
                int permille = U16(raw, 3);
                return raw is [1, 2, 0, ..] && permille is >= 1 and <= 1000 ? Value(permille / 10) : null;
            default:
                return DecodeSelectedHeadset(p, request, raw);
        }
    }

    private static byte[] RedactSelected(Profile p, byte[] raw) => p.Family switch
    {
        HechiMouse => PassiveBatteryNotifications.Mask(raw, 0, 1, 2, 3, 17, 18, 20),
        XiaomiGamingMouse => Packet(raw.Length, raw[..6]),
        HfdDeviceInfo when raw[0] == 0x20 => RedactSonixStatus(raw),
        HfdDeviceInfo => PassiveBatteryNotifications.Mask(raw, 0, 1, 2, 3, 25),
        RongyuanBoard => PassiveBatteryNotifications.Mask(raw, 0, 1, 2, 3, 4, 5, 7, 9),
        CorsairK65 => Packet(raw.Length, raw[..5]),
        _ => RedactSelectedHeadset(p, raw)
    };

    private static byte[] RedactSonixStatus(byte[] raw)
    {
        byte[] frame = Packet(raw.Length, raw[..4]);
        frame[^1] = Sum8(frame.AsSpan(0, 4));
        return frame;
    }
}
