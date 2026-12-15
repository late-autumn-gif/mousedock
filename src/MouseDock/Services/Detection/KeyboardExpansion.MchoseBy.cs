using System;
using static MouseDock.Services.Detection.KeyboardExpansionProtocol;

namespace MouseDock.Services.Detection;

internal static class KeyboardExpansionMchoseBy
{
    internal const string UnconfirmedFullDiagnostic = "MCHOSE 接收器返回未经确认的满电值";

    internal static bool HasUnconfirmedFullReply(ushort vid, ushort pid, string product, ushort? revision) =>
        vid == 0x41E4 && pid == 0x2001 && revision is 0x3000 or 0x3001 &&
        KeyboardExpansionProfiles.Name(product) == "MCHOSE 2.4G WIRELESS";

    internal static ReferenceBatteryProtocol.Reading Decode(byte[] raw, bool checkUnconfirmedFull = false)
    {
        Require(raw.Length is >= 20 and <= 65 && raw.AsSpan(20).IndexOfAnyExcept((byte)0) < 0,
            "Invalid MCHOSE report19 padding");
        var b = raw.AsSpan(0, 20);
        int sum = 0;
        for (int i = 0; i < 19; i++) sum += b[i];
        Require(b[0] == 19 && b[1] == 74 && b[2] == 1 && b[3] == 0 && b[4] == 2 && b[5] <= 100 &&
            b[7..19].IndexOfAnyExcept((byte)0) < 0 && b[19] == (byte)(sum & 255) &&
            (b[6] & 15) <= 1 && (b[6] >> 4) <= 1 &&
            !b.SequenceEqual(Packet(20, 19, 74, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 94)),
            "Invalid MCHOSE report19 battery");
        // Official Parser().endianness("little"): fullStatus is the LOW nibble,
        // chargeStatus is the HIGH nibble. 0x01 means full, not charging.
        // 这两版共享接收器在用户报告中反复返回同一满电帧，无法确认这是键盘的当前电量。
        if (checkUnconfirmedFull && b[5] == 100 && b[6] == 1)
            return ReferenceBatteryProtocol.Reading.Failed(UnconfirmedFullDiagnostic);
        return Value(b[5], (b[6] >> 4) == 1);
    }
    // M HUB useBattery 的无线 0A/05 通知。只在两次查询均为可疑满电时采用，
    // 队列中本轮请求之前的旧帧、其他类型和没有校验的帧一律不采用。
    internal static ReferenceBatteryProtocol.Reading Notification(byte[] b)
    {
        if (b is not { Length: 20 } || b[0] != 19 || b[1] != 10 || b[5] != 5 ||
            b[6] >= 100 || b[7] is not (0 or 16) || b.AsSpan(8, 11).ContainsAnyExcept((byte)0)) return null;
        int sum = 0;
        for (int i = 0; i < 19; i++) sum += b[i];
        return (byte)sum == b[19] ? Value(b[6], b[7] == 16) : null;
    }

    internal static byte[] Request(int output)
    {
        var b = Packet(output, 19, 74, 1);
        b[19] = 94;
        return b;
    }
    internal static ReferenceBatteryProtocol.Reading Read(KeyboardExpansionWire wire, bool checkUnconfirmedFull = false)
    {
        ReferenceBatteryProtocol.Reading result = null;
        ReferenceBatteryProtocol.Reading notification = null;
        bool allUnconfirmed = checkUnconfirmedFull;
        for (int i = 0; i < 2; i++)
        {
            result = Decode(wire.Exchange(Request(wire.Output),
                b =>
                {
                    if (checkUnconfirmedFull && Notification(b) is { } fresh)
                    {
                        notification = fresh;
                        wire.Trace?.Add("mchose-power-event", true, raw: b, keep: true);
                    }
                    return b.Length >= 20 && b[0] == 19 && b[1] == 74;
                }, 1500), checkUnconfirmedFull);
            allUnconfirmed &= result.Diagnostic == UnconfirmedFullDiagnostic;
        }
        return allUnconfirmed && notification != null ? notification : result;
    }
}
