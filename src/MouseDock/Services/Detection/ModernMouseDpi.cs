using System;
using System.Buffers.Binary;
using System.Linq;

namespace MouseDock.Services.Detection;

internal static class ModernMouseDpi
{
    internal const int A7CustomMax = 42000;

    internal static byte[] BuildRequest(ushort command, ReadOnlySpan<byte> data)
    {
        var frame = new byte[64];
        frame[0] = 0x4D;
        frame[1] = 1;
        frame[2] = 1;
        frame[3] = (byte)data.Length;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4), command);
        data.CopyTo(frame.AsSpan(8));
        frame[8 + data.Length] = Checksum(frame.AsSpan(2, 6 + data.Length));
        return frame;
    }

    private static byte Checksum(ReadOnlySpan<byte> bytes)
    {
        byte sum = 0;
        foreach (byte value in bytes) sum ^= value;
        return sum;
    }

    internal static bool TryPayload(byte[] frame, ushort command, int minimum, out ReadOnlySpan<byte> payload)
    {
        payload = default;
        if (frame?.Length != 64 || frame[0] != 0x4D || frame[1] != 1 || frame[2] != 1 ||
            frame[3] < minimum || frame[3] > 55 || BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(4)) != command ||
            frame[6] != 0 || frame[7] != 0 || frame[8 + frame[3]] != Checksum(frame.AsSpan(2, 6 + frame[3])))
            return false;
        payload = frame.AsSpan(8, frame[3]);
        return true;
    }

    internal static MouseDpiState ParseSettings(byte[] frame, byte profile)
    {
        if (!TryPayload(frame, 3, 17, out var data) || profile > 2 || data[0] != profile || data[1] != 0 ||
            data[2] is < 1 or > 6 || data[3] >= data[2] || data[4] > 1) return null;
        var values = new int[6];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = BinaryPrimitives.ReadUInt16LittleEndian(data[(5 + i * 2)..]);
            if (i < data[2] && values[i] is < 200 or > 50000) return null;
        }
        return new(profile, data[3], data[2], data[4] == 1, values);
    }

    internal static byte[] BuildSelection(MouseDpiState state, int index)
    {
        if (state.SeparateAxes || index < 0 || index >= state.Count) return null;
        Span<byte> data = stackalloc byte[17];
        data[0] = state.Profile;
        data[1] = data[2] = 0;
        data[3] = state.Count;
        data[4] = (byte)index;
        for (int i = 0; i < state.Values.Length; i++)
            BinaryPrimitives.WriteUInt16LittleEndian(data[(5 + i * 2)..], (ushort)state.Values[i]);
        return BuildRequest(0x0103, data);
    }

    private static int Drain(ReferenceBatteryProtocol.ILink link, long deadline)
    {
        int drain = 0;
        while (link.Now < deadline && drain < 24 && link.Read(1) is { Length: > 0 }) drain++;
        return drain;
    }

    // 电量身份握手后复用同一句柄：排空量由调用方传入，避免把身份回包遗留的输入误判为 DPI 响应。
    private static byte[] Transact(ReferenceBatteryProtocol.ILink link, ushort command, byte[] request, int minimum,
        long deadline, BatteryReplay.Trace evidence = null)
    {
        evidence?.Add($"dpi-request-{command:X4}", true, raw: request, keep: true);
        if (link.Now >= deadline || !link.Write(request, 200)) return null;
        long end = Math.Min(deadline, link.Now + 350);
        while (link.Now < end)
        {
            var reply = link.Read((int)Math.Max(1, end - link.Now));
            if (reply == null) return null;
            evidence?.Add($"dpi-response-{command:X4}", true, raw: reply, keep: true);
            if (!reply.AsSpan().SequenceEqual(request) && TryPayload(reply, command, minimum, out _)) return reply;
        }
        return null;
    }

    internal static ushort CommandOf(byte[] frame) =>
        frame is { Length: 64 } ? BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(4)) : (ushort)0;

    internal static int RemainingDrain(int drained) => Math.Max(0, 24 - drained);

    internal static MouseDpiState ReadTable(ReferenceBatteryProtocol.ILink link, long deadline, int maxDpi,
        string identity = null, BatteryReplay.Trace evidence = null, int drained = 0)
    {
        MouseDpiState Read()
        {
            var performance = Transact(link, 2, BuildRequest(2, []), 9, deadline, evidence);
            if (!TryPayload(performance, 2, 9, out var settings) || settings[0] > 2) return null;
            byte profile = settings[0];
            var table = ParseSettings(Transact(link, 3, BuildRequest(3, [profile, 0]), 17, deadline, evidence), profile);
            if (table == null || table.Values.Take(table.Count).Any(value => value > maxDpi)) return null;
            return table with { Identity = identity };
        }
        if (drained >= 24) return null;
        return Read();
    }

    // 仅读取：先发 0900 身份握手，取得与电量扫描相同的型号证据后，在同一句柄上读取 4D 档位表。
    // 这里不发 0103 写入，切档单独走 ReadSettings 的 MouseDpiChange 校验路径。
    internal static MouseDpiState ReadCurrent(ReferenceBatteryProtocol.ILink link, string product, byte? expectedLink,
        int maxDpi, string identity, BatteryReplay.Trace evidence = null)
    {
        long start = link.Now;
        int drained = 0;
        var reading = VendorProtocol.ReadModernMouseExchange(link, product, expectedLink, evidence, count => drained = count);
        if (reading.Level < 0 || drained >= 24) return null;
        return ReadTable(link, start + 4700, maxDpi, identity, evidence, drained);
    }

    internal static MouseDpiState ReadSettings(ReferenceBatteryProtocol.ILink link, MouseDpiChange change, BatteryReplay.Trace evidence = null,
        int maxDpi = 50000, string identity = null, int? desiredDpi = null)
    {
        long deadline = link.Now + 1700;
        if (Drain(link, deadline) == 24) return null;
        MouseDpiState Read() => ReadTable(link, deadline, maxDpi, identity, evidence);
        byte[] Exchange(ushort command, byte[] request, int minimum) =>
            Transact(link, command, request, minimum, deadline, evidence);

        var before = Read();
        if (change == null) return before;
        if (before == null || change.Expected is not { Protocol: MouseDpiProtocol.Mhub, Writable: true } ||
            !string.Equals(change.Expected.Identity, before.Identity, StringComparison.OrdinalIgnoreCase) ||
            before.Profile != change.Expected.Profile || before.Count != change.Expected.Count ||
            before.SeparateAxes || !before.Values.SequenceEqual(change.Expected.Values)) return null;
        if (before.Index != change.Expected.Index) return null;
        // M HUB setDpiInfo 发送完整六槽。只替换当前档位并保留关闭的槽，不修改快照。
        var target = before;
        if (desiredDpi is int value)
        {
            if (!string.Equals(identity, VendorProtocol.A7V3ProProduct, StringComparison.OrdinalIgnoreCase) ||
                before.Index != change.Index || value is < 200 or > A7CustomMax || value > maxDpi ||
                before.Values.Take(before.Count).Any(v => v > A7CustomMax)) return null;
            if (before.Values[before.Index] == value) return before;
            int[] values = (int[])before.Values.Clone();
            values[before.Index] = value;
            target = before with { Values = values };
        }
        else if (before.Index == change.Index) return before;
        var request = BuildSelection(target, change.Index);
        if (request == null) return null;

        Exchange(0x0103, request, 0);
        var after = Read();
        return after != null && after.Profile == before.Profile && after.Index == change.Index &&
            !after.SeparateAxes && after.Count == before.Count && after.Values.SequenceEqual(target.Values) ? after : null;
    }
}
