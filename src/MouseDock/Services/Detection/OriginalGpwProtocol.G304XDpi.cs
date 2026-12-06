using System;
using System.IO;

namespace MouseDock.Services.Detection;

internal static partial class OriginalGpwProtocol
{
    internal static bool IsG304XDpiName(string name) => (name ?? "").Trim().ToUpperInvariant() is
        "G304X" or "G305X" or "G304 X" or "G305 X" or
        "G304 X LIGHTSPEED" or "G305 X LIGHTSPEED" or "G305 X SUPERLIGHT" or
        "G304 X LIGHTSPEED GAMING MOUSE" or "G305 X LIGHTSPEED GAMING MOUSE" or
        "LOGITECH G304 X LIGHTSPEED" or "LOGITECH G305 X LIGHTSPEED";

    internal static DpiSnapshot ReadG304XDpi(DpiProfile profile, IDpiLink link) =>
        new Reader(link, false, null).ReadG304XSettings(profile);

    private sealed partial class Reader
    {
        internal DpiSnapshot ReadG304XSettings(DpiProfile profile)
        {
            const byte slot = 1;
            const int maximum = 25000;
            byte infoFeature = Feature(slot, 0x0003);
            byte[] Identity()
            {
                var frame = infoFeature == 0 ? null : Call(slot, infoFeature, 0);
                // DEVICE_FW_VERSION 的型号列表按 BT、BLE、无线接收器、有线的顺序排列。
                if (frame is not { Length: 20 } || (frame[10] & 0xF4) != 4 ||
                    frame.AsSpan(5, 4).IndexOfAnyExcept((byte)0) < 0 ||
                    frame.AsSpan(5, 4).IndexOfAnyExcept((byte)0xFF) < 0)
                    throw new InvalidDataException("C547 未返回可核对的无线鼠标身份");
                int offset = 11 + ((frame[10] & 1) != 0 ? 2 : 0) + ((frame[10] & 2) != 0 ? 2 : 0);
                if (frame[offset] != 0x40 || frame[offset + 1] != 0xBC)
                    throw new InvalidDataException("配对鼠标的无线型号不是 40BC");
                return frame[5..9];
            }

            var identity = Identity();
            byte feature = Feature(slot, 0x2202);
            if (feature == 0 || Call(slot, feature, 0)?[4] != 1)
                throw new InvalidDataException("鼠标未声明单传感器扩展 DPI");
            var capabilities = Call(slot, feature, 1, 0);
            var current = capabilities is { Length: 20 } && capabilities[4] == 0 ? Call(slot, feature, 5, 0) : null;
            if (current is not { Length: 20 } || current[4] != 0)
                throw new InvalidDataException("G304 X／G305 X 当前 DPI 回复无效");
            int x = (current[5] << 8) | current[6];
            int y = (capabilities[6] & 1) == 0 ? x : (current[9] << 8) | current[10];
            if (x is < 1 or > maximum || y is < 1 or > maximum)
                throw new InvalidDataException("设备未返回有效的当前 X/Y DPI");
            if (!Identity().AsSpan().SequenceEqual(identity))
                throw new InvalidDataException("读 DPI 期间接收器的配对鼠标发生变化");
            return new(profile, 0, [new(x, y)], "current-only", 1, maximum, 1, false,
                "设备提供的当前 X/Y DPI，只读");
        }
    }
}
