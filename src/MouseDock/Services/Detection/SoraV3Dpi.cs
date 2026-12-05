using System;
using System.IO;

namespace MouseDock.Services.Detection;

internal static class SoraV3Dpi
{
    internal const byte ReportId = 6;
    internal const int ReportLength = 16;
    private const byte CurrentProfile = 0x10, Online = 0x13, PairedProduct = 0xA7;
    private const byte ActiveStage = 0x1C, StageCount = 0x1E, StageDpi = 0x04;
    private const ushort MousePid = 0xE010;
    private const int Maximum = 45000;

    internal static DpiSnapshot Read(DpiProfile profile, IDpiLink link)
    {
        void ConfirmMouse()
        {
            if (profile.Wired) return;
            if (Query(link, Online)[8] != 1 || Le(Query(link, PairedProduct), 8) != MousePid)
                throw new InvalidDataException("接收器未返回在线的 Ninjutso Sora V3");
        }
        ConfirmMouse();
        byte selected = Query(link, CurrentProfile)[8];
        int count = Query(link, StageCount, selected)[8];
        int active = Query(link, ActiveStage, selected)[8];
        if (count is < 1 or > 4 || active >= count)
            throw new InvalidDataException("Sora V3 DPI 档位无效");
        var stages = new DpiStage[count];
        for (byte stage = 0; stage < count; stage++)
        {
            var reply = Query(link, StageDpi, selected, stage);
            int value = Le(reply, 8);
            if (value is < 1 or > Maximum || reply[10] != 0)
                throw new InvalidDataException("Sora V3 DPI 超出范围或使用小数值");
            stages[stage] = new(value, value);
            // DPI 应答没有可核验的请求档号，两次同命令之间用不同命令隔开。
            if (stage + 1 < count && Query(link, ActiveStage, selected)[8] != active)
                throw new InvalidDataException("Sora V3 当前档位在读取期间变化");
        }
        if (Query(link, CurrentProfile)[8] != selected ||
            Query(link, StageCount, selected)[8] != count || Query(link, ActiveStage, selected)[8] != active)
            throw new InvalidDataException("Sora V3 配置或当前档位在读取期间变化");
        ConfirmMouse();
        return new(profile, active, stages, "sora-v3", 1, Maximum, 1, false,
            "Ninjutso Sora V3 当前档位及设备档值，只读");
    }

    private static int Le(byte[] frame, int offset) => frame[offset] | frame[offset + 1] << 8;

    private static byte[] Query(IDpiLink link, byte command, byte profile = 0, byte stage = 0)
    {
        if (command is (StageDpi or ActiveStage or StageCount) && profile == 0)
            throw new InvalidDataException("Sora V3 未返回有效的配置编号");
        var request = new byte[ReportLength];
        request[0] = ReportId;
        request[1] = command;
        request[4] = 1;
        request[6] = command == StageDpi ? (byte)1 : (byte)0;
        request[7] = profile;
        request[8] = stage;
        if (!link.SetFeature(request)) throw new IOException("Sora V3 DPI 查询未发送");
        for (int attempt = 0; attempt < 4; attempt++)
        {
            link.Delay(attempt == 0 ? 20 : 50);
            var frame = link.GetFeature(ReportId, ReportLength);
            if (frame is { Length: ReportLength } && frame[0] == ReportId && frame[1] == command &&
                !frame.AsSpan().SequenceEqual(request)) return frame;
        }
        throw new TimeoutException("Sora V3 DPI 查询未收到对应回复");
    }

    internal static bool IsQuery(byte[] frame) =>
        frame is { Length: ReportLength } && frame[0] == ReportId &&
        frame[1] is CurrentProfile or Online or PairedProduct or StageCount or ActiveStage or StageDpi;
}
