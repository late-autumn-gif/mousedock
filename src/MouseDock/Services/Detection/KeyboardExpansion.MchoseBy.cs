using System;
using static MouseDock.Services.Detection.KeyboardExpansionProtocol;

namespace MouseDock.Services.Detection;

internal static class KeyboardExpansionMchoseBy
{
    internal static ReferenceBatteryProtocol.Reading Decode(byte[] raw)
    {
        Require(raw.Length is >= 20 and <= 65 && raw.AsSpan(20).IndexOfAnyExcept((byte)0) < 0,
            "Invalid MCHOSE report19 padding");
        var b = raw.AsSpan(0, 20);
        Require(b[0] == 19 && b[1] == 74 && b[2] == 1 && b[3] == 0 && b[4] == 2 && b[5] <= 100 &&
            b[7..19].IndexOfAnyExcept((byte)0) < 0 && ValidChecksum(b) &&
            (b[6] & 15) <= 1 && (b[6] >> 4) <= 1 &&
            !b.SequenceEqual(Packet(20, 19, 74, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 94)),
            "Invalid MCHOSE report19 battery");
        // Official Parser().endianness("little"): fullStatus is the LOW nibble,
        // chargeStatus is the HIGH nibble. 0x01 means full, not charging.
        return Value(b[5], (b[6] >> 4) == 1);
    }
    internal static byte[] Request(int output)
    {
        var b = Packet(output, 19, 74, 1);
        b[19] = 94;
        return b;
    }
    internal static ReferenceBatteryProtocol.Reading Read(KeyboardExpansionWire wire) => ReadBattery(wire, true);

    private static ReferenceBatteryProtocol.Reading ReadBattery(KeyboardExpansionWire wire, bool keepInput)
    {
        ReferenceBatteryProtocol.Reading result = null;
        for (int i = 0; i < 2; i++)
        {
            var reply = wire.Exchange(Request(wire.Output),
                b => b.Length >= 20 && b[0] == 19 && b[1] == 74, 1500, keepInput: keepInput);
            result = Decode(reply);
            if (!keepInput) wire.Trace?.Add("k87-battery-response", true, raw: reply, keep: true);
        }
        return result;
    }

    internal static ReferenceBatteryProtocol.Reading ReadK87(KeyboardExpansionWire wire)
    {
        void VerifyModel()
        {
            // M HUB's getPassWord query returns a six-byte model signature on report 19.
            var request = Packet(20, 0x13, 0x05, 0x01);
            request[^1] = 0x19;
            var reply = wire.Exchange(request,
                b => b.Length == 20 && b[0] == 0x13 && b[1] == 0x05 &&
                    b[2] == 1 && b[3] == 0 && ValidChecksum(b), 1500, keepInput: false);
            bool matched = reply.AsSpan(4, 6).SequenceEqual(new byte[] { 3, 0, 0, 0, 1, 0x35 });
            wire.Trace?.Add("k87-model-match", matched);
            Require(matched, "Paired keyboard did not identify as MCHOSE K87");
        }

        VerifyModel();
        var battery = ReadBattery(wire, false);
        VerifyModel();
        return battery with { Model = "MCHOSE K87" };
    }

    private static bool ValidChecksum(ReadOnlySpan<byte> report)
    {
        int sum = 0;
        foreach (byte value in report[..^1]) sum += value;
        return (sum & 255) == report[^1];
    }
}
