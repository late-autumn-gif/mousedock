using System;
using System.Buffers.Binary;
using static MouseDock.Services.Detection.ExpansionFacts;
using Reading = MouseDock.Services.Detection.ReferenceBatteryProtocol.Reading;
using State = MouseDock.Services.Detection.ReferenceBatteryProtocol.State;

namespace MouseDock.Services.Detection;

internal static partial class AdditionalPeripheralPower
{
    private static byte[] NewRequest(Profile profile, byte argument = 0)
    {
        int length = profile.Output;
        return profile.Family switch
        {
            Kc2 => Packet(length, 0xB3, 6),
            Evision when profile.Model == "VGN V98 Pro" => Packet(length, 4, argument, 1, 0x1A, 6),
            Evision => profile.Pid == 0x50C3 ? Packet(length, 4, 0, 0, 0x1A, 6) : Packet(length, 4, argument, 1, 0x1A),
            CherryK63 => argument == 0xAA ? Packet(length, 4, 0xAA, 0, 0xAA) : Packet(length, 4, 0xA0, 0, 0x9A, 6),
            NuPhyIo => argument == 0xFF ? Packet(length, 0, 0x55, 4, 0, 0x10, 0x10) :
                Packet(length, 0, 0x55, 5, 0, (byte)(1 + 32 + 64 * argument + argument / 4),
                    1, (byte)(32 + 64 * argument), (byte)(argument / 4)),
            Alumix => Packet(length, 7, 5, 1, 1, 0x0A, 7, 0x8B),
            Ganss => Packet(length, 0, 0xAA, 0x10, 0x18),
            Semico => Packet(length, 0, 0xAA, 0x55, 0xCC, 0x33, 0x0E),
            RainyV2 => Packet(length, 0, 0xBE, 0xBB, 4, 0xED),
            Aula55 or MchoseTurboHeadset => Packet(length, 0x55, 0x65, 1),
            Xiberia55 => Packet(length, 0x55, 0x65),
            RazerMediaTek => MediaTekRequest(argument),
            G533 => Packet(length, 0x11, 0xFF, 7, 1),
            EposWired => Packet(length, 1, 0xEB, 0xFE, 1, 0, 4, 0, 1, 0, 4, 0, 0xA5, 0, 0x12, 0, 3, 0),
            HecateWired => Packet(length, 0xE0, 0x35, 0xBB, 1),
            BragiHeadset => Packet(length, 2, argument == 0x36 ? (byte)8 : (byte)9, 2, argument),
            VgnV4Cable => VgnCableRequest(),
            LofreeFlowLite => FlowLiteRequest(argument),
            AjazzWireless when argument == 0x20 => SonixStatusRequest(),
            AjazzWireless => length == 33 ? Packet(length, 0, 0xAA, 0x10, 0x18) :
                Packet(length, 0, 0xAA, 0x10, 0x30, 0, 0, 0, 1),
            _ => SupplementalRequest(profile, argument)
        };
    }

    private static byte[] MediaTekRequest(byte property)
    {
        var request = HeadsetExpansionRazerV3.Request(0x21);
        request[62] ^= (byte)(0x21 ^ property);
        request[10] = property;
        return request;
    }

    private static bool NewQueryAllowed(Profile profile, byte[] packet, byte sequence)
    {
        bool Same(byte argument = 0) => packet.AsSpan().SequenceEqual(NewRequest(profile, argument));
        return profile.Family switch
        {
            Evision => Same(sequence) || Same((byte)(sequence + 1)),
            CherryK63 => Same(0xAA) || Same(0x9A),
            NuPhyIo => Same(0) || profile.Variant != 0 &&
                (Same(0xFF) || packet?.Length == profile.Output && packet[6] is 0x20 or 0x60 or 0xA0 or 0xE0 &&
                    packet[7] <= 1 && Same((byte)((packet[6] >> 6) + 4 * packet[7]))),
            RazerMediaTek => Same(0x21) || profile.Variant == 0 && Same(0x2A),
            BragiHeadset => Same(0x36) || Same(0x12) || Same(0x0F) || Same(0x10),
            RazerBoard => Same(0x80) || Same(0x84),
            RogHeadset => Same() || profile.Variant != CetraStatus && Same(8),
            ArctisLegacy when profile.Variant == Arctis2019 => Same() || Same(0x14),
            SxsPad => Same(sequence) || Same((byte)(sequence + 1)),
            HfdDeviceInfo or AjazzWireless when profile.HasSonixFallback => Same(0x20) || Same(),
            LofreeFlowLite => Same(3) || Same(4),
            Endgame4k => Same(0x0E) || Same(0xB4),
            VaxeePower => Same(0x0B) || Same(0x10),
            StingerCore => Same(0) || Same(1),
            JabraLink390 => IsJabraQuery(packet, sequence),
            _ => Same()
        };
    }

    private static Reading ReadNew(Profile profile, byte sequence,
        Func<byte[], Func<byte[], bool>, byte[]> exchange)
    {
        byte[] Poll(byte argument = 0, Func<byte[], bool> accept = null)
        {
            byte[] request = NewRequest(profile, argument);
            return exchange(request, r => r?.Length == profile.Input &&
                !r.AsSpan().SequenceEqual(request) && (accept?.Invoke(r) ?? DecodeNew(profile, request, r) != null));
        }

        Reading Battery(byte argument = 0)
        {
            var raw = Poll(argument);
            return raw == null ? null : DecodeNew(profile, NewRequest(profile, argument), raw);
        }

        Reading reading;
        switch (profile.Family)
        {
            case CherryK63:
                if (Poll(0xAA, r => r[0] == 4 && r[3] == 0xAA && r[7] == 0 && r[8] is 0 or 0xFF) is not { } gate || gate[8] != 0xFF)
                    return new(-1, false, false, State.Sleep, "Keyboard wireless link inactive");
                reading = Battery(0x9A) != null ? Battery(0x9A) : null;
                break;
            case NuPhyIo when profile.Variant != 0:
                byte? Mode(byte[] r) => r is { Length: 64 } && r[0] == 0xAA && r[1] == 4 &&
                    r[5] == 0 && r[6] == 0 && (r[2] == 0 || HasNuPhyChecksum(r)) && (r[8] ^ r[2]) <= 7
                        ? (byte)(r[8] ^ r[2]) : null;
                var mode = Mode(Poll(0xFF, r => Mode(r).HasValue));
                reading = mode.HasValue ? Battery(mode.Value) : null;
                break;
            case Evision:
                reading = Battery(sequence) != null ? Battery((byte)(sequence + 1)) : null;
                break;
            case RazerMediaTek when profile.Variant == 0:
                var initial = Battery(0x21);
                var status = initial != null ? Poll(0x2A, r => TryMediaTek(profile, r, 0x2A, out _)) : null;
                reading = status != null && Battery(0x21) is { } latest ? Value(latest.Level, status[13] == 1) : null;
                break;
            case RogHeadset when profile.Variant != CetraStatus:
                var rogLevel = Battery();
                var rogCharge = rogLevel != null ? Poll(8, IsRogChargeResponse) : null;
                reading = rogCharge != null && Battery() is { } latestRog
                    ? Value(latestRog.Level, rogCharge[5] == 1) : null;
                break;
            case AjazzWireless when profile.HasSonixFallback:
                byte[] sonix = Poll(0x20, IsAjazzSonixReply);
                if (sonix is { } && sonix[3] == 0)
                    return new(-1, false, false, State.Sleep, "Keyboard wireless link inactive");
                reading = sonix != null ? Battery(0x20) : Battery() != null ? Battery() : null;
                break;
            case HfdDeviceInfo when profile.HasSonixFallback:
                // 同名键盘的接收器可能使用 Sonix 或 HFD 固件，两个命令都是有出处的只读查询。
                if (Battery(0x20) != null) reading = Battery(0x20);
                else reading = Battery() != null ? Battery() : null;
                break;
            case LofreeFlowLite:
                bool Online(byte[] frame) => IsFlowLiteReply(frame, 3) && frame[6] == 1;
                reading = Poll(3, Online) != null && Battery(4) != null && Battery(4) is { } flow &&
                    Poll(3, Online) != null ? flow : null;
                break;
            case Ganss:
                reading = Battery();
                break;
            case RazerMediaTek:
                reading = Battery(0x21);
                break;
            case BragiHeadset:
                reading = ReadBragi(profile, Poll);
                break;
            case RazerBoard:
                var first = Battery(0x80);
                var charge = first != null ? Poll(0x84, r => ReadRazerKeyboard(profile, 0x84, r, out byte value) && value <= 1) : null;
                reading = charge != null && Battery(0x80) is { } measured &&
                    ReadRazerKeyboard(profile, 0x84, charge, out byte power)
                    ? Value(measured.Level, power == 1) with { IsBatteryEstimated = true } : null;
                break;
            case SxsPad:
                reading = Battery(sequence) != null ? Battery((byte)(sequence + 1)) : null;
                break;
            case ArctisLegacy when profile.Variant == Arctis2019:
                var connected = Poll(0x14, r => r is [6, 0x14, 3, ..]);
                reading = connected != null && Battery() != null ? Battery() : null;
                break;
            case Endgame4k:
                reading = ReadEndgame(Poll, Battery);
                break;
            case VaxeePower:
                var vaxee = Battery(0x0B);
                var vaxeeCharge = vaxee != null ? Poll(0x10, r => VaxeeValue(r, 0x10) is <= 1) : null;
                reading = vaxee != null && Battery(0x0B) is { } latestVaxee
                    ? Value(latestVaxee.Level, VaxeeValue(vaxeeCharge, 0x10) is byte flag ? flag == 1 : null) with
                        { IsBatteryEstimated = true } : null;
                break;
            case StingerCore:
                reading = ReadStinger(profile, Poll);
                break;
            case AlienwareBoard or AjazzBoard or RazerWiredHeadset:
                reading = Battery();
                break;
            default:
                reading = Battery() != null ? Battery() : null;
                break;
        }
        return reading is { Level: >= 0 } ? reading with
        {
            Model = profile.Model ?? reading.Model,
            MouseTypeConfirmed = profile.Kind == MouseDock.Models.DeviceKind.Mouse
        } : Reading.Failed("No valid live peripheral battery response");
    }

    private static Reading DecodeNew(Profile p, byte[] request, byte[] raw)
    {
        switch (p.Family)
        {
            case VgnV4Cable:
                return raw is [9, 0x87, 0, _, 1, 0, >= 2 and <= 56, >= 1 and <= 100, ..] ? Value(raw[7]) : null;
            case LofreeFlowLite:
                return request[1] == 4 && IsFlowLiteReply(raw, 4) && raw[6] is >= 1 and <= 100 && raw[7] <= 1
                    ? Value(raw[6], raw[7] == 1) : null;
            case AjazzWireless:
                return DecodeAjazzWireless(request, raw);
            case Kc2:
                return raw is [0xB4, 6, ..] && (raw[20] & 0x7F) is >= 1 and <= 100 ? Value(raw[20] & 0x7F) : null;
            case Evision:
                return raw[0] == 4 && raw[1] == request[1] && raw[2] == request[2] && raw[3] == 0x1A &&
                    raw[5] == 0 && raw[6] == 0 && raw[8] <= 100 && raw[9] <= 2 && (raw[8] != 0 || raw[9] != 0)
                    ? Value(raw[8], EvisionCharging(p, raw[9])) : null;
            case CherryK63:
                return raw[0] == 4 && raw[3] == 0x9A && raw[7] == 0 && raw[8] is >= 1 and <= 100 && raw[9] <= 1
                    ? Value(raw[8], raw[9] == 1) : null;
            case NuPhyIo:
                if (raw[0] != 0xAA || raw[1] != 5 || raw[4] != 1 || raw[5] != request[6] || raw[6] != request[7] ||
                    raw[7] != 0 || !HasNuPhyChecksum(raw)) return null;
                int battery = raw[8] ^ raw[2];
                int level = battery & 0x7F;
                if (level is < 1 or > 100) return null;
                return Value(level, (battery & 0x80) != 0) with { IsBatteryEstimated = p.Pid is 0xA011 or 0x8F01 };
            case Alumix:
                return raw is [7, 5, 0xA1, 1, 0x0A, 7, 0x8B, ..] && raw[9] is >= 1 and <= 100 ? Value(raw[9]) : null;
            case Ganss:
                if (raw is not [0x55, 0x10, 0x18, ..] || raw[25] is < 1 or > 100 || raw[26] > 2) return null;
                return raw[26] == 1 && raw[25] == 100 ? new(100, false, true, State.Full, "Keyboard battery full") :
                    Value(raw[25], raw[26] == 1 ? null : raw[26] == 2);
            case Semico:
                return raw is [0xAA, 0x55, 0xCC, 0x33, 0x0E, <= 100, >= 1 and <= 3, ..] ? Value(raw[5]) : null;
            case RainyV2:
                if (raw is not [0xBE, 0xBB, 6 or 10 or 14, >= 1 and <= 100, <= 2, ..] || raw[raw[2] - 1] != 0xED ||
                    raw[4] == 1 && raw[3] != 100) return null;
                return raw[4] == 1 ? new(100, false, true, State.Full, "Keyboard battery full") : Value(raw[3], raw[4] == 2);
            case MchoseTurboHeadset:
                return raw is [0x55, 0x65, <= 100, 2, ..] ? Value(raw[2], false) : null;
            case Aula55:
                if (raw is not [0x55, 0x65, >= 1 and <= 100, 0 or 2 or 3 or 4, ..]) return null;
                if (raw[3] == 4) return raw[2] == 100 ? new(100, false, true, State.Full, "Headset battery full") : null;
                return Value(raw[2], raw[3] switch { 2 => false, 3 => true, _ => null });
            case Xiberia55:
                return raw is [0x55, 0x65, 0, >= 1 and <= 100, ..] ? Value(raw[3]) : null;
            case HecateWired:
                return raw is [0xE0, 0x35, 0xBB, 7, 0, 0 or 1, >= 1 and <= 100, <= 1, ..]
                    ? Value(raw[6], raw[7] == 1) : null;
            case G533:
                if (raw is not [0x11, 0xFF, 7, 1, _, _, _, ..]) return null;
                int mv = BinaryPrimitives.ReadUInt16BigEndian(raw.AsSpan(4));
                return mv is >= 3330 and <= 4400 ? Value(EstimateG533(mv), raw[6] switch
                {
                    1 => false, 3 => true, _ => null
                }) with { IsBatteryEstimated = true } : null;
            case EposWired:
                return raw is [1, 0xEB, 0xFE, 1, 0, 4, 0, 0, 0, 6, 0, _, 0, 0x12, 0, 3, 0, >= 1 and <= 100, 0, ..] &&
                    HeadsetExpansionEpos.Crc(raw.AsSpan(13, 6)) == raw[11] ? Value(raw[17]) : null;
            case RazerMediaTek:
                return TryMediaTek(p, raw, request[10], out byte value) ? Value(value) : null;
            default:
                return DecodeSupplemental(p, request, raw);
        }
    }

    private static bool? EvisionCharging(Profile p, byte status) => (p.Wired, p.Pid, status) switch
    {
        (true, 0x5055, 1) when p.Model == "VGN V98 Pro" => true,
        (true, _, 2) or (false, 0x50C3, 1) => true,
        (true, _, 0) or (false, 0x50C3, 0) => false,
        _ => null
    };

    private static int EstimateG533(int mv)
    {
        ReadOnlySpan<int> millivolts = [3330, 3680, 3750, 3790, 3850, 4200];
        ReadOnlySpan<int> percents = [0, 5, 20, 30, 50, 100];
        for (int i = 1; i < millivolts.Length; i++)
        {
            if (mv > millivolts[i]) continue;
            int width = millivolts[i] - millivolts[i - 1];
            int rise = percents[i] - percents[i - 1];
            return percents[i - 1] + ((mv - millivolts[i - 1]) * rise + width / 2) / width;
        }
        return 100;
    }

    private static bool HasNuPhyChecksum(byte[] raw)
    {
        byte sum = 0;
        foreach (byte b in raw.AsSpan(4)) sum = unchecked((byte)(sum + b));
        return raw[3] == sum;
    }

    private static byte Xor(ReadOnlySpan<byte> data)
    {
        byte result = 0;
        foreach (byte b in data) result ^= b;
        return result;
    }

    private static bool TryMediaTek(Profile profile, byte[] r, byte property, out byte value)
    {
        value = 0;
        if (r.Length != 64 || r[0] != 2 || r[1] != 2 || r[2] != 0x60 || r[9] != 0x80 || r[10] != property)
            return false;
        bool valid = profile.Variant switch
        {
            0 => r.AsSpan(3, 10).SequenceEqual(new byte[] { 0, 0, 0, 5, 0, 0x80, 0x80, property, 1, 1 }) &&
                Xor(r.AsSpan(1, 61)) == r[62],
            2 => r[6] is >= 4 and <= 0x34 && Xor(r.AsSpan(0, 62)) == r[62],
            _ => r[11] is 1 or 2 && r[12] is >= 1 and <= 0x31 && Xor(r.AsSpan(0, 62)) == r[62]
        };
        value = r[13];
        return valid && (property == 0x2A ? value <= 1 : value <= 100 && (profile.Variant != 1 || value != 0));
    }

    private static Reading ReadBragi(Profile p, Func<byte, Func<byte[], bool>, byte[]> poll)
    {
        uint? ReadProperty(byte property)
        {
            byte source = property == 0x36 ? (byte)0 : (byte)1;
            var reply = poll(property, r => r[0] == p.InputReport && r[1] == source && r[2] == 2 && r[3] == 0);
            return reply == null ? null : BinaryPrimitives.ReadUInt32LittleEndian(reply.AsSpan(4));
        }
        uint? Agreed(byte property)
        {
            uint? before = ReadProperty(property);
            return before.HasValue && ReadProperty(property) == before ? before : null;
        }

        bool OwnProduct(uint? pid) => p.Pid switch
        {
            0x0A64 => pid == 0x0A63,
            0x0A3E => pid == 0x0A3C,
            0x0A42 => pid == 0x0A41,
            0x0A6B => pid is 0x0A69 or 0x0A6A or 0x0A71,
            0x0A97 => pid == 0x0A96,
            _ => false
        };

        // 查询只读属性，回复没有属性编号。同一属性连读两次，并在电量前后复核子设备编号。
        if (ReadProperty(0x36) is not { } slots || (slots & 2) == 0) return null;
        uint? product = Agreed(0x12);
        if (!OwnProduct(product)) return null;
        uint? battery = Agreed(0x0F);
        if (battery is not (>= 1 and <= 1000)) return null;
        uint? power = Agreed(0x10);
        if (power is not (1 or 2 or 3) || Agreed(0x12) != product) return null;
        int level = (int)((battery.Value + 5) / 10);
        return power == 3 ? new(level, false, true, State.Full, "Headset battery full") : Value(level, power == 1);
    }

    private static byte[] RedactNew(Profile p, byte[] raw)
    {
        // 只保留解析使用的响应字节。校验字段基于脱敏后报文重新生成，用于离线回放。
        var sample = p.Family switch
        {
            Alumix => PassiveBatteryNotifications.Mask(raw, 0, 1, 2, 3, 4, 5, 6, 9),
            Ganss => PassiveBatteryNotifications.Mask(raw, 0, 1, 2, 25, 26),
            Kc2 => PassiveBatteryNotifications.Mask(raw, 0, 1, 20),
            Evision => PassiveBatteryNotifications.Mask(raw, 0, 1, 2, 3, 5, 6, 8, 9),
            CherryK63 => PassiveBatteryNotifications.Mask(raw, 0, 3, 7, 8, 9),
            RainyV2 => PassiveBatteryNotifications.Mask(raw, 0, 1, 2, 3, 4, raw[2] - 1),
            RazerMediaTek => Packet(raw.Length, raw[..14]),
            NuPhyIo => Packet(raw.Length, raw[..9]),
            BragiHeadset or HecateWired => Packet(raw.Length, raw[..8]),
            Semico or G533 => Packet(raw.Length, raw[..7]),
            EposWired => Packet(raw.Length, raw[..19]),
            Aula55 or Xiberia55 => Packet(raw.Length, raw[..4]),
            VgnV4Cable => PassiveBatteryNotifications.Mask(raw, 0, 1, 2, 4, 5, 6, 7),
            AjazzWireless when raw[0] == 0x20 => RedactSonixStatus(raw),
            AjazzWireless => PassiveBatteryNotifications.Mask(raw, 0, 1, 2, 3, 4, 12, 13, 14, 15, 24, 25),
            LofreeFlowLite => PassiveBatteryNotifications.Mask(raw, 0, 1, 2, 3, 4, 6, 7),
            _ => RedactSupplemental(p, raw)
        };
        if (p.Family == RazerMediaTek)
            sample[62] = Xor(sample.AsSpan(p.Variant == 0 ? 1 : 0, p.Variant == 0 ? 61 : 62));
        if (p.Family == NuPhyIo) sample[3] = (byte)(sample[4] + sample[5] + sample[6] + sample[7] + sample[8]);
        if (p.Family == LofreeFlowLite) sample[^1] = (byte)(0x55 - Sum8(sample));
        return sample;
    }
}
