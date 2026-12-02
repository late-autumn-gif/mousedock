using System;
using System.IO;
using System.Linq;

namespace MouseDock.Services.Detection;

internal static partial class DpiProtocol
{
    // 官方 1.0.0.5 按身份报告 payload[10] 选择传感器曲线。高 DPI 区有不可表示的值。
    private static int DecodeVkDpi(byte sensor, int raw) => sensor switch
    {
        0x11 when raw > 220 => (raw - 208) * 1000,
        0x11 when raw >= 200 => (raw - 100) * 100,
        0x05 when raw >= 129 => (raw - 64) * 100,
        0x05 or 0x11 => raw * 50,
        _ => throw Invalid("此 M220 传感器尚未适配 DPI")
    };

    private static int EncodeVkDpi(byte sensor, int dpi)
    {
        int raw = sensor switch
        {
            0x11 when dpi >= 13000 => 221 + (dpi - 13000) / 1000,
            0x11 when dpi > 10000 => 200 + (dpi - 10000) / 100,
            0x05 when dpi > 6400 => 128 + (dpi - 6400) / 100,
            _ => dpi / 50
        };
        if (DecodeVkDpi(sensor, raw) != dpi)
            throw new ArgumentException("此 DPI 数值在当前传感器的步进范围内无法精确表示");
        return raw;
    }

    private static byte[] QueryVk(IDpiLink link, byte command, byte length)
    {
        Drain(link);
        var packet = new byte[33];
        packet[1] = command;
        Send(link, packet);
        long until = link.Now + 1500;
        while (link.Now < until)
        {
            var response = link.Read((int)Math.Min(100, until - link.Now));
            if (response is not { Length: 33 } || response[0] != 0 || response[1] != command ||
                response[2] != 0 || response[3] != 1 || response[4] != length) continue;
            if ((response[5..32].Sum(x => (int)x) & 255) != response[32]) continue;
            return response;
        }
        throw new TimeoutException("未收到有效的 VK M3 Lite 响应，请唤醒鼠标后重新读取");
    }

    private static byte[] ReadVkIdentity(DpiProfile profile, IDpiLink link)
    {
        var frame = QueryVk(link, 0x10, 11);
        if (!VendorProtocol.TryScopedInphicFrame(frame, false, out var identity, profile.Vid, profile.Pid) ||
            identity.Identity != "M220") throw Invalid("接收器未返回在线的 VK M3 Lite 身份");
        if (frame[11] is not (0x11 or 0x05)) throw Invalid("此 M220 传感器尚未适配 DPI");
        return frame[9..13];
    }

    private static DpiSnapshot ReadVkDpi(DpiProfile profile, IDpiLink link)
    {
        var identity = ReadVkIdentity(profile, link);
        var data = QueryVk(link, 0x13, 0x19);
        int count = data[5] & 15, active = data[5] >> 4;
        if (count is < 1 or > 6 || active >= count) throw Invalid("M220 的档位数或当前档位无效");
        byte sensor = identity[2];
        int max = sensor == 0x11 ? 24000 : 12000;
        var stages = new DpiStage[count];
        for (int i = 0; i < count; i++)
        {
            int offset = 6 + 4 * i;
            int x = DecodeVkDpi(sensor, Le(data, offset)), y = DecodeVkDpi(sensor, Le(data, offset + 2));
            if (x < 50 || x > max || y < 50 || y > max) throw Invalid("M220 档位超出传感器范围");
            stages[i] = new(x, y);
        }
        if (!ReadVkIdentity(profile, link).SequenceEqual(identity)) throw Invalid("读取期间鼠标身份发生变化");
        // 保留未启用槽的原始字节，参与写前比较和写后回读。协议保留位须为零。
        if (data[30] != 0 || data[31] != 0) throw Invalid("未识别的 M220 DPI 页布局");
        var context = Convert.ToHexString(identity) + Convert.ToHexString(data.AsSpan(6 + 4 * count, (6 - count) * 4));
        return new(profile, active, stages, context, 50, max, 50, note: sensor == 0x11
            ? "至 10000 步进 50，10100–12000 步进 100，13000–24000 步进 1000"
            : "至 6400 步进 50，6500–12000 步进 100");
    }

    private static byte[] BuildVkDpi(DpiSnapshot target)
    {
        var context = Convert.FromHexString(target.Context);
        var packet = new byte[33];
        packet[1] = 0x03;
        packet[3] = 1;
        packet[4] = 0x25;
        packet[5] = (byte)((target.Active << 4) | target.Stages.Count);
        for (int i = 0; i < target.Stages.Count; i++)
        {
            Put(packet, 6 + 4 * i, EncodeVkDpi(context[2], target.Stages[i].X));
            Put(packet, 8 + 4 * i, EncodeVkDpi(context[2], target.Stages[i].Y));
        }
        context.AsSpan(4).CopyTo(packet.AsSpan(6 + 4 * target.Stages.Count));
        packet[32] = unchecked((byte)packet[5..32].Sum(x => (int)x));
        return packet;
    }
}
