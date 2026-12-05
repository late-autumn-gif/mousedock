using System;
using System.Linq;

namespace MouseDock.Services.Detection;

internal static partial class DpiProtocol
{
    private static byte[] QuerySc580(IDpiLink link, byte[] request, byte payloadLength)
    {
        // 部分接收器先回上一条命令，只重试查询。设置帧由 Apply 单独发送一次。
        for (int attempt = 0; attempt < 2; attempt++)
        {
            Drain(link);
            Send(link, request);
            long deadline = link.Now + 450;
            while (link.Now < deadline)
            {
                var frame = link.Read((int)Math.Min(75, deadline - link.Now));
                if (frame is not { Length: 33 } || frame[0] != 0 ||
                    frame[1] != request[1] || frame[3] != 1) continue;
                if (frame[2] == 2) throw Invalid("鼠标未在线，请唤醒后重新读取");
                if (frame[2] == 0 && frame[4] == payloadLength &&
                    frame[32] == AulaSc580Dpi.PayloadSum(frame)) return frame;
            }
        }
        throw new TimeoutException("未收到有效的 SC580 回复，请唤醒鼠标后重新读取");
    }

    private static byte[] ReadSc580Identity(IDpiLink link)
    {
        var frame = QuerySc580(link, AulaBatteryProtocol.IdentifyRequest(), 11);
        if (!frame.AsSpan(5, 4).SequenceEqual("M137"u8) || frame[13] > 2 ||
            frame[14] > 100 || frame[15] != 1)
            throw Invalid("接收器未返回在线的 SC580 系列身份");
        return frame[5..13];
    }

    private static DpiSnapshot ReadSc580Dpi(DpiProfile profile, IDpiLink link)
    {
        var identity = ReadSc580Identity(link);
        var page = QuerySc580(link, AulaSc580Dpi.Request(), 25);
        int active = page[5] >> 4;
        int count = page[5] & 0x0F;
        if (count is < 1 or > 6 || active >= count) throw Invalid("SC580 的档位数或当前档位无效");

        // 历史实机样本为连续单字节档位。尾部有其他数据时无法还原完整设置页。
        if (page.AsSpan(6 + count, 26 - count).IndexOfAnyExcept((byte)0) >= 0 ||
            page.AsSpan(6, count).ContainsAnyExceptInRange((byte)1, (byte)220))
            throw Invalid("SC580 返回了未支持的 DPI 档位布局");
        var stages = page[6..(6 + count)].Select(code =>
        {
            int dpi = AulaSc580Dpi.Decode(code);
            return new DpiStage(dpi, dpi);
        });
        if (!ReadSc580Identity(link).SequenceEqual(identity)) throw Invalid("读取期间鼠标身份发生变化");

        // 3315 的完整档位范围超过单字节编码，当前仅批准 3311 的写入。
        bool writable = identity[6] == 0x11;
        string note = writable ? "50–10000 DPI 步进 50，10100–12000 DPI 步进 100" :
            "当前传感器只支持读取已知范围的 DPI 档位";
        return new(profile, active, stages, Convert.ToHexString(identity), 50, AulaSc580Dpi.Maximum, 50, writable, note);
    }
}
