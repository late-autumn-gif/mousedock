using System;
using Reading = MouseDock.Services.Detection.ReferenceBatteryProtocol.Reading;
using State = MouseDock.Services.Detection.ReferenceBatteryProtocol.State;

namespace MouseDock.Services.Detection;

internal static class LamzuParoBattery
{
    internal const string Family = "lamzu-paro";
    internal const string Model = "LAMZU Paro Aurora";
    internal const ushort WiredPid = 0x0007;
    private const byte BatteryCommand = 0x83;
    private const byte PairingCommand = 0x8B;
    private const int ReportLength = 65;

    internal static bool IsCandidate(ushort vid, ushort pid) => vid == 0x37B0 && pid is WiredPid or 0x000D or 0x000E;

    internal static Reading Read(ushort pid, Func<byte[], Func<byte[], bool>, int, int, byte[]> exchange)
    {
        bool wireless = pid != WiredPid;
        if (wireless && !ConfirmPairedParo(exchange))
            return Reading.Failed("LAMZU 未确认接收器配对的是 Paro Aurora");

        var request = Request(2, 2, BatteryCommand);
        var first = exchange(request, IsBatteryReply, 3, 100);
        var latest = first == null ? null : exchange(request, IsBatteryReply, 3, 100);
        if (latest == null) return Reading.Failed("LAMZU 电量应答缺失或无效");

        var report = Payload(latest, BatteryCommand, 2);
        int percent = report[1];
        // An Aurora reply can carry zero for an unavailable mouse. This report
        // does not distinguish that state from an empty battery.
        if (percent == 0)
            return new(-1, false, false, wireless ? State.Sleep : State.Invalid, "LAMZU 电量暂不可用");
        if (wireless && !ConfirmPairedParo(exchange))
            return Reading.Failed("LAMZU 配对型号变化或复核失败");

        bool charging = report[0] == 1;
        return new(percent, charging, true, charging ? State.Charging : State.Online, "LAMZU 设备上报电量", Model);
    }

    private static bool IsBatteryReply(byte[] report) =>
        Payload(report, BatteryCommand, 2) is [<= 1, <= 100];

    private static bool ConfirmPairedParo(Func<byte[], Func<byte[], bool>, int, int, byte[]> exchange)
    {
        var request = Request(1, 6, PairingCommand);
        request[7] = 2;
        var reply = exchange(request, frame => !Payload(frame, PairingCommand, 6).IsEmpty, 3, 100);
        return Payload(reply, PairingCommand, 6) is [_, _, 0x37, 0xB0, 0x00, 0x07];
    }

    private static byte[] Request(byte target, byte payloadLength, byte command)
    {
        var request = new byte[ReportLength];
        request[3] = target;
        request[4] = payloadLength;
        request[6] = command;
        return request;
    }

    private static ReadOnlySpan<byte> Payload(ReadOnlySpan<byte> report, byte command, byte length)
    {
        // HID report ID zero may be included by Windows or omitted by the device.
        if (report.Length == ReportLength && report[0] == 0) report = report[1..];
        if (report.Length is not (64 or 65) || report[0] != 0xA1 ||
            report[3] != length || report[4] != 0 || report[5] != command)
            return default;
        return report.Slice(6, length);
    }
}
