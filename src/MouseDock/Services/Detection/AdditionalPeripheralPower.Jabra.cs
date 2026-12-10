using System;
using System.Collections.Generic;
using System.Text;
using static MouseDock.Services.Detection.ExpansionFacts;
using Reading = MouseDock.Services.Detection.ReferenceBatteryProtocol.Reading;

namespace MouseDock.Services.Detection;

internal static partial class AdditionalPeripheralPower
{
    private const string JabraLink390 = "JabraLink390Power";
    private static readonly Dictionary<string, string> JabraModels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Evolve 65 SE"] = "Jabra Evolve 65 SE",
        ["Evolve 65 TE"] = "Jabra Evolve 65 TE",
        ["Evolve2 Buds"] = "Jabra Evolve2 Buds",
        ["Evolve2 55"] = "Jabra Evolve2 55",
        ["Evolve2 65"] = "Jabra Evolve2 65",
        ["Evolve2 65 Flex"] = "Jabra Evolve2 65 Flex",
        ["Evolve2 75"] = "Jabra Evolve2 75",
        ["Evolve2 85"] = "Jabra Evolve2 85",
        ["Evolve3 75"] = "Jabra Evolve3 75",
        ["Evolve3 85"] = "Jabra Evolve3 85"
    };

    internal static byte[] JabraRequest(byte sequence, bool askName) =>
        askName ? Packet(64, 5, 4, 0, sequence, 0x46, 2, 0) :
            Packet(64, 5, 4, 0, sequence, 0x46, 0x12, 2);

    private static bool IsJabraQuery(byte[] packet, byte sequence) =>
        packet is { Length: 64 } &&
        (packet.AsSpan().SequenceEqual(JabraRequest(sequence, true)) ||
            packet.AsSpan().SequenceEqual(JabraRequest((byte)(sequence + 1), false)) ||
            packet.AsSpan().SequenceEqual(JabraRequest((byte)(sequence + 2), false)) ||
            packet.AsSpan().SequenceEqual(JabraRequest((byte)(sequence + 3), true)));

    private static ReadOnlySpan<byte> JabraReplyPayload(byte[] input, byte sequence, bool askName)
    {
        if (input is not { Length: 64 } || input[0] != 5 || input[1] != 0 || input[2] != 4 ||
            input[3] != sequence || (input[4] & 0xC0) != 0xC0 ||
            input[5] != (askName ? 2 : 0x12) || input[6] != (askName ? 0 : 2)) return [];
        int length = (input[4] & 0x3F) - 6;
        return length >= 2 ? input.AsSpan(7, length) : [];
    }

    private static string JabraName(ReadOnlySpan<byte> payload)
    {
        if (payload.IsEmpty) return null;
        // GNP 的长度前缀是首选。另有固件返回末尾补零的直接字符串。
        ReadOnlySpan<byte> text = payload[0] is > 0 and < 32 && payload[0] < payload.Length
            ? payload.Slice(1, payload[0]) : payload;
        int nul = text.IndexOf((byte)0);
        if (nul >= 0) text = text[..nul];
        string name = Encoding.UTF8.GetString(text).Trim();
        if (name.StartsWith("Jabra ", StringComparison.OrdinalIgnoreCase)) name = name[6..];
        return JabraModels.GetValueOrDefault(name);
    }

    private static Reading ReadJabra(byte startingSequence,
        Func<byte[], Func<byte[], bool>, byte[]> exchange)
    {
        string NameAt(byte sequence)
        {
            var reply = exchange(JabraRequest(sequence, true),
                raw => JabraName(JabraReplyPayload(raw, sequence, true)) != null);
            return JabraName(JabraReplyPayload(reply, sequence, true));
        }

        Reading BatteryAt(byte sequence)
        {
            var reply = exchange(JabraRequest(sequence, false),
                raw => JabraReplyPayload(raw, sequence, false) is [_, <= 100, ..]);
            var status = JabraReplyPayload(reply, sequence, false);
            return status.IsEmpty ? null : Value(status[1], (status[0] & 1) != 0);
        }

        string model = NameAt(startingSequence);
        if (model == null || BatteryAt((byte)(startingSequence + 1)) == null ||
            BatteryAt((byte)(startingSequence + 2)) is not { } latest ||
            NameAt((byte)(startingSequence + 3)) != model)
            return Reading.Failed("No live Jabra battery with matching headset identity");
        return latest with { Model = model };
    }

    private static byte[] RedactJabra(byte[] raw)
    {
        bool name = raw[5] == 2;
        var payload = JabraReplyPayload(raw, raw[3], name);
        var masked = Packet(64, raw[..7]);
        if (name)
        {
            // 诊断只保留已知型号，其他应用设定名、附加数据和填充字节均不记录。
            byte[] model = Encoding.UTF8.GetBytes(JabraName(payload));
            masked[4] = (byte)(0xC0 | (7 + model.Length));
            masked[7] = (byte)model.Length;
            model.CopyTo(masked, 8);
        }
        else
        {
            masked[4] = 0xC8;
            masked[7] = (byte)(payload[0] & 1);
            masked[8] = payload[1];
        }
        return masked;
    }
}
