using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using static MouseDock.Services.Detection.ValkyrieRongyuanProtocol;

namespace MouseDock.Services.Detection;

internal static class ValkyrieRongyuanDpi
{
    private const int MaxStages = 6;
    private const int X = 8;
    private const int Y = 24;
    private const int Colors = 40;

    internal static DpiSnapshot Read(DpiProfile profile, IDpiLink link)
    {
        var device = Find(profile.Vid, profile.Pid) ?? throw new InvalidDataException("瓦尔基里型号未知");
        return ReadConfirmed(device, link, Confirm(device, link), long.MaxValue);
    }

    internal static DpiSnapshot ReadConfirmed(Profile device, ReferenceBatteryProtocol.ILink link, uint id, long deadline)
    {
        var profile = device.Dpi;
        byte bank = ReadBank(device, link, deadline);
        byte[] table = Query(device, link, ReadDpiCommand, bank, deadline);
        if (ReadBank(device, link, deadline) != bank ||
            DecodeIdentity(Query(device, link, IdentityCommand, deadline: deadline)) != id)
            throw new InvalidDataException("读取期间鼠标身份或 DPI 配置已变化");

        int active = table[2], count = table[3];
        var model = device.Model;
        if (count is < 1 or > MaxStages || active >= count)
            throw new InvalidDataException("设备未报告有效的 DPI 档位数量或当前档位");
        var stages = new DpiStage[count];
        for (int i = 0; i < count; i++)
        {
            int x = BinaryPrimitives.ReadUInt16LittleEndian(table.AsSpan(X + 2 * i));
            int y = BinaryPrimitives.ReadUInt16LittleEndian(table.AsSpan(Y + 2 * i));
            if (x < model.Step || x > model.Maximum || y < model.Step || y > model.Maximum)
                throw new InvalidDataException("设备 DPI 档位超出型号范围");
            stages[i] = new(x, y);
        }

        // 保存原始非活动槽和所有颜色字节；读前写后的比较也覆盖这部分。
        Array.Clear(table, X, 2 * count);
        Array.Clear(table, Y, 2 * count);
        var context = new byte[61];
        context[0] = bank;
        BinaryPrimitives.WriteUInt32LittleEndian(context.AsSpan(1), id);
        table.AsSpan(X).CopyTo(context.AsSpan(5));
        bool writable = table.AsSpan(Colors, count * 3).ContainsAnyExcept((byte)0);
        return new DpiSnapshot(profile, active, stages, Convert.ToHexString(context), model.Step, model.Maximum, model.Step,
            writable, writable ? "" : "设备返回的档位灯色全为零，原厂协议拒绝保存该配置。")
        {
            CardState = new(bank, (byte)active, (byte)count, stages[active].X != stages[active].Y,
                stages.Select(s => s.X).ToArray(), MouseDpiProtocol.ValkyrieRongyuan, model.Name,
                Writable: false, CurrentY: stages[active].Y)
        };
    }

    private static byte ReadBank(Profile profile, ReferenceBatteryProtocol.ILink link, long deadline)
    {
        byte bank = Query(profile, link, ProfileCommand, deadline: deadline)[8];
        if (bank >= 8) throw new InvalidDataException("设备报告的 DPI 配置编号无效");
        return bank;
    }

    internal static byte[] BuildWrite(DpiSnapshot target)
    {
        byte[] context = Convert.FromHexString(target.Context);
        byte[] frame = Frame(WriteDpiCommand, context[0]);
        frame[3] = (byte)target.Active;
        frame[4] = (byte)target.Stages.Count;
        context.AsSpan(5).CopyTo(frame.AsSpan(1 + X));
        for (int i = 0; i < target.Stages.Count; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(1 + X + 2 * i), (ushort)target.Stages[i].X);
            BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(1 + Y + 2 * i), (ushort)target.Stages[i].Y);
        }
        Sign(frame);
        return frame;
    }

    internal static bool IsWriteFrame(Profile profile, byte[] frame)
    {
        int count = frame[4];
        if (frame[2] >= 8 || count is < 1 or > MaxStages || frame[3] >= count ||
            frame.AsSpan(5, 3).ContainsAnyExcept((byte)0) ||
            !frame.AsSpan(Colors + 1, count * 3).ContainsAnyExcept((byte)0)) return false;
        for (int i = 0; i < count; i++)
        {
            int x = BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(1 + X + 2 * i));
            int y = BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(1 + Y + 2 * i));
            if (x < profile.Model.Step || x > profile.Model.Maximum ||
                y < profile.Model.Step || y > profile.Model.Maximum) return false;
        }
        return true;
    }
}
