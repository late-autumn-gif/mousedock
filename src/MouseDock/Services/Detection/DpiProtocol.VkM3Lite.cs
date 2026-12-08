using System;
using System.IO;
using System.Linq;
using static MouseDock.Services.Detection.ValkyrieGet10Protocol;

namespace MouseDock.Services.Detection;

internal static partial class DpiProtocol
{
    private static (int Minimum, int Maximum, int Step, string Note) VkDpiLimits(string model, byte sensor)
    {
        // M2 1.0.0.6 在 0x11 的高区读写公式不一致，只开放可原样回读的区间。
        if (sensor == 0x11)
            return model == M2Name
                ? (50, 11800, 50, "至 10000 步进 50，10100–11800 步进 100")
                : (50, 24000, 50, "至 10000 步进 50，10100–12000 步进 100，13000–24000 步进 1000");
        if (sensor == 0x05)
            return (50, 12000, 50, "至 6400 步进 50，6500–12000 步进 100");
        if (model == VendorProtocol.VkM3LiteName)
            throw Invalid("此 M220 传感器尚未适配 DPI");

        return sensor switch
        {
            0x04 when model == M2Name => (100, 8000, 100, ""),
            0x10 or 0x12 => (100, 4800, 100, ""),
            0x35 => (100, 16000, 100, ""),
            0x19 when model == M3Name => (100, 30000, 100, "至 16000 步进 100，17000–30000 步进 1000"),
            0x95 when model == M3Name => (100, 26000, 100, ""),
            0x96 when model == M3Name => (100, 38000, 100, ""),
            _ => throw Invalid("此瓦尔基里传感器尚未取得可回读的 DPI 编码")
        };
    }

    private static int DecodeVkDpi(string model, byte sensor, int raw) => sensor switch
    {
        0x11 when model == M2Name && raw >= 219 => (raw - 206) * 1000,
        0x11 when raw > 220 => (raw - 208) * 1000,
        0x11 when raw >= 200 => (raw - 100) * 100,
        0x05 when raw >= 129 => (raw - 64) * 100,
        0x05 or 0x11 => raw * 50,
        0x19 when raw >= 160 => (raw - 144) * 1000,
        0x95 or 0x96 => (raw + 1) * 50,
        0x04 or 0x10 or 0x12 or 0x19 or 0x35 => raw * 100,
        _ => throw Invalid("未识别的瓦尔基里 DPI 编码")
    };

    private static int EncodeVkDpi(string model, byte sensor, int dpi)
    {
        int raw = sensor switch
        {
            0x11 when dpi >= 13000 => 221 + (dpi - 13000) / 1000,
            0x11 when dpi > 10000 => 200 + (dpi - 10000) / 100,
            0x05 when dpi > 6400 => 128 + (dpi - 6400) / 100,
            0x05 or 0x11 => dpi / 50,
            0x19 when dpi > 16000 => 160 + (dpi - 16000) / 1000,
            0x95 or 0x96 => dpi / 50 - 1,
            _ => dpi / 100
        };
        if (raw < 0 || DecodeVkDpi(model, sensor, raw) != dpi)
            throw new ArgumentException("此 DPI 数值在当前传感器的步进范围内无法精确表示");
        return raw;
    }

    private static byte[] QueryVk(IDpiLink link, byte command, byte length)
    {
        Drain(link);
        var packet = new byte[ReportLength];
        packet[1] = command;
        Send(link, packet);
        long until = link.Now + 1500;
        while (link.Now < until)
        {
            var response = link.Read((int)Math.Min(100, until - link.Now));
            if (response is not { Length: ReportLength } || response[0] != 0 || response[1] != command ||
                response[2] != 0 || response[3] != 1 || response[4] != length) continue;
            if (ValkyrieGet10Protocol.Checksum(response.AsSpan(1)) == response[32]) return response;
        }
        throw new TimeoutException("未收到有效的瓦尔基里 DPI 应答，请唤醒鼠标后重新读取");
    }

    private static (string Model, byte[] Metadata) ReadVkIdentity(DpiProfile profile, IDpiLink link)
    {
        var frame = QueryVk(link, 0x10, 0x0B);
        if (!TryDecode(frame, profile.Vid, profile.Pid, out var reading))
            throw Invalid("接口未返回已核对的瓦尔基里型号与在线状态");
        return (reading.Model, frame[9..13]);
    }

    private static DpiSnapshot ReadVkDpi(DpiProfile profile, IDpiLink link)
    {
        var identity = ReadVkIdentity(profile, link);
        byte sensor = identity.Metadata[2];
        var limits = VkDpiLimits(identity.Model, sensor);
        var data = QueryVk(link, 0x13, 0x19);
        int count = data[5] & 15, active = data[5] >> 4;
        if (count is < 1 or > 6 || active >= count) throw Invalid("瓦尔基里 DPI 档位数或当前档位无效");

        var stages = new DpiStage[count];
        for (int i = 0; i < count; i++)
        {
            int offset = 6 + 4 * i;
            int x = DecodeVkDpi(identity.Model, sensor, Le(data, offset));
            int y = DecodeVkDpi(identity.Model, sensor, Le(data, offset + 2));
            if (x < limits.Minimum || x > limits.Maximum || y < limits.Minimum || y > limits.Maximum)
                throw Invalid("瓦尔基里 DPI 档位超出可回读的传感器范围");
            stages[i] = new(x, y);
        }

        var after = ReadVkIdentity(profile, link);
        if (after.Model != identity.Model || !after.Metadata.SequenceEqual(identity.Metadata))
            throw Invalid("读取期间鼠标身份或传感器发生变化");
        if (data[30] != 0 || data[31] != 0) throw Invalid("未识别的瓦尔基里 DPI 页布局");

        var context = Convert.ToHexString(identity.Metadata) + Convert.ToHexString(data.AsSpan(6 + 4 * count, (6 - count) * 4));
        return new(profile with { Model = identity.Model }, active, stages, context,
            limits.Minimum, limits.Maximum, limits.Step, note: limits.Note);
    }

    private static byte[] BuildVkDpi(DpiSnapshot target)
    {
        var context = Convert.FromHexString(target.Context);
        var packet = new byte[ReportLength];
        packet[1] = 0x03;
        packet[3] = 1;
        packet[4] = 0x25;
        packet[5] = (byte)((target.Active << 4) | target.Stages.Count);
        for (int i = 0; i < target.Stages.Count; i++)
        {
            Put(packet, 6 + 4 * i, EncodeVkDpi(target.Model, context[2], target.Stages[i].X));
            Put(packet, 8 + 4 * i, EncodeVkDpi(target.Model, context[2], target.Stages[i].Y));
        }
        context.AsSpan(4).CopyTo(packet.AsSpan(6 + 4 * target.Stages.Count));
        packet[32] = ValkyrieGet10Protocol.Checksum(packet.AsSpan(1));
        return packet;
    }

    internal static bool IsVkDpiCommand(byte[] packet)
    {
        if (packet is not { Length: ReportLength } || packet[0] != 0) return false;
        if (packet[1] is 0x10 or 0x13) return !packet.AsSpan(2).ContainsAnyExcept((byte)0);
        int count = packet[5] & 15;
        return packet[1] == 0x03 && packet[2] == 0 && packet[3] == 1 && packet[4] == 0x25 &&
            count is >= 1 and <= 6 && packet[5] >> 4 < count && packet[30] == 0 && packet[31] == 0 &&
            packet[32] == ValkyrieGet10Protocol.Checksum(packet.AsSpan(1));
    }
}
