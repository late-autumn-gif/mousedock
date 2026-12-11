using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using static MouseDock.Services.Detection.KeyboardExpansionProtocol;

namespace MouseDock.Services.Detection;

internal static class KeyboardExpansionLogitech
{
    private const byte RootFeatureIndex = 0;
    private const ushort DeviceIdentityFeature = 0x0003;
    private const ushort DeviceNameFeature = 0x0005;
    private static readonly UTF8Encoding ModelEncoding = new(false, true);
    private static uint requestSequence;

    private sealed record PairingModel(string Name, bool Legacy);
    private sealed record Pairing(PairingModel Model, string Identity);
    private static readonly Dictionary<ushort, PairingModel> PairingModels = new()
    {
        [0x2007] = new("K340", true), [0x2008] = new("MK700", true), [0x200A] = new("K350", true),
        [0x200F] = new("MK320", true), [0x2010] = new("K800", true), [0x2011] = new("K520", true),
        [0x4003] = new("K270", false), [0x400D] = new("K230", false), [0x400E] = new("K400", false),
        [0x4024] = new("K400", false), [0x4023] = new("MK270", false), [0x4032] = new("K830", false),
        [0x404D] = new("K400 Plus", false), [0x405B] = new("K780", false), [0x4061] = new("K375s", false),
        [0x4066] = new("Craft", false)
    };

    internal static bool SupportsPairingRegisters(ushort pid) => pid is 0xC52B or 0xC532 or 0xC52E or 0xC52F or 0xC534;

    private static byte[] CreateRequest(byte slot, byte featureIndex, byte function, ReadOnlySpan<byte> parameters)
    {
        uint sequence = Interlocked.Increment(ref requestSequence);
        byte functionAndClient = (byte)((function << 4) | (int)(sequence % 15 + 1));
        var report = Packet(7, 0x10, slot, featureIndex, functionAndClient);
        parameters[..Math.Min(parameters.Length, 3)].CopyTo(report.AsSpan(4));
        return report;
    }

    internal static ReferenceBatteryProtocol.Reading Read(KeyboardExpansionWire shortWire, KeyboardExpansionWire longWire,
        bool pairingRegisters = false)
    {
        long until = shortWire.Link.Now + 12000;
        KeyboardExpansionWire[] channels = [shortWire, longWire];
        byte[] Call(byte slot, byte feature, byte function, bool privateReply, params byte[] parameters)
            => Exchange(CreateRequest(slot, feature, function, parameters), privateReply, out _);

        byte[] Exchange(byte[] packet, bool privateReply, out bool legacyProtocol, byte? selector = null)
        {
            legacyProtocol = false;
            Require(shortWire.Link.Now < until,"HID++ keyboard budget expired");
            byte slot = packet[1], feature = packet[2];
            byte functionAndClient = packet[3];
            shortWire.Drain(); longWire.Drain();
            Require(shortWire.Link.Write(packet,250),"Incomplete HID++ keyboard query");
            shortWire.Trace?.Add("keyboard-output",true,raw:packet,keep:true);
            long deadline = Math.Min(until,shortWire.Link.Now + 350);
            for (int reads = 0; reads < 64 && shortWire.Link.Now < deadline; reads++)
            {
                foreach (var wire in channels)
                {
                    var b = wire.Link.Read(10);
                    if (b == null || !(b.Length == 7 && b[0] == 0x10 || b.Length == 20 && b[0] == 0x11) ||
                        b[1] != slot) continue;
                    if (b[2] is 0xFF or 0x8F && b[3] == feature && b[4] == functionAndClient)
                    {
                        legacyProtocol = b[2] == 0x8F && b[5] == 1;
                        return null;
                    }
                    if (b[2] != feature || b[3] != functionAndClient ||
                        feature == 0x81 && b[0] != 0x10 ||
                        selector.HasValue && (b.Length != 20 || b[4] != selector.Value)) continue;
                    wire.Trace?.Add("keyboard-input", true,
                        raw: privateReply ? Packet(b.Length, b[..4]) : b, keep: true);
                    return b[4..];
                }
            }
            return null;
        }

        Pairing ReadPairing(byte slot, bool legacy)
        {
            byte register = (byte)(0x20 + slot - 1);
            var pair = Exchange(Packet(7, 0x10, 0xFF, 0x83, 0xB5, register), true, out _, register);
            if (pair == null || (pair[7] & 0x0F) != 1) return null;
            ushort wpid = BinaryPrimitives.ReadUInt16BigEndian(pair.AsSpan(3));
            if (!PairingModels.TryGetValue(wpid, out var model) || model.Legacy != legacy) return null;

            // 旧设备没有 HID++ 2.0 的单元身份，使用配对槽的扩展序列号识别本体。
            if (!legacy) return new(model, wpid.ToString("X4"));
            byte extended = (byte)(register + 0x10);
            var data = Exchange(Packet(7, 0x10, 0xFF, 0x83, 0xB5, extended), true, out _, extended);
            if (data == null || (data[1] | data[2] | data[3] | data[4]) == 0) return null;
            return new(model, wpid.ToString("X4") + Convert.ToHexString(data.AsSpan(1, 4)));
        }

        ReferenceBatteryProtocol.Reading LegacyBattery(byte slot)
        {
            var battery = Exchange(Packet(7, 0x10, slot, 0x81, 0x07), false, out _);
            int level = battery?[0] switch { 7 => 90, 5 => 50, 3 => 20, 1 => 5, _ => -1 };
            if (level < 0) return null;
            bool? charging = battery[1] switch
            {
                0 => false, var flag when (flag & 0x21) == 0x21 => true,
                var flag when (flag & 0x22) == 0x22 => false, _ => null
            };
            return Value(level, charging) with { IsBatteryEstimated = true };
        }
        byte Feature(byte slot, ushort id) =>
            Call(slot, RootFeatureIndex, 0, false, (byte)(id >> 8), (byte)id)?[0] ?? 0;

        string Model(byte slot, byte feature)
        {
            if (Call(slot, feature, 0, true)?[0] is not byte length || length is < 1 or > 64) return null;
            var name = new byte[length];
            for (int offset = 0; offset < length;)
            {
                if (Call(slot, feature, 1, true, (byte)offset) is not { Length: > 0 } fragment) return null;
                int count = Math.Min(length - offset, fragment.Length);
                fragment.AsSpan(0, count).CopyTo(name.AsSpan(offset));
                offset += count;
            }
            try
            {
                string reported = ModelEncoding.GetString(name).Trim();
                if (reported.Length == 0 || reported.Any(char.IsControl)) return null;
                if (reported.StartsWith("Logitech ", StringComparison.OrdinalIgnoreCase)) reported = reported[9..].Trim();
                if (reported.Length == 0 || reported.Equals("Logitech", StringComparison.OrdinalIgnoreCase) ||
                    reported.Equals("Wireless Keyboard", StringComparison.OrdinalIgnoreCase) ||
                    reported.Equals("Keyboard", StringComparison.OrdinalIgnoreCase) ||
                    reported.EndsWith(" Receiver", StringComparison.OrdinalIgnoreCase)) return null;
                return "Logitech " + reported;
            }
            catch (DecoderFallbackException) { return null; }
        }
        ReferenceBatteryProtocol.Reading Battery(byte slot)
        {
            foreach (var pair in new[] { (Id:(ushort)0x1004,Function:(byte)1), (Id:(ushort)0x1000,Function:(byte)0) })
            {
                byte index = Feature(slot,pair.Id);
                if (index == 0) continue;
                var b = Call(slot, index, pair.Function, false);
                if (b == null || b.Length < (pair.Id == 0x1004 ? 4 : 3) ||
                    b[0] is < 1 or > 100 || b[2] > 4) continue;
                return Value(b[0],b[2] is 1 or 2 or 4);
            }
            return ReferenceBatteryProtocol.Reading.Failed("No supported HID++ keyboard battery feature");
        }
        ReferenceBatteryProtocol.Reading found = null;
        int keyboards = 0;
        for (byte slot = 1; slot <= 6; slot++)
        {
            byte marker = (byte)Random.Shared.Next(1,256);
            var ping = Exchange(CreateRequest(slot, RootFeatureIndex, 1, [0, 0, marker]), false, out bool legacyProtocol);
            if (ping == null || ping.Length < 3 || ping[0] < 2 || ping[2] != marker)
            {
                if (!pairingRegisters || !legacyProtocol || ReadPairing(slot, true) is not { } paired) continue;
                keyboards++;
                var firstLegacy = LegacyBattery(slot);
                var latest = firstLegacy == null ? null : LegacyBattery(slot);
                if (latest != null && ReadPairing(slot, true) == paired)
                    found = latest with { Model = "Logitech " + paired.Model.Name, Identity = slot + ":" + paired.Identity };
                continue;
            }
            byte kindFeature = Feature(slot, DeviceNameFeature);
            var kind = kindFeature == 0 ? null : Call(slot, kindFeature, 2, false);
            if (kind == null || kind.Length == 0 || kind[0] != 0) continue;
            keyboards++;
            byte identityFeature = Feature(slot,DeviceIdentityFeature);
            var identity = identityFeature == 0 ? null : Call(slot, identityFeature, 0, true);
            if (identity == null || identity.Length < 5) continue;
            // 名称和两次电量均来自同一个配对槽，读取结束后再次核对设备身份。
            string model = Model(slot, kindFeature);
            var pairing = model == null && pairingRegisters ? ReadPairing(slot, false) : null;
            if (pairing != null) model = "Logitech " + pairing.Model.Name;
            if (model == null) continue;
            var first = Battery(slot);
            var second = Battery(slot);
            var after = Call(slot, identityFeature, 0, true);
            if (after == null || !identity.AsSpan().SequenceEqual(after) ||
                pairing != null && ReadPairing(slot, false) != pairing) continue;
            if (first.Level < 0 || second.Level < 0) continue;
            found = second with { Model = model, Identity =
                slot + ":" + Convert.ToHexString(identity) };
        }
        Require(keyboards == 1 && found != null,"HID++ requires one confirmed keyboard child with fresh battery");
        return found;
    }
}
