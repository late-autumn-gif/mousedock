using System;
using Link = MouseDock.Services.Detection.ReferenceBatteryProtocol.ILink;
using Reading = MouseDock.Services.Detection.ReferenceBatteryProtocol.Reading;
using State = MouseDock.Services.Detection.ReferenceBatteryProtocol.State;

namespace MouseDock.Services.Detection;

internal static class SprimePm1Battery
{
    private const byte ReportId = 5;
    private const byte ReadBattery = 0x15;
    private const byte ReadPairedProduct = 0x22;
    internal const string Family = "sprime-pm1";
    internal const string Reader = "ExtraMouse:" + Family;

    internal static Reading Read(Link link, int featureLength, BatteryReplay.Trace trace = null)
    {
        // Windows uses the largest Feature report length of the collection. Report 05
        // still carries only 31 payload bytes when report 04 shares the collection.
        if (featureLength is not (32 or 704)) return Reading.Failed("PM1 Feature 长度无效");

        int pairedProduct = PairedProduct(Query(link, featureLength, ReadPairedProduct));
        if (pairedProduct is not (0xAC11 or 0xAC12 or 0xAC13))
            return Reading.Failed("PM1 配对型号未确认");

        var status = Query(link, featureLength, ReadBattery);
        if (status == null || status[12] > 1)
            return Reading.Failed("PM1 状态应答无效");
        if (status[12] == 0)
            return new(-1, false, false, State.Sleep, "PM1 休眠或离线");
        if (status[9] > 100 || status[10] > 1 || status[11] > 1)
            return Reading.Failed("PM1 电量或充电字段无效");

        if (PairedProduct(Query(link, featureLength, ReadPairedProduct)) != pairedProduct)
            return Reading.Failed("PM1 配对型号变化或复核失败");

        // The official driver displays 100% when the device sets its full-charge flag.
        bool full = status[11] == 1;
        bool charging = !full && status[10] == 1;
        trace?.Add("mouse-feature-response", true, raw: status, result: "validated-battery-frame");
        return new(full ? 100 : status[9], charging, true,
            full ? State.Full : charging ? State.Charging : State.Online,
            "PM1 设备上报电量", "Sprime PM1");
    }

    private static int PairedProduct(byte[] reply) =>
        reply == null ? -1 : reply[9] | reply[10] << 8;

    private static byte[] Query(Link link, int length, byte command)
    {
        var request = new byte[length];
        request[0] = ReportId;
        request[1] = command;
        request[4] = 1;
        if (command == ReadPairedProduct) request[7] = 0x16;
        if (!link.SetFeature(request)) return null;
        link.Delay(90);
        var reply = link.GetFeature(ReportId, length);
        return reply?.Length == length && reply[0] == ReportId && reply[1] == command &&
            !reply.AsSpan().SequenceEqual(request) ? reply : null;
    }
}
