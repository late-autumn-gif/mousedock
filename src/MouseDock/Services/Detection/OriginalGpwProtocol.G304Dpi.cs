using System;
using System.IO;
using System.Security.Cryptography;

namespace MouseDock.Services.Detection;

internal static partial class OriginalGpwProtocol
{
    internal static bool IsG304DpiName(string name) => (name ?? "").Trim().ToUpperInvariant() is
        "G304" or "G305" or "G304 / G305" or "LOGITECH G304" or "LOGITECH G305" or
        "G304 LIGHTSPEED WIRELESS GAMING MOUSE" or "G305 LIGHTSPEED WIRELESS GAMING MOUSE";

    internal static DpiSnapshot ReadG304Dpi(DpiProfile profile, IDpiLink link) =>
        new Reader(link, false, null).ReadG304Settings(profile).State;

    internal static DpiSnapshot ApplyG304Dpi(DpiProfile profile, IDpiLink link,
        DpiSnapshot before, DpiSnapshot target, Action beforeWrite) =>
        new Reader(link, false, null).ApplyG304Settings(profile, before, target, beforeWrite);

    private sealed partial class Reader
    {
        private const byte G304Slot = 1;

        internal (DpiSnapshot State, byte DpiFeature) ReadG304Settings(DpiProfile profile)
        {
            byte idFeature = Feature(G304Slot, 0x0003);
            byte[] Identity()
            {
                var frame = idFeature == 0 ? null : Call(G304Slot, idFeature, 0);
                if (frame is not { Length: 20 } || frame[9] != 0 || frame[10] != 4 ||
                    frame[11] != 0x40 || frame[12] != 0x74 ||
                    frame.AsSpan(5, 4).IndexOfAnyExcept((byte)0) < 0)
                    throw new InvalidDataException("接收器未返回在线的 G304／G305 型号 4074");
                return frame[5..13];
            }

            var identity = Identity();
            byte dpiFeature = Feature(G304Slot, 0x2201);
            if (dpiFeature == 0 || Call(G304Slot, dpiFeature, 0)?[4] != 1)
                throw new InvalidDataException("设备未声明可读取的单传感器 DPI");
            var dpi = Call(G304Slot, dpiFeature, 2);
            int current = dpi == null ? 0 : (dpi[5] << 8) | dpi[6];
            if (dpi == null || dpi[4] != 0 || current is < 200 or > 12000)
                throw new InvalidDataException("G304／G305 当前 DPI 回复无效");

            byte modeFeature = Feature(G304Slot, 0x8100);
            int mode = modeFeature == 0 ? -1 : Call(G304Slot, modeFeature, 2)?[4] ?? -1;
            var list = mode == 2 ? Call(G304Slot, dpiFeature, 1) : null;
            int minimum = 200, maximum = 12000, step = 1;
            bool writable = false;
            if (list is { Length: 20 } && list[4] == 0 && list[11] == 0 && list[12] == 0)
            {
                int low = (list[5] << 8) | list[6];
                int delta = ((list[7] << 8) | list[8]) - 0xE000;
                int high = (list[9] << 8) | list[10];
                if (low >= minimum && high <= maximum && delta > 0 &&
                    low <= current && current <= high && low % delta == 0 && current % delta == 0 && high % delta == 0)
                {
                    minimum = low;
                    maximum = high;
                    step = delta;
                    writable = true;
                }
            }
            if (!Identity().AsSpan().SequenceEqual(identity))
                throw new InvalidDataException("读 DPI 期间接收器的配对鼠标发生变化");
            // 单元标识只用于同一窗口事务校验，不写入报告。
            var token = Convert.ToHexString(SHA256.HashData(identity));
            string context = $"{token}:{dpiFeature}:{mode}:{minimum}:{maximum}:{step}";
            string note = writable ? $"{minimum}–{maximum} DPI，步进 {step}" :
                "已读取当前 DPI。主机模式和设备步进均明确时开放修改";
            return (new(profile, 0, [new(current, current)], context, minimum, maximum, step, writable, note), dpiFeature);
        }

        internal DpiSnapshot ApplyG304Settings(DpiProfile profile, DpiSnapshot before, DpiSnapshot target, Action beforeWrite)
        {
            var fresh = ReadG304Settings(profile);
            if (!before.SameSettings(fresh.State))
                throw new InvalidDataException("G304／G305 状态发生变化，请重新读取");
            if (fresh.State.Current == target.Current) return fresh.State;
            int value = target.Current.X;
            beforeWrite();
            Call(G304Slot, fresh.DpiFeature, 3, 0, (byte)(value >> 8), (byte)value);
            var after = ReadG304Settings(profile).State;
            if (!target.SameSettings(after)) throw new InvalidDataException("G304／G305 写入后回读不一致");
            return after;
        }
    }
}
