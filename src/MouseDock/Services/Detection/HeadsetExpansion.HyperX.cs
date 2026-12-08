using System;
using System.IO;
using static MouseDock.Services.Detection.ExpansionFacts;

namespace MouseDock.Services.Detection;

internal static class HeadsetExpansionHyperX
{
    internal static (string Family, string Model) Find(ushort vid, ushort pid) => (vid, pid) switch
    {
        (0x03F0, 0x05B7 or 0x0C9D or 0x0FCC) => ("Cloud3", "HyperX Cloud III Wireless"),
        (0x03F0, 0x02CC or 0x06BE) => ("Cloud3S", "HyperX Cloud III S Wireless"),
        (0x03F0, 0x018B or 0x0696) => ("Cloud2", "HyperX Cloud II Wireless"),
        (0x03F0, 0x069F or 0x0995) => ("Cloud3", "HyperX Cloud II Core Wireless"),
        (0x03F0, 0x098D) => ("Alpha", "HyperX Cloud Alpha Wireless"),
        (0x03F0, 0x08BE) => ("Alpha2", "HyperX Cloud Alpha 2 Wireless"),
        (0x03F0, 0x0D93) => ("Stinger2", "HyperX Cloud Stinger 2 Wireless"),
        (0x03F0, 0x01C6) => ("Stinger3", "HyperX Cloud Stinger 3 Wireless (PC)"),
        (0x03F0, 0x03C6) => ("Stinger3", "HyperX Cloud Stinger 3 Wireless (PlayStation)"),
        (0x03F0, 0x0DC5) => ("Stinger3", "HyperX Cloud Stinger 3 Wireless (Xbox)"),
        (0x03F0, 0x0FAE) => ("Mix2", "HyperX Cloud MIX 2"),
        (0x03F0, 0x0CC1) => ("Flight2", "HyperX Cloud Flight 2 (Xbox)"),
        _ => default
    };

    internal static bool IsFamily(string family) =>
        family is "Cloud3" or "Cloud3S" or "Cloud2" or "Alpha" or "Alpha2" or "Stinger2" or "Stinger3" or "Mix2" or "Flight2";

    private static bool IsCloud3BatteryReport(byte[] report) =>
        report is [0x66, 0x89 or 0x0D, ..] && report.Length is >= 5 and <= 64;

    internal static ReferenceBatteryProtocol.Reading DecodeCloud3(byte[] report)
    {
        Require(IsCloud3BatteryReport(report) && (report[2] | report[3]) != 0 && report[4] <= 100,
            "Invalid HyperX report66 battery response");
        return Value(report[4]);
    }

    private static ReferenceBatteryProtocol.Reading ReadCloud3(ExpansionWire wire)
    {
        bool useOutput = wire.Output is >= 62 and <= 64;
        byte[] request = Packet(useOutput ? wire.Output : wire.Feature, 0x66, 0x89);
        int Battery()
        {
            wire.Drain();
            if (useOutput)
                wire.Send(request);
            else
            {
                Require(wire.Link.SetFeature(request), "HyperX Feature query failed");
                wire.Trace?.Add("expansion-set-feature", true, raw: request, keep: true);
            }
            wire.Link.Delay(100);
            return DecodeCloud3(wire.Wait(IsCloud3BatteryReport, 1200)).Level;
        }
        Battery();
        int level = Battery();
        // 已验证的 Feature 变体只查询电量，不能把 Output 充电命令改用 Feature 发送。
        return useOutput ? WithOptionalCharge(level, () =>
        {
            wire.Drain();
            wire.Send(Packet(wire.Output, 0x66, 0x8A));
            return wire.Wait(b => b.Length == wire.Input && b is [0x66, 0x8A, ..], 600)[2];
        }, allowFull: false) : Value(level);
    }

    private static bool IsCloud2(byte[] report, byte command) =>
        report is [0x06, 0xFF, 0xBB, _, ..] && report.Length == 20 && report[3] == command;

    internal static ReferenceBatteryProtocol.Reading DecodeCloud2(byte[] report)
    {
        Require(IsCloud2(report, 2) && report.AsSpan(4).ContainsAnyExcept((byte)0) && report[7] <= 100,
            "Invalid HyperX report06 battery response");
        return Value(report[7]);
    }

    private static ReferenceBatteryProtocol.Reading ReadCloud2(ExpansionWire wire, bool stinger)
    {
        byte[] Query(byte command)
        {
            wire.Drain();
            wire.Send(Packet(wire.Output, 0x06, 0xFF, 0xBB, command));
            wire.Link.Delay(100);
            return wire.Wait(b => IsCloud2(b, command), command == 3 ? 650 : 1100);
        }
        if (stinger) Require(Query(1)[4] == 1, "HyperX Stinger 2 link inactive");
        DecodeCloud2(Query(2));
        int level = DecodeCloud2(Query(2)).Level;
        return WithOptionalCharge(level, () => Query(3)[4], allowFull: stinger);
    }

    private static ReferenceBatteryProtocol.Reading ReadAlpha(ExpansionWire wire)
    {
        int Query(byte command, bool rejectEcho = false)
        {
            byte[] packet = Packet(wire.Output, 0x21, 0xBB, command);
            wire.Drain();
            wire.Send(packet);
            return wire.Wait(b => b.Length == wire.Input && b is [0x21, 0xBB, _, ..] &&
                b[2] == command && (!rejectEcho || !b.AsSpan().SequenceEqual(packet)),
                command == 0x0C ? 650 : 1100)[3];
        }
        Require(Query(3) is 0 or 2, "HyperX Cloud Alpha link inactive");
        Require(Query(0x0B, true) <= 100, "Invalid HyperX Cloud Alpha first battery response");
        int level = Query(0x0B, true);
        Require(level <= 100, "Invalid HyperX Cloud Alpha battery response");
        return WithOptionalCharge(level, () => Query(0x0C), allowFull: false);
    }

    internal static ReferenceBatteryProtocol.Reading DecodeAlpha2(byte[] report)
    {
        Require(report is [0x51, 0x02, <= 100, ..] && report.Length == 64,
            "Invalid HyperX universal battery response");
        return Power(report[2], report[3], allowFull: true);
    }

    private static ReferenceBatteryProtocol.Reading ReadUniversal(ExpansionWire wire)
    {
        byte[] Query(byte report, byte command) => wire.Exchange(Packet(wire.Output, report, command),
            b => b.Length == wire.Input && b[0] == report + 1 && b[1] == command, 1100);
        // 专用接收器只接受主设备应答。共享接收器的 slot 位、底座单独通电均不能证明耳机在线。
        Require(Query(0x52, 0x01)[2] == 1, "HyperX universal headset link inactive");
        DecodeAlpha2(Query(0x50, 0x02));
        return DecodeAlpha2(Query(0x50, 0x02));
    }

    internal static ReferenceBatteryProtocol.Reading WithOptionalCharge(int level, Func<int> read, bool allowFull)
    {
        try { return Power(level, read(), allowFull); }
        catch (Exception ex) when (ex is IOException or InvalidDataException) { return Value(level); }
    }

    internal static ReferenceBatteryProtocol.Reading Power(int level, int state, bool allowFull) => state switch
    {
        0 => Value(level, false),
        1 => Value(level, true),
        2 when allowFull => Value(level, false) with { Status = ReferenceBatteryProtocol.State.Full },
        _ => Value(level)
    };

    internal static ReferenceBatteryProtocol.Reading Read(ExpansionWire wire, string family)
    {
        wire.TraceInput = Redact;
        return family switch
        {
            "Cloud3" => ReadCloud3(wire),
            "Cloud2" or "Stinger2" => ReadCloud2(wire, family == "Stinger2"),
            "Alpha" => ReadAlpha(wire),
            "Alpha2" or "Flight2" => ReadUniversal(wire),
            "Cloud3S" or "Stinger3" or "Mix2" => HeadsetExpansionCloud3S.Read(wire, family),
            _ => ReferenceBatteryProtocol.Reading.Failed("Unsupported HyperX headset family")
        };
    }

    internal static bool AllowsOutput(string family, byte[] packet)
    {
        int prefix = (family, packet) switch
        {
            ("Cloud3", [0x66, 0x89 or 0x8A, ..]) => 2,
            ("Cloud2", [0x06, 0xFF, 0xBB, 0x02 or 0x03, ..]) => 4,
            ("Stinger2", [0x06, 0xFF, 0xBB, 0x01 or 0x02 or 0x03, ..]) => 4,
            ("Alpha", [0x21, 0xBB, 0x03 or 0x0B or 0x0C, ..]) => 3,
            ("Alpha2" or "Flight2", [0x52, 0x01, ..] or [0x50, 0x02, ..]) => 2,
            ("Cloud3S", [0x0C, 0x02, 0x03, 0x01, 0x00, 0x06 or 0x48, ..]) => 6,
            ("Stinger3" or "Mix2", [0x0C, 0x02, 0x03, 0x01, 0x00, 0x02 or 0x06, ..]) => 6,
            _ => 0
        };
        return prefix != 0 && !packet.AsSpan(prefix).ContainsAnyExcept((byte)0);
    }

    private static byte[] Redact(byte[] report)
    {
        int bytes = report switch
        {
            [0x66, 0x89 or 0x0D, ..] => 5,
            [0x66, 0x8A, ..] => 3,
            [0x06, 0xFF, 0xBB, 0x02, ..] => 8,
            [0x06, 0xFF, 0xBB, 0x01 or 0x03, ..] => 5,
            [0x21, 0xBB, 0x03 or 0x0B or 0x0C, ..] => 4,
            [0x51, 0x02, ..] => 4,
            [0x53, 0x01, ..] => 3,
            [0x0C, 0x02, 0x03, 0x01, 0, 0x06, ..] => 9,
            [0x0C, 0x02, 0x03, 0x01, 0, 0x02 or 0x48, ..] => 7,
            [0x0D, 0x02, 0x03, 0, 0x0A or 0x0C, ..] => 6,
            _ => 0
        };
        if (bytes == 0) return [];
        var redacted = new byte[report.Length];
        report.AsSpan(0, Math.Min(bytes, report.Length)).CopyTo(redacted);
        return redacted;
    }
}
