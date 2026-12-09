using System;
using System.IO;
using static MouseDock.Services.Detection.ExpansionFacts;
using Reading = MouseDock.Services.Detection.ReferenceBatteryProtocol.Reading;

namespace MouseDock.Services.Detection;

internal static partial class HeadsetReceiverPower
{
    private static readonly Profile[] ReceiverAdditions =
    [
        JblV3(0x218D, "520"), JblV3(0x218E, "520", wired: true),
        JblV3(0x21A7, "520X"), JblV3(0x21A9, "520X", wired: true),
        JblV3(0x2125, "650"), JblV3(0x2126, "650", wired: true),
        JblV3(0x213B, "650X"), JblV3(0x213D, "650X", wired: true),
        JblV3(0x219A, "850"), JblV3(0x219B, "850", wired: true),
        JblV3(0x2127, "950"), JblV3(0x2128, "950", wired: true),
        JblV3(0x213E, "950X"), JblV3(0x2140, "950X", wired: true),
        Race(0x34F0, 0x3210, "SkullcandyPlyr", "Skullcandy PLYR"),
        Race(0x34F0, 0x5310, "SkullcandyCrusherPlyr720", "Skullcandy Crusher PLYR 720"),
        Race(0x3738, 0x0072, "EndorfyViro", "ENDORFY Viro Wireless"),
        Race(0x0ECB, 0x20D9, "AkgN9Hybrid", "AKG N9 Hybrid")
    ];

    private static Profile JblV3(ushort pid, string model, bool wired = false) =>
        new(0x0ECB, pid, "JblHidV3" + model, "JBL Quantum " + model + " Wireless",
            wired ? "USB" : "2.4G", 0xFF12, 0, null, null, null, null, InputId: 0x86, FeatureId: 0x88);

    private static Profile Race(ushort vid, ushort pid, string family, string model) =>
        new(vid, pid, family, model, "2.4G", 0xFF13, 1, null, 62, 62, null, InputId: 7, OutputId: 6);

    internal static byte[] JblV3Request(int length) => Packet(length, 0x88, 0, 0xDD, 1, 0, 1, 0, 2, 0, 0x0D, 0);

    private static Reading DecodeJblV3(Profile profile, ReadOnlySpan<byte> raw)
    {
        if (raw is not [0x86, 0, 0xDD, 1, 0, 1, ..] || raw.Length < 16 || (raw[10] & 0x80) != 0 ||
            raw[11] != 0x0D || raw[12] != 0 || raw[13] != 1 || raw[14] != 0 || (raw[15] & 0x7F) > 100)
            return null;
        return WithModel(profile, raw[15] & 0x7F, (raw[15] & 0x80) != 0);
    }

    private static Reading ReadJblV3(ExpansionWire wire, Profile profile, BatteryReplay.Trace trace)
    {
        wire.Drain();
        var request = JblV3Request(wire.Feature);
        Require(wire.Link.SetFeature(request), "JBL battery feature query failed");
        trace?.Add(RequestStage, true, raw: request, keep: true);
        var raw = wire.Wait(b => b.Length == wire.Input && DecodeJblV3(profile, b) != null, 800);
        byte[] sample = PassiveBatteryNotifications.Mask(raw[..16], 0, 1, 2, 3, 4, 5, 10, 11, 12, 13, 14, 15);
        trace?.Add(ResponseStage, true, raw: sample, keep: true);
        return DecodeJblV3(profile, sample);
    }

    private static Reading DecodeRaceExpansion(Profile profile, ReadOnlySpan<byte> indication) =>
        indication is [5, 0x5D, 5, 0, 0xD6, 0x0C, 0, 0, <= 100]
            ? WithModel(profile, indication[8]) : null;

    private static Reading ReadRaceExpansion(ExpansionWire wire, Profile profile, BatteryReplay.Trace trace)
    {
        wire.Drain();
        var input = wire.Link as IExpansionInputReport;
        var old = input?.GetInputReport(7);
        var request = Request(profile);
        wire.Send(request);
        trace?.Add(RequestStage, true, raw: request, keep: true);

        // 中断队列已经排空。GET_REPORT 只作为补充，必须观察到查询后的有效分片与旧快照不同。
        var fragments = new byte[256];
        int count = 0;
        byte[] Extract(byte[] report)
        {
            if (report is not [7, >= 1 and <= 59, 0x80, ..] || report.Length != 62) return null;
            if (count + report[1] > fragments.Length) throw new InvalidDataException("RACE battery fragment buffer exceeded");
            report.AsSpan(3, report[1]).CopyTo(fragments.AsSpan(count));
            count += report[1];
            int consumed = 0;
            while (count - consumed >= 4)
            {
                var data = fragments.AsSpan(consumed, count - consumed);
                if (data[0] != 5) { consumed++; continue; }
                int length = U16(fragments, consumed + 2);
                if (length is < 2 or > 96) { consumed++; continue; }
                int end = length + 4;
                if (data.Length < end) break;
                if (data[..end] is [5, 0x5B, 3, 0, 0xD6, 0x0C, not 0])
                    throw new InvalidDataException("Headset rejected the RACE battery query");
                if (DecodeRaceExpansion(profile, data[..end]) != null) return data[..end].ToArray();
                consumed += end;
            }
            if (consumed != 0)
            {
                fragments.AsSpan(consumed, count - consumed).CopyTo(fragments);
                count -= consumed;
            }
            return null;
        }

        for (int i = 0; i < 12; i++)
        {
            wire.CheckTime();
            var irq = wire.Link.Read(50);
            byte[] sample = Extract(irq);
            if (sample == null && count == 0 && old != null && irq == null)
            {
                var current = input.GetInputReport(7);
                if (current != null && !current.AsSpan().SequenceEqual(old))
                {
                    sample = Extract(current);
                    // GET_REPORT 可以反复读到同一页，只接受本次产生的完整应答。
                    count = 0;
                    old = current;
                }
            }
            if (sample == null) continue;
            trace?.Add(ResponseStage, true, raw: sample, keep: true);
            return DecodeRaceExpansion(profile, sample);
        }
        return Reading.Failed("Headset did not send fresh RACE battery data");
    }
}
