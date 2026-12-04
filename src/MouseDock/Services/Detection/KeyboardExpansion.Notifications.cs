using System;
using System.IO;
using static MouseDock.Services.Detection.KeyboardExpansionProtocol;

namespace MouseDock.Services.Detection;

internal static class KeyboardExpansionNotifications
{
    internal const string RapooV700Family = "RapooV700Diy75";
    internal const string RapooV700Reader = "ExtraKeyboard:" + RapooV700Family;
    internal const string RapooV700Model = "雷柏 V700DIY-75";
    internal const string RapooV700Product = "Rapoo 2.4G Wireless Device";
    internal const string RapooV700Start = "v700diy75-listen";
    internal const string RapooV700Input = "v700diy75-input";
    internal const int RapooV700Length = 24;
    internal const int RapooV700TimeoutMs = 5500;

    internal static bool IsRapooV700Collection(string label, ushort page, ushort usage, int input) =>
        (label == "MI_02" || label?.StartsWith("MI_02/COL_", StringComparison.Ordinal) == true) &&
        page == 0xFF00 && usage == 2 && input is RapooV700Length or (RapooV700Length + 1);

    internal static ReferenceBatteryProtocol.Reading DecodeRapoo(byte[] b)
    {
        Require(b.Length is 9 or 10 && IsRapooStatus(b),
            "Invalid Rapoo V700 notification");
        return Value(b[8], b[7] == 2);
    }

    private static bool IsRapooStatus(byte[] b) =>
        b[0] == 0xBD && b[1] == 1 && b[7] is 1 or 2 && b[8] <= 100;

    private static bool IsRapooV700Status(byte[] b) =>
        b is { Length: RapooV700Length } && IsRapooStatus(b) && b[8] != 0;

    internal static ReferenceBatteryProtocol.Reading DecodeRapooV700(byte[] b)
    {
        Require(IsRapooV700Status(b), "Invalid Rapoo V700DIY-75 notification");
        return Value(b[8], b[7] == 2, RapooV700Model) with { Diagnostic = "Fresh Rapoo V700DIY-75 Input BD" };
    }

    internal static ReferenceBatteryProtocol.Reading ReadRapooV700(KeyboardExpansionWire wire)
    {
        // 接收器约每 5 秒主动上报一次。只在新打开的句柄监听一份状态帧，避免等待两个周期。
        wire.Trace?.Add(RapooV700Start, true);
        long start = wire.Link.Now;
        try
        {
            var raw = wire.Wait(IsRapooV700Status, RapooV700TimeoutMs, recordTrace: false);
            if (wire.Link.Now - start > RapooV700TimeoutMs) throw new IOException("Rapoo V700DIY-75 report arrived late");
            var sample = PassiveBatteryNotifications.Mask(raw, 0, 1, 7, 8);
            wire.Trace?.Add(RapooV700Input, true, raw: sample, keep: true);
            return DecodeRapooV700(raw);
        }
        catch (IOException)
        {
            wire.Trace?.Add("v700diy75-response-deadline", false);
            throw;
        }
    }
    internal static ReferenceBatteryProtocol.Reading DecodeAula(byte[] b)
    {
        Require(b.Length == 20 && b[0] == 19 && b[1] == 0x0A && b[2] == 1 && b[3] == 0 &&
            b[4] == 4 && b[5] == 5 && b[6] <= 100, "Not a keyboard percentage notification");
        int sum = 0;
        for (int i = 0; i < 19; i++) sum += b[i];
        Require((sum & 255) == b[19], "Keyboard notification checksum mismatch");
        return Value(b[6]);
    }
    internal static ReferenceBatteryProtocol.Reading Read(KeyboardExpansionWire wire, bool rapoo)
    {
        ReferenceBatteryProtocol.Reading last = null;
        for (int i = 0; i < 2; i++)
        {
            var b = wire.Wait(b =>
            {
                try { if (rapoo) DecodeRapoo(b); else DecodeAula(b); return true; }
                catch (System.IO.InvalidDataException) { return false; }
            }, 1500);
            last = rapoo ? DecodeRapoo(b) : DecodeAula(b);
        }
        return last;
    }
}
