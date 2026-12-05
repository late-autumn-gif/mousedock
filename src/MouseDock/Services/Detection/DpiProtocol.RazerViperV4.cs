using System;
using System.IO;
using System.Threading;

namespace MouseDock.Services.Detection;

internal static partial class DpiProtocol
{
    private const int ViperV4Maximum = 50000;
    private const int ViperV4TableLength = 80;
    private static int viperV4Transaction;

    private static byte NextViperV4Transaction() => (byte)(Interlocked.Increment(ref viperV4Transaction) & 0x1F);

    private static DpiSnapshot ReadRazerViperV4(DpiProfile profile, IDpiLink link)
    {
        var query = RazerRequest(0x86, b => b[9] = RazerStore, NextViperV4Transaction(), ViperV4TableLength);
        if (!link.SetFeature(query)) throw new IOException("Viper V4 Pro DPI 查询未完整发送");
        byte[] frame = RazerConfirm(link, query);
        int count = frame[11], active = frame[10] - 1;
        if (frame[6] != ViperV4TableLength || frame[9] != RazerStore ||
            count is < 1 or > 5 || active < 0 || active >= count)
            throw Invalid("Viper V4 Pro 档位表无效");
        var stages = new DpiStage[count];
        for (int index = 0; index < count; index++)
        {
            int offset = 12 + index * 7;
            int x = Be(frame, offset + 1), y = Be(frame, offset + 3);
            if (frame[offset] != index + 1 || frame[offset + 5] != 0 || frame[offset + 6] != 0 ||
                x is < RazerMin or > ViperV4Maximum || y is < RazerMin or > ViperV4Maximum)
                throw Invalid("Viper V4 Pro 档位编号或 DPI 无效");
            stages[index] = new(x, y);
        }
        if (frame.AsSpan(12 + 7 * count, ViperV4TableLength - 3 - 7 * count).IndexOfAnyExcept((byte)0) >= 0)
            throw Invalid("Viper V4 Pro 报文包含未识别的档位数据");
        return new(profile, active, stages, "viper-v4", RazerMin, ViperV4Maximum, 1,
            note: "切档保留各档的 X/Y。编辑所选档会将该档两轴设为输入值。");
    }

    private static byte[] BuildRazerViperV4Write(DpiSnapshot target) =>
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
        }, NextViperV4Transaction(), (byte)(3 + target.Stages.Count * 7));
}
