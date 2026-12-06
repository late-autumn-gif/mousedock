using System;
using System.IO;
using System.Threading;

namespace MouseDock.Services.Detection;

internal static partial class DpiProtocol
{
    private const int RazerV4Maximum = 50000;
    private const int RazerV4TableLength = 80;
    private static int razerV4Transaction;

    private static byte NextRazerV4Transaction() => (byte)(Interlocked.Increment(ref razerV4Transaction) & 0x1F);

    private static DpiSnapshot ReadRazerV4Stages(DpiProfile profile, IDpiLink link)
    {
        var query = RazerRequest(0x86, b => b[9] = RazerStore, NextRazerV4Transaction(), RazerV4TableLength);
        if (!link.SetFeature(query)) throw new IOException("雷蛇 DPI 查询未完整发送");
        byte[] frame = RazerConfirm(link, query);
        int count = frame[11], active = frame[10] - 1;
        int used = 3 + 7 * count;
        bool carbonReceiver = profile.Pid == 0x00F0;
        bool compactCarbonReply = carbonReceiver && frame[6] == used;
        if ((frame[6] != RazerV4TableLength && !compactCarbonReply) || frame[9] != RazerStore ||
            count is < 1 or > 5 || active < 0 || active >= count)
            throw Invalid("雷蛇 档位表无效");
        var stages = new DpiStage[count];
        for (int index = 0; index < count; index++)
        {
            int offset = 12 + index * 7;
            int x = Be(frame, offset + 1), y = Be(frame, offset + 3);
            if (frame[offset] != index + 1 || frame[offset + 5] != 0 || frame[offset + 6] != 0 ||
                x is < RazerMin or > RazerV4Maximum || y is < RazerMin or > RazerV4Maximum)
                throw Invalid("雷蛇 档位编号或 DPI 无效");
            stages[index] = new(x, y);
        }
        if (frame.AsSpan(9 + used, frame[6] - used).IndexOfAnyExcept((byte)0) >= 0)
            throw Invalid("雷蛇 报文包含未识别的档位数据");
        if (carbonReceiver) RequireRazerCarbonOnline(link);
        return new(profile, active, stages, "razer-v4-stages", RazerMin, RazerV4Maximum, 1,
            note: profile.WriteApproved ? "切档保留各档的 X/Y。编辑所选档会将该档两轴设为输入值。" :
                "此连接方式支持读取当前 DPI 和档位");
    }

    private static void RequireRazerCarbonOnline(IDpiLink link)
    {
        // 碳纤维接收器可能保留配置。用已有电量协议的离线值确认鼠标仍在线。
        byte transaction = NextRazerV4Transaction();
        const byte command = RazerBatteryFeature.BatteryLevel;
        if (!link.SetFeature(RazerBatteryFeature.Request(transaction, command)))
            throw new IOException("雷蛇鼠标在线查询未完整发送");
        for (int attempt = 0; attempt < 5; attempt++)
        {
            link.Delay(40);
            byte[] frame = link.GetFeature(0, RazerBatteryFeature.ReportLength);
            if (!RazerBatteryFeature.TryRead(frame, transaction, command, out byte level)) continue;
            if (frame[9] == 0 && level != 255) return;
            break;
        }
        throw Invalid("雷蛇接收器未确认鼠标在线");
    }

    private static byte[] BuildRazerV4StageWrite(DpiSnapshot target) =>
        RazerRequest(0x06, frame =>
        {
            frame[9] = RazerStore;
            frame[10] = (byte)(target.Active + 1);
            frame[11] = (byte)target.Stages.Count;
            // 查询回包的记录从 1 编号。写入记录从 0 编号，活动档仍从 1 编号。
            for (int index = 0; index < target.Stages.Count; index++)
            {
                int offset = 12 + index * 7;
                frame[offset] = (byte)index;
                PutBe(frame, offset + 1, target.Stages[index].X);
                PutBe(frame, offset + 3, target.Stages[index].Y);
            }
        }, NextRazerV4Transaction(), (byte)(3 + target.Stages.Count * 7));
}
