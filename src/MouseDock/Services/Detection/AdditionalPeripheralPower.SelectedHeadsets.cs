using System;
using static MouseDock.Services.Detection.ExpansionFacts;
using Reading = MouseDock.Services.Detection.ReferenceBatteryProtocol.Reading;
using State = MouseDock.Services.Detection.ReferenceBatteryProtocol.State;

namespace MouseDock.Services.Detection;

internal static partial class AdditionalPeripheralPower
{
    private const string ArctisLegacy = "SteelSeriesArctisLegacyPower";
    private const string ArctisNine = "SteelSeriesArctis9Power";
    private const string XiberiaActions = "XiberiaActionsPower";
    private const string HyperXFlight = "HyperXFlightVoltage";
    private const string HyperXFlightPs = "HyperXFlightPlayStationPower";
    private const string HyperXFlightS = "HyperXFlightSPower";
    private const string RazerWiredHeadset = "RazerWiredHeadsetPower";
    private const byte ArctisOne = 1;
    private const byte Arctis2019 = 2;

    private static Profile Actions(ushort vid, ushort pid, string model, string product, bool hasState = false) =>
        new(vid, pid, model, XiberiaActions, Product: product, Variant: hasState ? (byte)1 : (byte)0);

    private static bool IsXiberiaHubRunning()
    {
        foreach (string name in new[] { "xiberia hub", "xiberia x hub" })
        {
            var existing = System.Diagnostics.Process.GetProcessesByName(name);
            foreach (var process in existing) process.Dispose();
            if (existing.Length != 0) return true;
        }
        return false;
    }

    private static byte[] SelectedHeadsetRequest(Profile p, byte argument) => p.Family switch
    {
        ArctisLegacy => Packet(p.Output, 6, p.Variant == ArctisOne ? (byte)0x12 :
            argument == 0x14 ? (byte)0x14 : (byte)0x18),
        ArctisNine => Packet(p.Output, 0, 0x20),
        XiberiaActions => Packet(p.Output, 0x55, 0x65, p.Variant),
        HyperXFlight => Packet(p.Output, 0x21, 0xFF, 5),
        HyperXFlightPs => Packet(p.Output, 6, 0xFF, 0xBB, 2),
        HyperXFlightS => Packet(p.Output, 6, 0, 2, 0, 0x9A, 0, 0, 0x68, 0x4A, 0x8E, 0x0A, 0, 0, 0, 0xBB, 2),
        RazerWiredHeadset => RazerWiredBatteryRequest(),
        _ => throw new ArgumentOutOfRangeException(nameof(p))
    };

    private static byte[] RazerWiredBatteryRequest()
    {
        byte[] request = HeadsetExpansionRazerV3.Request(0x21);
        request[9] = 0;
        request[62] ^= 0x80;
        return request;
    }

    private static Reading DecodeSelectedHeadset(Profile p, byte[] request, byte[] raw)
    {
        switch (p.Family)
        {
            case ArctisLegacy:
                if (raw[0] != 6 || raw[1] != request[1]) return null;
                if (p.Variant == ArctisOne)
                    return raw[2] != 1 && raw[3] is >= 1 and <= 100 ? Value(raw[3]) : null;
                return raw[2] is >= 1 and <= 100 ? Value(raw[2]) : null;
            case ArctisNine:
                return raw is [0xAA, 1, _, >= 0x64 and <= 0x9A, <= 1, ..]
                    ? Value((raw[3] - 0x64) * 100 / (0x9A - 0x64), raw[4] == 1) with { IsBatteryEstimated = true }
                    : null;
            case XiberiaActions when p.Variant == 0:
                return raw is [0x55, 0x65, 0, >= 1 and <= 100, ..] ? Value(raw[3]) : null;
            case XiberiaActions:
                if (raw is [0x55, 0x65, >= 1 and <= 100, 2, ..]) return Value(raw[2], false);
                return raw is [0x55, 0x65, 100, 4, ..] ? new(100, false, true, State.Full, "Headset reports full") : null;
            case HyperXFlight:
                if (raw is not [0x21, 0xFF, 5, ..]) return null;
                int mv = raw[3] << 8 | raw[4];
                return mv is >= 3300 and <= 0x100B
                    ? Value(FlightPercentage(mv), false) with { IsBatteryEstimated = true } : null;
            case HyperXFlightPs:
                return raw is [6, 0xFF, 0xBB, 2, ..] && (raw[5] | raw[6]) != 0 && raw[7] <= 100 ? Value(raw[7]) : null;
            case HyperXFlightS:
                return raw is [6 or 0x0B, _, _, 2, ..] && (raw[5] | raw[6]) != 0 && raw[7] is >= 1 and <= 100 ?
                    Value(raw[7]) : null;
            case RazerWiredHeadset:
                return raw[0] == 2 && raw[1] == 2 && raw[2] == 0x60 && raw[9] is 0 or 0x80 &&
                    raw[10] == 0x21 && raw[11] is 1 or 2 && raw[12] is >= 1 and <= 0x30 &&
                    raw[13] is >= 1 and <= 100 && Xor(raw.AsSpan(0, 63)) is 0 or 2 ? Value(raw[13]) : null;
            default:
                return null;
        }
    }

    // Cloud Flight 的百分比换算采用 HeadsetControl 公布的电压分段曲线。
    private static int FlightPercentage(int mv)
    {
        if (mv <= 3648) return (int)(mv * 0.00125);
        if (mv > 3975) return 100;
        double result = (((0.00000002547505 * mv - 0.0003900299) * mv + 2.238321) * mv -
            5706.256) * mv + 5452299.0;
        return Math.Clamp((int)Math.Round(result), 0, 100);
    }

    private static byte[] RedactSelectedHeadset(Profile p, byte[] raw)
    {
        if (p.Family == RazerWiredHeadset)
        {
            var frame = PassiveBatteryNotifications.Mask(raw, 0, 1, 2, 9, 10, 11, 12, 13);
            frame[62] = Xor(frame.AsSpan(0, 62));
            return frame;
        }
        int length = p.Family switch
        {
            ArctisNine or HyperXFlight => 5,
            HyperXFlightPs or HyperXFlightS => 8,
            _ => 4
        };
        return Packet(raw.Length, raw[..length]);
    }
}
