using System;
using static MouseDock.Services.Detection.ExpansionFacts;
using Reading = MouseDock.Services.Detection.ReferenceBatteryProtocol.Reading;
using State = MouseDock.Services.Detection.ReferenceBatteryProtocol.State;

namespace MouseDock.Services.Detection;

internal static partial class AdditionalPeripheralPower
{
    internal const string VaxeePower = "VaxeeDirectUsbPower";
    internal const string StingerCore = "HyperXStingerCorePower";

    private static Profile Vaxee(ushort pid, string model) => new(0x3057, pid, model, VaxeePower, Wired: true);

    internal static bool IsVaxeeSharedReceiver(ushort vid, ushort pid) =>
        vid == 0x3057 && pid is 0x0005 or 0x1001 or 0x1002 or 0x2001 or 0x2002;

    private static byte? VaxeeValue(byte[] raw, byte command) => raw switch
    {
        [0x0E, 0xA5, var cmd, 3, 1, >= 1 and <= 57, var value, ..] when cmd == command => value,
        // 短帧的零值与设备返回的请求回显相同，无法确认电量或充电状态。
        [0x0E, 0xA5, var cmd, 1, >= 1 and <= 59, > 0 and var value, ..] when cmd == command => value,
        _ => null
    };

    private static readonly int[] StingerChargingMv = [4130, 4090, 4050, 4000, 3967, 3946, 3930, 3916, 3871, 3831, 3400];
    private static readonly int[] StingerBatteryMv = [4121, 4042, 3954, 3905, 3838, 3785, 3763, 3738, 3700, 3651, 3517];

    private static byte[] StingerRequest(int length, byte argument) => argument == 0
        ? Packet(length, 0xFF, 7, 0, 0xFD, 4, 0, 0, 2, 0x82, 3, 5, 0x29, 0x0F, 0, 0, 3, 0x68, 0x10)
        : Packet(length, 0xFF, 7, 0, 0xFD, 4, 0x0C, 0xF1, 2, 1, 4, 0xF0, 0x0C);

    private static Reading ReadStinger(Profile profile, Func<byte, Func<byte[], bool>, byte[]> poll)
    {
        bool Connected(byte[] frame) => frame[0] == 0xFF && frame[11] == 1 &&
            frame is not [0xFF, 1, 0, ..] && frame is not [0xFF, 0x12, 5, ..];
        if (poll(0, Connected) is not { } before) return null;
        // 某些接收器会重复返回上一条连接应答，绝不能将连接标志当成电压。
        var power = poll(1, frame => !SameStingerFields(before, frame) && StingerBattery(profile, frame) != null);
        if (power == null || poll(0, Connected) is not { } after || SameStingerFields(after, power)) return null;
        return StingerBattery(profile, power);
    }

    private static bool SameStingerFields(byte[] first, byte[] second) =>
        first.AsSpan(0, 3).SequenceEqual(second.AsSpan(0, 3)) && first[9] == second[9] && U16(first, 11) == U16(second, 11);

    private static Reading StingerBattery(Profile profile, byte[] raw)
    {
        if (raw[0] != 0xFF || raw is [0xFF, 1, 0, ..] || raw[1] == 7 && raw[2] == 0 ||
            profile.Variant == 0 && raw is not [0xFF, 0x12, 5, ..] || raw[9] is not (3 or 5 or 6)) return null;
        int millivolts = U16(raw, 11);
        if (millivolts is < 3300 or > 4250) return null;
        if (raw[9] == 6) return new(100, false, true, State.Full, "Headset battery full");
        bool charging = raw[9] == 5;
        var curve = charging ? StingerChargingMv : StingerBatteryMv;
        int level = 0;
        for (int i = 1; i < curve.Length; i++)
        {
            if (millivolts < curve[i]) continue;
            int span = curve[i - 1] - curve[i];
            int delta = Math.Min(millivolts - curve[i], span);
            level = 100 - 10 * i + (10 * delta + span / 2) / span;
            break;
        }
        return Value(level, charging) with { IsBatteryEstimated = true };
    }
}
