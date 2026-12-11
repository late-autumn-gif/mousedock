using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Rfcomm;
using Windows.Networking.Sockets;
using Windows.Storage.Streams;
using Reading = MouseDock.Services.Detection.ReferenceBatteryProtocol.Reading;
using State = MouseDock.Services.Detection.ReferenceBatteryProtocol.State;

namespace MouseDock.Services.Detection;

internal static class SonyMdrBattery
{
    private const byte Start = 0x3E, End = 0x3C, Escape = 0x3D, Ack = 1, Command = 0x0C;
    private const int MaximumFrame = 1024;
    private static readonly Guid[] Services =
        [new("956c7b26-d49a-4ba8-b03f-b17d393cb6e2"), new("96cc203e-5068-46ad-b32d-e316f5e069ba")];

    internal sealed record Model(string Name, bool Earbuds);
    internal static IReadOnlyList<Model> Models { get; } = Array.AsReadOnly(new Model[]
    {
        new("WH-1000XM3", false), new("WH-1000XM4", false), new("WH-1000XM5", false), new("WH-1000XM6", false),
        new("WH-CH720N", false), new("WH-CH520", false), new("WH-XB910N", false), new("ULT WEAR", false),
        new("WH-H910N", false), new("WI-C100", false),
        new("WF-1000XM3", true), new("WF-1000XM4", true), new("WF-1000XM5", true), new("WF-1000XM6", true),
        new("WF-C500", true), new("WF-C510", true), new("WF-C700N", true), new("WF-C710N", true),
        new("LinkBuds S", true), new("LinkBuds Fit", true),
        new("WH-1000XM2", false), new("WH-CH700N", false), new("WH-H800", false), new("WH-H810", false),
        new("WH-H900N", false), new("WH-XB700", false), new("WH-XB900N", false), new("WI-1000X", false),
        new("WI-1000XM2", false), new("WI-C600N", false), new("WI-SP600N", false),
        new("WF-1000X", true), new("WF-SP700N", true), new("WF-SP800N", true), new("LinkBuds", true)
    });

    internal static Model Find(string name)
    {
        name = name?.Trim();
        if (name?.StartsWith("Sony ", StringComparison.OrdinalIgnoreCase) == true) name = name[5..].Trim();
        if (string.Equals(name, "WH-ULT900N", StringComparison.OrdinalIgnoreCase)) name = "ULT WEAR";
        if (string.Equals(name, "WF-LS900N", StringComparison.OrdinalIgnoreCase)) name = "LinkBuds S";
        if (string.Equals(name, "WF-LS910N", StringComparison.OrdinalIgnoreCase)) name = "LinkBuds Fit";
        if (string.Equals(name, "WF-L900", StringComparison.OrdinalIgnoreCase)) name = "LinkBuds";
        foreach (var model in Models)
            if (string.Equals(name, model.Name, StringComparison.OrdinalIgnoreCase)) return model;
        return null;
    }

    internal static bool MayRead(bool recognitionEnabled, bool safeMode, bool paired, bool connected, bool headset,
        int systemLevel, Model model) =>
        recognitionEnabled && !safeMode && paired && connected && headset && systemLevel < 0 && model != null;

    internal static async Task<Reading> ReadAsync(BluetoothDevice device, Model model, CancellationToken scanDeadline)
    {
        foreach (Guid serviceId in Services)
        {
            if (scanDeadline.IsCancellationRequested) break;
            try
            {
                var id = RfcommServiceId.FromUuid(serviceId);
                using var setup = CancellationTokenSource.CreateLinkedTokenSource(scanDeadline);
                setup.CancelAfter(900);
                var result = await device.GetRfcommServicesForIdAsync(id, BluetoothCacheMode.Uncached)
                    .AsTask(setup.Token).ConfigureAwait(false);
                if (result.Error != BluetoothError.Success || result.Services.Count != 1) continue;
                using var service = result.Services[0];
                using var socket = new StreamSocket();
                await socket.ConnectAsync(service.ConnectionHostName, service.ConnectionServiceName,
                    SocketProtectionLevel.BluetoothEncryptionAllowNullAuthentication).AsTask(setup.Token).ConfigureAwait(false);
                using var input = new DataReader(socket.InputStream) { InputStreamOptions = InputStreamOptions.Partial };
                using var output = new DataWriter(socket.OutputStream);
                async Task Send(byte[] frame, CancellationToken stop)
                {
                    output.WriteBytes(frame);
                    if (await output.StoreAsync().AsTask(stop).ConfigureAwait(false) != frame.Length)
                        throw new IOException("Incomplete Sony MDR write");
                }
                async Task<byte[]> Receive(CancellationToken stop)
                {
                    uint size = await input.LoadAsync(128).AsTask(stop).ConfigureAwait(false);
                    if (size == 0) return null;
                    var bytes = new byte[size];
                    input.ReadBytes(bytes);
                    return bytes;
                }
                var reading = await ReadSessionAsync(model, Send, Receive, scanDeadline).ConfigureAwait(false);
                if (reading != null && device.ConnectionStatus == BluetoothConnectionStatus.Connected) return reading;
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or UnauthorizedAccessException or
                System.Runtime.InteropServices.COMException) { }
        }
        return null;
    }

    internal static async Task<Reading> ReadSessionAsync(Model model,
        Func<byte[], CancellationToken, Task> send, Func<CancellationToken, Task<byte[]>> receive,
        CancellationToken scanDeadline)
    {
        var pending = new List<byte>();
        byte sequence = 0;
        async Task<byte[]> Ask(byte request, byte selector, int timeout, Func<byte[], bool> accepts)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(scanDeadline);
            deadline.CancelAfter(timeout);
            try
            {
                deadline.Token.ThrowIfCancellationRequested();
                await send(Encode(Command, sequence, [request, selector]), deadline.Token).ConfigureAwait(false);
                while (true)
                {
                    deadline.Token.ThrowIfCancellationRequested();
                    while (TakeFrame(pending) is { } frame)
                    {
                        if (frame.Type == Ack) { sequence = frame.Sequence; continue; }
                        if (frame.Type != Command) continue;
                        await send(Encode(Ack, (byte)(1 - frame.Sequence), []), deadline.Token).ConfigureAwait(false);
                        if (accepts(frame.Payload)) return frame.Payload;
                    }
                    var bytes = await receive(deadline.Token).ConfigureAwait(false);
                    if (bytes == null || bytes.Length == 0) throw new IOException("Sony MDR stream closed");
                    if (pending.Count + bytes.Length > MaximumFrame) throw new IOException("Sony MDR frame exceeds limit");
                    pending.AddRange(bytes);
                }
            }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested) { return null; }
        }

        // 两代协议会复用命令号。先核对握手应答的长度，再选择这一代的电量命令。
        var info = await Ask(0, 0, 500, p => p is [1, 0, ..] && p.Length is 4 or 8).ConfigureAwait(false);
        if (info == null) return null;
        bool newer = info.Length == 8;
        byte command = newer ? (byte)0x22 : (byte)0x10;
        byte response = (byte)(command + 1);
        byte[] selectors = model.Earbuds ? newer ? [1, 9, 0] : [1, 0] : [0];
        foreach (byte selector in selectors)
        {
            var payload = await Ask(command, selector, 480, p => Decode(model, p, response, selector) != null)
                .ConfigureAwait(false);
            if (payload != null) return Decode(model, payload, response, selector);
        }
        return null;
    }

    internal static Reading Decode(Model model, byte[] payload, byte response, byte selector)
    {
        if (response is not (0x11 or 0x23) || payload is not [var command, var type, ..] ||
            command != response || type != selector) return null;
        if (selector == 0 && payload is [_, _, var level, var status, ..] && level <= 100 && status is 0 or 1 or 3)
            return Battery(model, level, status);
        if (!model.Earbuds || selector is not (1 or 9) ||
            payload is not [_, _, var left, var leftStatus, var right, var rightStatus, ..] ||
            leftStatus is not (0 or 1 or 3) || rightStatus is not (0 or 1 or 3)) return null;
        // 零值和 0xFF 都可能表示该侧未连接，充电盒也不能替代耳机读数。
        bool l = left is > 0 and <= 100, r = right is > 0 and <= 100;
        if (!l && !r || left is > 100 and < 255 || right is > 100 and < 255) return null;
        int minimum = Math.Min(l ? left : 101, r ? right : 101);
        return Battery(model, minimum, l && leftStatus == 1 || r && rightStatus == 1 ? (byte)1 :
            (!l || leftStatus == 3) && (!r || rightStatus == 3) ? (byte)3 : (byte)0);
    }

    private static Reading Battery(Model model, int level, byte status) =>
        status == 3 && level == 100 ? new(100, false, true, State.Full, "Sony MDR", "Sony " + model.Name) :
            ExpansionFacts.Value(level, status == 1, "Sony MDR") with { Model = "Sony " + model.Name };

    internal static byte[] Encode(byte type, byte sequence, ReadOnlySpan<byte> payload)
    {
        var frame = new List<byte>(payload.Length + 10) { Start };
        byte sum = 0;
        void Append(byte value)
        {
            if (value is End or Escape or Start) { frame.Add(Escape); frame.Add((byte)(value & 0xEF)); }
            else frame.Add(value);
        }
        Span<byte> header = stackalloc byte[6];
        header[0] = type;
        header[1] = sequence;
        BinaryPrimitives.WriteInt32BigEndian(header[2..], payload.Length);
        foreach (byte value in header) { Append(value); sum += value; }
        foreach (byte value in payload) { Append(value); sum += value; }
        Append(sum);
        frame.Add(End);
        return frame.ToArray();
    }

    internal static (byte Type, byte Sequence, byte[] Payload)? TakeFrame(List<byte> pending)
    {
        int end;
        while ((end = pending.IndexOf(End)) >= 0)
        {
            int start = pending.LastIndexOf(Start, end);
            byte[] body = new byte[Math.Max(0, end - start - 1)];
            int count = 0;
            bool valid = start >= 0;
            for (int at = start + 1; valid && at < end; at++)
            {
                byte value = pending[at];
                if (value == Escape)
                {
                    valid = ++at < end && pending[at] is 0x2C or 0x2D or 0x2E;
                    if (!valid) break;
                    value = (byte)(pending[at] | 0x10);
                }
                body[count++] = value;
            }
            pending.RemoveRange(0, end + 1);
            if (!valid || count < 7 || body[1] > 1 || BinaryPrimitives.ReadUInt32BigEndian(body.AsSpan(2, 4)) != count - 7 ||
                body[0] == Ack && count != 7) continue;
            byte sum = 0;
            for (int i = 0; i < count - 1; i++) sum += body[i];
            if (body[count - 1] == sum) return (body[0], body[1], body[6..(count - 1)]);
        }
        return null;
    }
}
