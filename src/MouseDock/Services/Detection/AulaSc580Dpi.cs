using System;

namespace MouseDock.Services.Detection;

internal static class AulaSc580Dpi
{
    internal const string Model = "狼蛛 SC580";
    internal const int Maximum = 12000;

    internal static int Decode(int code) => code <= 200 ? code * 50 : 10000 + (code - 200) * 100;

    internal static int Encode(int dpi)
    {
        int code = dpi <= 10000 ? dpi / 50 : 200 + (dpi - 10000) / 100;
        if (dpi is < 50 or > Maximum || Decode(code) != dpi)
            throw new ArgumentException("SC580 在 10000 DPI 以上以 100 DPI 为步进");
        return code;
    }

    internal static byte PayloadSum(ReadOnlySpan<byte> frame)
    {
        int sum = 0;
        foreach (byte value in frame[5..32]) sum += value;
        return unchecked((byte)sum);
    }

    internal static byte[] BuildWrite(DpiSnapshot target)
    {
        var report = new byte[33];
        report[1] = 0x03;
        report[3] = 1;
        report[4] = 27;
        report[6] = (byte)((target.Active << 4) | target.Stages.Count);
        // 官方配置关闭独立轴。写页按六组小端 X/Y 槽排列，Y 为零。
        for (int i = 0; i < target.Stages.Count; i++)
            report[7 + 4 * i] = (byte)Encode(target.Stages[i].X);
        report[32] = PayloadSum(report);
        return report;
    }

    internal static byte[] Request()
    {
        var report = new byte[33];
        report[1] = 0x13;
        report[3] = 1;
        return report;
    }

    internal static MouseDpiState Read(ReferenceBatteryProtocol.ILink link, ReferenceBatteryProtocol.Reading identity)
    {
        if (identity.Level < 0 || identity.Identity != "M137") return null;
        byte[] Exchange(byte[] request, Func<byte[], bool> match)
        {
            for (int i = 0; i < 32; i++)
            {
                if (link.Read(1) is { Length: > 0 }) continue;
                if (!link.Write(request, 150)) return null;
                long deadline = link.Now + 400;
                while (link.Now < deadline)
                {
                    var frame = link.Read((int)Math.Min(75, deadline - link.Now));
                    if (frame is { Length: 33 } && frame[0] == 0 && match(frame)) return frame;
                }
                break;
            }
            return null;
        }

        var response = Exchange(Request(), frame => frame[1] == 0x13 && frame[2] == 0 && frame[3] == 1 && frame[4] == 25);
        if (response == null) return null;
        byte count = (byte)(response[5] & 0x0F), index = (byte)(response[5] >> 4);
        if (count is < 1 or > 6 || index >= count) return null;
        var values = new int[count];
        for (int i = 0; i < count; i++)
        {
            int code = response[6 + i];
            // Both official M137 sensor tables share this range. Higher codes
            // require a separately confirmed sensor variant.
            if (code is < 1 or > 220) return null;
            values[i] = Decode(code);
        }
        var confirmed = Exchange(AulaBatteryProtocol.IdentifyRequest(), frame =>
            AulaBatteryProtocol.TryDecodeIdentify(frame, out var current) && current.Identity == identity.Identity && current.Level >= 0);
        return confirmed == null ? null : new(0, index, count, false, values, MouseDpiProtocol.AulaSc580, "M137", Writable: false);
    }
}
