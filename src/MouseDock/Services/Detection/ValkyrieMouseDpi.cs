using System;
using System.Buffers.Binary;
using System.IO;
using static MouseDock.Services.Detection.ValkyrieMouseProtocol;

namespace MouseDock.Services.Detection;

internal static class ValkyrieMouseDpi
{
    private const int PageSize = 10;
    private const int PageCount = 6;
    private const int MaxStages = 8;
    private const int DpiOffset = 11;
    private const int ColorOffset = 27;
    private const int ExtendedThreshold = 30000;

    internal static DpiSnapshot Read(DpiProfile profile, IDpiLink link)
    {
        var device = Find(profile.Vid, profile.Pid) ?? throw new InvalidDataException("瓦尔基里型号尚未确认");
        ConfirmReceiver(device, link);
        var data = new byte[PageSize * PageCount];
        for (int page = 0; page < PageCount; page++)
        {
            var query = PageRequest(page);
            var reply = Exchange(link, query, frame => IsReply(frame, query[4], query[6]));
            reply.AsSpan(6, PageSize).CopyTo(data.AsSpan(page * PageSize));
        }
        ConfirmReceiver(device, link);
        int count = data[2] & 0x0F;
        int active = (data[2] >> 4) - 1;
        if (count is < 1 or > MaxStages || active < 0 || active >= count)
            throw new InvalidDataException("瓦尔基里 DPI 档位数量或当前档位无效");

        bool extended = device.HighDpi && data[0] == 2;
        int maximum = extended ? 42000 : 26000;
        var stages = new DpiStage[count];
        for (int i = 0; i < count; i++)
        {
            int code = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(DpiOffset + i * 2));
            bool absolute = extended && code > ExtendedThreshold;
            int value = absolute ? code : (code + 1) * 50;
            int limit = absolute ? maximum : Math.Min(maximum, ExtendedThreshold);
            if (value > limit)
                throw new InvalidDataException("瓦尔基里 DPI 档位值超出已核对的编码范围");
            stages[i] = new(value, value);
        }
        return new(profile, active, stages, data[0].ToString("X2") + Convert.ToHexString(data.AsSpan(ColorOffset, count * 3)),
            50, maximum, 50, note: "保存 DPI 会同时启用所选档位。");
    }

    internal static byte[] BuildWrite(DpiSnapshot target)
    {
        byte[] settings = Frame(6, 0x50, 0x3A, 0);
        settings[7] = (byte)(((target.Active + 1) << 4) | target.Stages.Count);
        int dpi = target.Current.X;
        int code = dpi > ExtendedThreshold ? dpi : dpi / 50 - 1;
        BinaryPrimitives.WriteUInt16LittleEndian(settings.AsSpan(8), checked((ushort)code));
        // 档位值与 RGB 共用写入帧。沿用刚读出的颜色，避免设置 DPI 时覆盖灯色。
        Convert.FromHexString(target.Context).AsSpan(1 + target.Active * 3, 3).CopyTo(settings.AsSpan(10));
        Sign(settings);
        return settings;
    }

    internal static bool AllowedFeature(byte[] frame)
    {
        if (!ValidRequest(frame)) return false;
        if (frame.AsSpan().SequenceEqual(IdentityRequest())) return true;
        if (frame[4] is >= 0x0A and <= 0x0F && frame.AsSpan().SequenceEqual(PageRequest(frame[4] - 0x0A)))
            return true;
        int count = frame[7] & 0x0F;
        int index = frame[7] >> 4;
        int code = BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(8));
        return frame[3] == 6 && frame[4] == 0x50 && frame[5] == 0x3A && frame[6] == 0 &&
            count is >= 1 and <= MaxStages && index >= 1 && index <= count &&
            (code <= 599 || code is > ExtendedThreshold and <= 42000) &&
            !frame.AsSpan(13).ContainsAnyExcept((byte)0);
    }
}
