using System;
using System.Buffers.Binary;
using System.IO;
using System.Threading;
using static MouseDock.Services.Detection.ExpansionFacts;
using Reading = MouseDock.Services.Detection.ReferenceBatteryProtocol.Reading;
using State = MouseDock.Services.Detection.ReferenceBatteryProtocol.State;

namespace MouseDock.Services.Detection;

internal static partial class HeadsetReceiverPower
{
    internal enum RadioProtocol { None, Centurion, AstroGen3, AstroGen4, Kraken, BlackSharkV3X, Darkrim }
    internal const int RadioBudgetMs = 3700;
    private const byte SoftwareId = 0x0B;
    private static int radioSequence;

    internal delegate byte[] RadioExchange(byte[] request, Func<byte[], bool> accept, Func<byte[], byte[]> redact);

    private static Reading ReadRadio(ExpansionWire wire, Profile profile, BatteryReplay.Trace trace)
    {
        byte sequence = unchecked((byte)Interlocked.Increment(ref radioSequence));
        return ReadRadio(profile, sequence, (request, accept, redact) =>
        {
            byte[] response = null;
            try
            {
                if (profile.Radio == RadioProtocol.BlackSharkV3X)
                {
                    wire.CheckTime();
                    Require(wire.Feature == request.Length && wire.Link.SetFeature(request), "Headset Feature query failed");
                    for (int i = 0; i < 3; i++)
                    {
                        wire.Link.Delay(60);
                        wire.CheckTime();
                        var input = wire.Link.GetFeature(7, wire.Feature);
                        wire.CheckTime();
                        if (!accept(input)) continue;
                        response = input;
                        break;
                    }
                }
                else response = wire.Exchange(request, accept, 800);
            }
            catch (IOException)
            {
                return null;
            }

            if (response != null)
            {
                trace?.Add(RequestStage, true, sequence, request, keep: true);
                trace?.Add(ResponseStage, true, sequence, redact(response), keep: true);
            }
            return response;
        });
    }

    internal static Reading ReadRadio(Profile profile, byte sequence, RadioExchange exchange)
    {
        var result = profile.Radio switch
        {
            RadioProtocol.Centurion => ReadCenturion(profile, exchange),
            RadioProtocol.AstroGen3 or RadioProtocol.AstroGen4 => ReadAstro(profile, exchange),
            RadioProtocol.Kraken or RadioProtocol.BlackSharkV3X => ReadRazerRadio(profile, sequence, exchange),
            RadioProtocol.Darkrim => ReadDarkrim(profile, sequence, exchange),
            _ => null
        };
        return result ?? Reading.Failed("No valid live headset power response");
    }

    private static Reading ReadAstro(Profile profile, RadioExchange exchange)
    {
        byte[] Poll(byte command, int last, Func<byte[], bool> valid) =>
            exchange(AstroQuery(command),
                r => r is { Length: 64 } && r[0] == 2 && r[1] == 2 && valid(r),
                r => Packet(64, r[..last]));
        bool Linked() => Poll(0x54, 4, r => (r[2] & 0x3F) != 0) is { } link && (link[3] & 2) != 0;
        if (!Linked()) return Offline("ASTRO headset is not linked to the base");
        bool gen3 = profile.Radio == RadioProtocol.AstroGen3;
        int offset = gen3 ? 17 : 3;
        var battery = Poll(gen3 ? (byte)0x72 : (byte)0x7C, offset + 1, r =>
            (r[offset] & 0x7F) <= 100 && (!gen3 || (r[2] & 0x3F) >= 16 && r[15] == 2 && r[16] == 4));
        return battery != null && Linked() ? WithModel(profile, battery[offset] & 0x7F, (battery[offset] & 0x80) != 0) : null;
    }

    private static byte[] AstroQuery(byte command) =>
        command == 0x72 ? Packet(64, 2, 0x72, 1, 1) : Packet(64, 2, command);

    private static byte[] CenturionFrame(Profile profile, params byte[] payload) => profile.OutputId == 0x51
        ? Packet(64, [0x51, (byte)(payload.Length + 1), 0, .. payload])
        : Packet(64, [0x50, 0x23, (byte)(payload.Length + 1), 0, .. payload]);

    private static byte[] BridgeFrame(Profile profile, byte bridge, byte index, params byte[] args) =>
        CenturionFrame(profile, [bridge, 0x11, 0, (byte)(args.Length + 3), 0, index, SoftwareId, .. args]);

    private static ReadOnlySpan<byte> CenturionPayload(Profile profile, byte[] raw)
    {
        if (raw?.Length != 64 || raw[0] != profile.InputId) return default;
        int prefix = profile.InputId == 0x51 ? 1 : 2;
        if (prefix == 2 && raw[1] != 0x23) return default;
        int count = raw[prefix] - 1;
        return count >= 2 && prefix + 2 + count <= raw.Length ? raw.AsSpan(prefix + 2, count) : default;
    }

    private static Reading ReadCenturion(Profile profile, RadioExchange exchange)
    {
        int offset = profile.InputId == 0x51 ? 3 : 4;
        byte[] root = exchange(CenturionFrame(profile, 0, SoftwareId, 0, 3),
            r => CenturionPayload(profile, r) is [0, SoftwareId, > 0 and < 0xFF, ..],
            r => Packet(64, r[..(offset + 3)]));
        if (root == null) return null;
        byte bridge = root[offset + 2];

        // 接收器 ACK 没有耳机的数据。只接受本软件标识的桥接回复，也接受明确的断链事件。
        byte[] ReadBridge(byte index, params byte[] args) => exchange(BridgeFrame(profile, bridge, index, args),
            r => CenturionPayload(profile, r) is [var slot, 0x10, _, _, 0, var feature, SoftwareId, _, ..] &&
                    slot == bridge && feature == index ||
                CenturionPayload(profile, r) is [var peer, 0, _, 0, ..] && peer == bridge,
            r => Packet(64, r[..(offset + Math.Min(CenturionPayload(profile, r).Length, index == 0 ? 8 : 10))]));
        var lookup = CenturionPayload(profile, ReadBridge(0, 1, 4));
        if (lookup is not [_, 0x10, _, _, 0, 0, SoftwareId, > 0 and < 0xFF, ..]) return null;
        var battery = CenturionPayload(profile, ReadBridge(lookup[7]));
        if (battery is not [_, 0x10, _, _, 0, _, SoftwareId, <= 100, ..]) return null;
        byte? charge = battery.Length > 9 ? battery[9] : null;
        return charge == 3
            ? new(battery[7], false, true, State.Full, "Headset reports full", profile.Model)
            : WithModel(profile, battery[7], charge switch { 0 => false, 1 or 2 => true, _ => null });
    }

    private static byte Xor(ReadOnlySpan<byte> content)
    {
        byte value = 0;
        foreach (byte b in content) value ^= b;
        return value;
    }

    private static byte[] RazerRadioQuery(bool feature, byte sequence, bool charge)
    {
        var frame = feature
            ? Packet(64, 7, 0, sequence, 0, 0, 0, 2, 7, charge ? (byte)0x84 : (byte)0x80)
            : Packet(64, 2, 0, (byte)(0x60 | (sequence & 0x1F)), 0, 0, 0, 4, 0, 0, 0x80,
                charge ? (byte)0x2A : (byte)0x21);
        frame[62] = Xor(feature ? frame.AsSpan(3, 58) : frame.AsSpan(0, 62));
        return frame;
    }

    private static Reading ReadRazerRadio(Profile profile, byte seq, RadioExchange exchange)
    {
        bool feature = profile.Radio == RadioProtocol.BlackSharkV3X;
        byte? Get(bool charge)
        {
            var request = RazerRadioQuery(feature, charge ? unchecked((byte)(seq + 1)) : seq, charge);
            var answer = exchange(request, r =>
            {
                if (r?.Length != 64 || r[0] != request[0] || r[2] != request[2]) return false;
                if (feature) return r[1] == 2 && r[6] >= 2 && r[7] == 7 && r[8] == request[8] &&
                    (profile.Pid != 0x057C || Xor(r.AsSpan(3, 60)) == 0);
                return r[8] == 0x80 && r[9] == 0x80 && r[10] == request[10] && r[11] == 1 &&
                    r[12] is >= 1 and <= 48 && (r[62] == Xor(r.AsSpan(1, 61)) || r[62] == Xor(r.AsSpan(0, 62)));
            }, r =>
            {
                var sample = feature ? PassiveBatteryNotifications.Mask(r, 0, 1, 2, 6, 7, 8, 10) :
                    PassiveBatteryNotifications.Mask(r, 0, 2, 8, 9, 10, 11, 12, 13);
                if (!feature) sample[62] = Xor(sample.AsSpan(0, 62));
                else if (profile.Pid == 0x057C) sample[62] = Xor(sample.AsSpan(3, 59));
                return sample;
            });
            return answer?[feature ? 10 : 13];
        }
        if (Get(false) is not byte level || level > 100 || profile.Pid == 0x057C && level == 0) return null;
        return profile.Pid == 0x057C ? WithModel(profile, level) :
            WithModel(profile, level, Get(true) switch { 0 => false, 1 => true, _ => null });
    }

    internal static ushort DarkrimCrc(ReadOnlySpan<byte> bytes)
    {
        ushort crc = 0xFFFF;
        foreach (byte b in bytes)
        {
            crc ^= (ushort)(b << 8);
            for (int bit = 0; bit < 8; bit++)
                crc = unchecked((ushort)((crc << 1) ^ ((crc & 0x8000) != 0 ? 0x1021 : 0)));
        }
        return crc;
    }

    private static byte[] DarkrimRequest(byte sequence)
    {
        var packet = Packet(65, 0, 0xFE, sequence, 0x10, 0, 1, 0, 1, 2, 0, 1, 0);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(12), DarkrimCrc(packet.AsSpan(1, 11)));
        return packet;
    }

    private static byte? DarkrimPower(byte[] raw, byte sequence)
    {
        if (raw is not { Length: 64 } || raw is not [0xFE, _, 0x10, 0, 2, 0, <= 1, ..] ||
            raw[1] != sequence || raw[7] > 53 || raw[8] != 0) return null;
        int end = 9 + raw[7];
        if (DarkrimCrc(raw.AsSpan(0, end)) != BinaryPrimitives.ReadUInt16BigEndian(raw.AsSpan(end))) return null;
        byte? power = null;
        for (int i = 9; i < end;)
        {
            if (end - i < 2) return null;
            int length = raw[i + 1];
            if (i + 2 + length > end) return null;
            if (raw[i] == 1)
            {
                if (length != 1 || power.HasValue || (raw[i + 2] & 0x7F) > 100) return null;
                power = raw[i + 2];
            }
            i += 2 + length;
        }
        return power;
    }

    private static Reading ReadDarkrim(Profile profile, byte sequence, RadioExchange exchange)
    {
        byte seq = (byte)(sequence % 15 + 1);
        byte? level = null;
        var reply = exchange(DarkrimRequest(seq), r => (level = DarkrimPower(r, seq)).HasValue, _ =>
        {
            // 其他 TLV 可能含序列号或型号。只保留通过原始 CRC 检验的电量 TLV。
            var report = Packet(64, 0xFE, seq, 0x10, 0, 2, 0, 0, 3, 0, 1, 1, level.Value);
            BinaryPrimitives.WriteUInt16BigEndian(report.AsSpan(12), DarkrimCrc(report.AsSpan(0, 12)));
            return report;
        });
        return reply != null && level.HasValue ? WithModel(profile, level.Value & 0x7F, (level.Value & 0x80) != 0) : null;
    }

    internal static bool IsRadioQuery(Profile profile, byte[] request)
    {
        if (request == null || request.Length != (profile.Radio == RadioProtocol.Darkrim ? 65 : 64)) return false;
        bool Same(byte[] expected) => request.AsSpan().SequenceEqual(expected);
        if (profile.Radio == RadioProtocol.Centurion)
        {
            int offset = profile.OutputId == 0x51 ? 3 : 4;
            byte bridge = request[offset];
            return Same(CenturionFrame(profile, 0, SoftwareId, 0, 3)) ||
                bridge is > 0 and < 0xFF && (Same(BridgeFrame(profile, bridge, 0, 1, 4)) ||
                request[offset + 5] is > 0 and < 0xFF && Same(BridgeFrame(profile, bridge, request[offset + 5])));
        }
        return profile.Radio switch
        {
            RadioProtocol.AstroGen3 => Same(AstroQuery(0x54)) || Same(AstroQuery(0x72)),
            RadioProtocol.AstroGen4 => Same(AstroQuery(0x54)) || Same(AstroQuery(0x7C)),
            RadioProtocol.Kraken => Same(RazerRadioQuery(false, request[2], false)) || Same(RazerRadioQuery(false, request[2], true)),
            RadioProtocol.BlackSharkV3X => Same(RazerRadioQuery(true, request[2], false)) ||
                profile.Pid != 0x057C && Same(RazerRadioQuery(true, request[2], true)),
            RadioProtocol.Darkrim => request[2] is >= 1 and <= 15 && Same(DarkrimRequest(request[2])),
            _ => false
        };
    }
}
