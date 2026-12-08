using System;
using System.Collections.Generic;

namespace MouseDock.Services.Detection;

internal static class ValkyrieGet10Protocol
{
    internal const string M2Name = "瓦尔基里 VK M2 1K";
    internal const string M3Name = "瓦尔基里 VK M3 单色版";
    internal const string ReplayReader = "SharedReceiverGet10";
    internal const int ReportLength = 33;

    // 原厂 M2 1.0.0.6 与 M3 Series 1.0.0.5 的 config.xml。
    // 有线与接收器共用型号区分字段，USB 产品编号只用来缩小查询范围。
    internal static bool IsWired(ushort vid, ushort pid) =>
        vid == 0x248A && pid is 0x5C2E or 0x5D2E or 0x5E2E;

    internal static bool IsReceiver(ushort vid, ushort pid) =>
        vid is 0x248A or 0x249A && pid == 0x5C2F;

    internal static bool IsPort(ushort vid, ushort pid) => IsWired(vid, pid) || IsReceiver(vid, pid);

    internal static bool SupportsModel(ushort vid, ushort pid, string model) => model switch
    {
        M2Name => IsPort(vid, pid),
        M3Name => IsWired(vid, pid) || VendorProtocol.IsVkM3Receiver(vid, pid),
        VendorProtocol.VkM3LiteName => VendorProtocol.IsVkM3Receiver(vid, pid),
        _ => false
    };

    internal static string Identity(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 8) return null;
        var code = payload.Slice(4, 4);
        if (code.SequenceEqual("M183"u8)) return "M183";
        if (code.SequenceEqual("E023"u8)) return "E023";
        if (code.SequenceEqual("M220"u8)) return "M220";
        return null;
    }

    internal static bool IsIdentity(string identity) => identity is "M183" or "E023" or "M220";

    internal static ReadOnlySpan<byte> Payload(ReadOnlySpan<byte> frame) =>
        frame.Length == ReportLength && frame[0] == 0 ? frame[1..] : frame.Length == ReportLength - 1 ? frame : [];

    internal static byte Checksum(ReadOnlySpan<byte> payload)
    {
        int sum = 0;
        foreach (byte b in payload.Slice(4, 27)) sum += b;
        return unchecked((byte)sum);
    }

    internal static bool TryDecode(ReadOnlySpan<byte> frame, ushort vid, ushort pid,
        out ReferenceBatteryProtocol.Reading reading)
    {
        reading = null;
        var payload = Payload(frame);
        string identity = Identity(payload);
        string model = identity switch
        {
            "M183" => M2Name,
            "E023" => M3Name,
            "M220" => VendorProtocol.VkM3LiteName,
            _ => null
        };
        if (!SupportsModel(vid, pid, model) || payload[..4] is not [0x10, 0, 1, 0x0B] ||
            payload[14] != 1 || payload[12] > 2 || payload[13] > 100 || Checksum(payload) != payload[31])
            return false;

        // 官方 HID 层剥离 Windows 报告 ID 后，电量与充电标志位于同一条在线应答。
        bool charging = payload[12] == 1;
        reading = new(payload[13], charging, true,
            charging ? ReferenceBatteryProtocol.State.Charging : ReferenceBatteryProtocol.State.Online,
            identity + " 实时身份与电量", model, identity);
        return true;
    }

    internal static bool MatchesDpiCollection(int mi, ushort page, ushort usage, int input, int output,
        IReadOnlySet<byte> inputIds, IReadOnlySet<byte> outputIds) =>
        mi == 2 && (page >= 0xFF00 || page == 1 && usage == 0) &&
        input == ReportLength && output == ReportLength && inputIds.SetEquals([0]) && outputIds.SetEquals([0]);
}
