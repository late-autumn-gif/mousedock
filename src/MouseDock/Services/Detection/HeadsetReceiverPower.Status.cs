using System;
using System.IO;
using static MouseDock.Services.Detection.ExpansionFacts;
using Reading = MouseDock.Services.Detection.ReferenceBatteryProtocol.Reading;
using State = MouseDock.Services.Detection.ReferenceBatteryProtocol.State;

namespace MouseDock.Services.Detection;

internal static partial class HeadsetReceiverPower
{
    internal const string Scape = "FractalScape";
    internal const string G321 = "LogitechG321";
    internal const string G325 = "LogitechG325";
    internal const string AulaA7 = "AulaA7Pro";
    internal const string Nari = "RazerNari";
    internal const string Barracuda2021 = "RazerBarracuda2021";
    internal const string NariEssential = "RazerNariEssential";
    private static readonly byte[] G325Header = [0x50, 0x23, 0x0B, 0, 3, 0x10, 0, 6, 0, 7, 0x0A];
    private static readonly byte[] RazerStatusHeader = [0xFF, 0x0F, 0x05, 0xFE, 0x12, 4, 0x1F, 8, 5];

    private static byte[] StatusRequest(Profile profile) => profile.Family switch
    {
        Scape => Packet(64, 2, 0xF1, 0x21),
        G321 => Packet(67, 0x24, 0x2B),
        G325 => Packet(64, 0x50, 0x23, 0x0B, 0, 3, 0x1A, 0, 3, 0, 7, 0x0A),
        AulaA7 => Packet(64, 0x55, 0x65, 1),
        Nari or Barracuda2021 or NariEssential => Packet(64, 0xFF, 0x0A, 0, 0xFD, 4, 0x12, 0xF1, 2, 5),
        _ => throw new InvalidDataException("This headset uses read-only feature reports")
    };

    private static Reading ReadStatus(ExpansionWire wire, Profile profile, BatteryReplay.Trace trace)
    {
        var request = StatusRequest(profile);
        byte[] sample = null;
        bool Accept(byte[] response)
        {
            int size = profile.IsRazerStatus ? wire.Feature : wire.Input;
            if (response?.Length != size || response.AsSpan().SequenceEqual(request)) return false;
            sample = RedactStatus(profile, response);
            return DecodeStatus(profile, sample) != null;
        }

        if (profile.IsRazerStatus)
        {
            Require(wire.Feature == request.Length && wire.Link.SetFeature(request),
                "Razer status request could not be sent");
            trace?.Add(RequestStage, true, raw: request, keep: true);
            // 接收器无新答复时会返回旧副本。短暂等待并读取新状态，旧副本不当作实时电量。
            for (int i = 0; i < 5; i++)
            {
                wire.Link.Delay(100);
                wire.CheckTime();
                var response = wire.Link.GetFeature(0xFF, wire.Feature);
                wire.CheckTime();
                if (!Accept(response)) continue;
                trace?.Add(ResponseStage, true, raw: sample, keep: true);
                return DecodeStatus(profile, sample);
            }
            return Reading.Failed("No live Razer headset status");
        }

        wire.Drain();
        if (profile.Family == G321)
            Require(wire.Feature == request.Length && wire.Link.SetFeature(request),
                "Logitech G321 battery query could not be sent");
        else
            wire.Send(request);

        trace?.Add(RequestStage, true, raw: request, keep: true);
        wire.Wait(Accept, 1000);
        trace?.Add(ResponseStage, true, raw: sample, keep: true);
        return DecodeStatus(profile, sample);
    }

    private static byte[] RedactStatus(Profile profile, byte[] raw) => profile.Family switch
    {
        Scape => PassiveBatteryNotifications.Mask(raw[..16], 0, 1, 2, 3, 15),
        // G321 回包含配对地址和版本，只保留命令头和电量。
        G321 => PassiveBatteryNotifications.Mask(raw[..15], 0, 1, 2, 3, 14),
        G325 => PassiveBatteryNotifications.Mask(raw[..14], 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 12, 13),
        AulaA7 => raw[..4],
        _ => PassiveBatteryNotifications.Mask(raw[..15], 0, 1, 2, 3, 4, 5, 6, 7, 8, 11, 12, 13, 14)
    };

    private static Reading DecodeStatus(Profile profile, ReadOnlySpan<byte> sample)
    {
        switch (profile.Family)
        {
            case Scape:
                return sample.Length == 16 && sample is [2, 0xF1, 0x21, 0, ..] && sample[15] <= 100
                    ? WithModel(profile, sample[15]) : null;
            case G321:
                return sample.Length == 15 && sample is [0x27, 0x2B, 0, 0x0B, ..] && sample[14] <= 100
                    ? WithModel(profile, sample[14]) : null;
            case G325:
                return sample.Length == 14 && sample[..11].SequenceEqual(G325Header) && sample[12] is >= 1 and <= 100
                    ? WithModel(profile, sample[12], sample[13] switch { 0 => false, 2 => true, _ => null }) : null;
            case AulaA7:
                return sample is [0x55, 0x65, <= 100, 0 or 2]
                    ? WithModel(profile, sample[2], sample[3] == 2 ? false : null) : null;
            case Nari:
            case Barracuda2021:
            case NariEssential:
                if (sample.Length != 15 || !sample[..9].SequenceEqual(RazerStatusHeader) ||
                    ((sample[12] << 8) | sample[13]) is not (>= 2500 and <= 5000)) return null;
                // 充电帧内的档位字节会停留在旧值，只显示当前充电状态。
                return sample[11] switch
                {
                    9 => WithModel(profile, -1, true),
                    6 when sample[14] == 100 => new(100, false, true, State.Full, "Headset reports full", profile.Model),
                    1 or 2 or 3 when sample[14] is 10 or 30 or 50 or 80 or 100 =>
                        WithModel(profile, sample[14], false) with { Diagnostic = "Headset-reported battery step" },
                    _ => null
                };
            default:
                return null;
        }
    }
}
