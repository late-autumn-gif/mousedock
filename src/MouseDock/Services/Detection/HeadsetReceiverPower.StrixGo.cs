using System;
using static MouseDock.Services.Detection.ExpansionFacts;
using Reading = MouseDock.Services.Detection.ReferenceBatteryProtocol.Reading;

namespace MouseDock.Services.Detection;

internal static partial class HeadsetReceiverPower
{
    private static Reading ReadStrixGo(ExpansionWire wire, Profile profile, BatteryReplay.Trace trace)
    {
        byte[] request = Request(profile);
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var raw = wire.FeatureRead(request, 0xFF, delay: 45);
            if (raw[1] == 1) continue; // 接收器的休眠缓存，不参与电量换算。
            byte[] sample = PassiveBatteryNotifications.Mask(raw[..13], 0, 1, 2, 3, 4, 5, 6, 7, 8, 10, 11, 12);
            var reading = DecodeStrixGo(profile, sample);
            if (reading == null) continue;
            trace?.Add(RequestStage, true, raw: request, keep: true);
            trace?.Add(ResponseStage, true, raw: sample, keep: true);
            return reading;
        }
        return Reading.Failed("No fresh Strix Go battery response");
    }

    private static Reading DecodeStrixGo(Profile profile, ReadOnlySpan<byte> sample)
    {
        if (sample is not [0xFF, 0x1B, 5, 0xFE, 0x12, 4, 0x1F, 0x14, 1, _, >= 1 and <= 5, _, _])
            return null;
        int mv = sample[11] | sample[12] << 8;
        if (mv is < 3000 or > 4400) return null;
        bool charging = sample[10] is >= 1 and <= 4;
        int low = charging ? 3970 : 3670;
        int middle = charging ? 4060 : 3760;
        int high = charging ? 4110 : 3930;
        int level = mv <= low ? 25 : mv <= middle ? 50 : mv <= high ? 75 : 100;
        return WithModel(profile, level, charging) with { IsBatteryEstimated = true };
    }
}
