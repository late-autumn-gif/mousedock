using static MouseDock.Services.Detection.ExpansionFacts;

namespace MouseDock.Services.Detection;

internal static class RapooStatusDpi
{
    internal static ReferenceBatteryProtocol.Reading AttachVt2(ReferenceBatteryProtocol.Reading reading,
        byte[] report, ushort receiverPid)
    {
        var (modelPid, model) = receiverPid switch
        {
            0x1B20 => (0x4B20, "雷柏 VT2 RT V2"),
            0x1B21 => (0x4B21, "雷柏 VT2 RT MASTER V2"),
            _ => (0, null)
        };
        if (model == null || reading is not { Level: >= 0 }) return reading;
        if (report is { Length: 20 } && report[19] == 0) report = report[..19];
        var result = Attach(reading, report, (ushort)modelPid, false, 40000, 1);
        return result.Dpi == null ? result : result with { Model = model };
    }

    internal static ReferenceBatteryProtocol.Reading Attach(ReferenceBatteryProtocol.Reading reading, byte[] report,
        ushort modelPid, bool wired, int maximum, int minimum = 10)
    {
        // A HUB 的 hm 解析器在报告 ID 后以小端序读取 X、Y 和鼠标本体 PID。
        if (report is not { Length: 19 } || report[0] != 7 || (report[1] & 0x0F) != (wired ? 2 : 0) ||
            U16(report, 13) != modelPid || !wired && (report[18] & 0x80) == 0) return reading;
        int x = U16(report, 3), y = U16(report, 5);
        if (x < minimum || y < minimum || x > maximum || y > maximum) return reading;
        return reading with
        {
            DpiValue = x,
            Dpi = new(0, 0, 1, x != y, [x], MouseDpiProtocol.RapooStatus, Writable: false, CurrentY: y)
        };
    }
}
