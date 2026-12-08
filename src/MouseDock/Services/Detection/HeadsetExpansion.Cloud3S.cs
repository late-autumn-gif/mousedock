using System;
using static MouseDock.Services.Detection.ExpansionFacts;

namespace MouseDock.Services.Detection;

internal static class HeadsetExpansionCloud3S
{
    private const byte Battery = 0x06;
    private const byte Charging = 0x48;
    private const byte LinkStatus = 0x02;
    private const int ValueOffset = 6;
    private static ReadOnlySpan<byte> ReadHeader => [0x0C, 0x02, 0x03, 0x01, 0x00];

    internal static byte[] Request(byte command)
    {
        Require(command is Battery or Charging or LinkStatus, "Unsupported HyperX report0C query");
        var report = new byte[64];
        ReadHeader.CopyTo(report);
        report[ValueOffset - 1] = command;
        return report;
    }

    private static bool Matches(byte[] report, byte command) =>
        report is { Length: >= ValueOffset + 1 and <= 64 } &&
        report.AsSpan().StartsWith(ReadHeader) && report[ValueOffset - 1] == command;

    internal static int Decode(byte[] report, byte command)
    {
        byte[] request = Request(command);
        Require(Matches(report, command) &&
            (command != Battery || !report.AsSpan().SequenceEqual(request.AsSpan(0, report.Length))),
            "HyperX report0C frame/echo mismatch");
        int value = report[ValueOffset];
        Require(value <= (command == Battery ? 100 : 2), "HyperX report0C power value unknown");
        return value;
    }

    internal static ReferenceBatteryProtocol.Reading Read(ExpansionWire wire, string family = "Cloud3S")
    {
        int? stingerCharge = null;
        int Query(byte command)
        {
            wire.Drain();
            wire.Send(Request(command));
            var reply = wire.Wait(b =>
            {
                if (family == "Stinger3")
                {
                    if (b is [0x0D, 0x02, 0x03, 0x00, 0x0C, 0x00, ..])
                        Require(false, "HyperX Stinger 3 unlinked during read");
                    if (b is [0x0D, 0x02, 0x03, 0x00, 0x0A, <= 1, ..]) stingerCharge = b[5];
                }
                return b.Length == wire.Input && Matches(b, command);
            }, 1200);
            return Decode(reply, command);
        }

        if (family is "Stinger3" or "Mix2")
            Require(Query(LinkStatus) == (family == "Stinger3" ? 2 : 1), "HyperX report0C headset link inactive");
        Query(Battery);
        int level = Query(Battery);
        if (family == "Cloud3S")
            return HeadsetExpansionHyperX.WithOptionalCharge(level, () => Query(Charging), allowFull: false);
        // Stinger 3 只有明确的充电事件；MIX 2 尚无可用的 2.4G 充电字段。
        return HeadsetExpansionHyperX.Power(level, stingerCharge ?? -1, allowFull: false);
    }
}
