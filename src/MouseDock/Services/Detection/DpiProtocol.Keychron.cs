using System;

namespace MouseDock.Services.Detection;

internal static partial class DpiProtocol
{
    private const int KeychronM5Min = 100, KeychronM5Max = 30000;

    private static DpiSnapshot ReadKeychronM5Dpi(DpiProfile profile, IDpiLink link)
    {
        byte[] identity = KeychronQuery(link, 0xB5, 0xB6, 0x02);
        int version = Le(identity, 2);
        if (Le(identity, 4) != profile.Vid || Le(identity, 6) != profile.Pid ||
            version == 0 || (identity[10] & 7) != 0)
            throw Invalid("Keychron 回包未确认有线鼠标身份");

        byte[] basic = KeychronQuery(link, 0xB3, 0xB4, 0x06);
        // Launcher 以固件版本决定独立轴能力位的来源，USB 档位固定取连接索引 0。
        bool separate = ((version >= 6 ? identity[14] : basic[61]) & 1) != 0;
        var stage = separate
            ? DecodeKeychronM5Separate(KeychronQuery(link, 0xB3, 0xB4, 0x49), version >= 6 ? 8 : 5)
            : DecodeKeychronM5Basic(basic);
        return new(profile, 0, [stage], "current-only", KeychronM5Min, KeychronM5Max, 1, false,
            "设备提供的当前 DPI，只读");
    }

    private static DpiStage DecodeKeychronM5Basic(byte[] frame)
    {
        int count = frame[17], active = frame[3] & 15;
        if (count is < 1 or > 5 || active >= count)
            throw Invalid("Keychron 基础 DPI 档位无效");
        int value = KeychronM5DpiValue(frame, 6 + 2 * active);
        return new(value, value);
    }

    private static DpiStage DecodeKeychronM5Separate(byte[] frame, int maxCount)
    {
        int count = frame[5], x = frame[2] & 15, y = frame[2] >> 4;
        if (count < 1 || count > maxCount || x >= count || y >= count)
            throw Invalid("Keychron 独立轴 DPI 档位无效");
        return new(KeychronM5DpiValue(frame, 6 + 2 * x), KeychronM5DpiValue(frame, 22 + 2 * y));
    }

    private static int KeychronM5DpiValue(byte[] frame, int offset)
    {
        int value = Le(frame, offset);
        return value is >= KeychronM5Min and <= KeychronM5Max ? value : throw Invalid("Keychron DPI 数值越界");
    }

    private static byte[] KeychronQuery(IDpiLink link, byte outputId, byte inputId, byte command)
    {
        Drain(link);
        // B5 使用独立的短报告长度。B3 仍使用完整的 64 字节报告。
        var request = new byte[outputId == 0xB5 ? 21 : 64];
        request[0] = outputId;
        request[1] = command;
        Send(link, request);
        long deadline = link.Now + 650;
        for (int i = 0; i < 16 && link.Now < deadline; i++)
        {
            byte[] frame = link.Read((int)Math.Min(50, deadline - link.Now));
            // B6 总长 21 字节（含 ID），Windows ReadFile 可填充至集合最大报告长度。
            if (frame != null && (frame.Length == 64 || inputId == 0xB6 && frame.Length == 21) &&
                frame[0] == inputId && frame[1] == command) return frame;
        }
        throw new TimeoutException("Keychron DPI 查询未收到对应回复");
    }
}
