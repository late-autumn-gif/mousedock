using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MouseDock.Models;
using static MouseDock.Services.Detection.ExpansionFacts;

namespace MouseDock.Services.Detection;

internal static class AdditionalPeripheralPower
{
    internal const string Compx = "CompXPeripheralPower";
    internal const string Cherry = "CherryMxWirelessPower";
    internal const string Sonix = "SonixKeyboardPower";
    internal const string Gsky = "GskyKeyboardPower";
    internal const string RequestStage = "peripheral-power-request";
    internal const string ResponseStage = "peripheral-power-response";
    internal const int ReplyMs = 700;
    private const int TransactionMs = 3000;

    internal sealed record Profile(ushort Vid, ushort Pid, string Model, string Family, bool Wired = false,
        int? Interface = null, bool ChargingConfirmed = false, string Product = null)
    {
        internal DeviceKind Kind => Family == Compx ? DeviceKind.Mouse : DeviceKind.Keyboard;
        internal string Reader => "Extra" + Kind + ":" + Family;
        internal bool Unnumbered => Family is Sonix or Gsky;
        internal bool MatchesProduct(string product) => Product == null || Name(product) == Name(Product);
        internal byte Report => Family == Compx ? (byte)8 : Family == Cherry ? (byte)4 : (byte)0;
        internal int Output => Family == Compx ? 17 : Family == Cherry ? 64 : 33;
        internal int Input => Unnumbered ? Output - 1 : Output;
        internal int Exchanges => Family == Compx && !Wired ? 3 : 2;

        internal bool Matches(string label, ushort page, ushort usage, int input, int output, int feature) =>
            input == Output && output == Output &&
            (!Interface.HasValue || label == $"MI_{Interface:X2}" ||
                label?.StartsWith($"MI_{Interface:X2}/COL_", StringComparison.Ordinal) == true) &&
            Family switch
            {
                Compx => page == 0xFF02 && usage == 2 && feature == 0,
                Cherry => page == 0xFF1C && usage == 0x92,
                Sonix or Gsky => page == 0xFF60 && usage == 0x61,
                _ => false
            };

        internal bool Matches(HidDiscovery.VendorCollectionInfo channel)
        {
            if (channel?.Path == null || channel.Vid != Vid || channel.Pid != Pid || !MatchesProduct(channel.Product)) return false;
            HidInventory.ParsePath(channel.Path, out _, out _, out string label);
            return Matches(label, channel.UsagePage, channel.Usage, channel.Input, channel.Output, channel.Feature);
        }
    }

    private static readonly Profile[] Profiles =
    [
        new(0x3554, 0xF5CC, "Force One Phantom PRO", Compx, Interface: 1, ChargingConfirmed: true),
        new(0x3554, 0xF5CA, "Force One Phantom PRO", Compx, Wired: true, Interface: 1, ChargingConfirmed: true),
        new(0x3554, 0xFB50, "VGN DragonFly F1 SE", Compx, Interface: 1, ChargingConfirmed: true),
        new(0x3554, 0xFB49, "VGN DragonFly F2 Ultra+", Compx, Interface: 1),
        new(0x3554, 0xF575, "GravaStar Mercury X", Compx, Interface: 1),
        new(0x3554, 0xF52D, "ARDOR GAMING Phantom Pro V2", Compx, Interface: 1),
        new(0x046A, 0x00EA, "CHERRY MX 3.0S Wireless", Cherry),
        new(0x046A, 0x00E3, "CHERRY MX 3.0S Wireless", Cherry, Wired: true),
        new(0x046A, 0x01DB, "CHERRY XTRFY MX 8.3 TKL Wireless", Cherry),
        new(0x046A, 0x01DA, "CHERRY XTRFY MX 8.3 TKL Wireless", Cherry, Wired: true),
        new(0x342D, 0xE489, "EPOMAKER Galaxy100", Sonix, Interface: 2),
        new(0x19F5, 0x3245, "NuPhy Air75 V2", Sonix),
        new(0x19F5, 0x32F5, "NuPhy Halo75 V2", Sonix),
        new(0x3554, 0xFB2A, "Akko Pulse01", Compx, Interface: 1),
        new(0x3554, 0xF5A2, "玄派 玄熊猫 P1", Compx, Interface: 1),
        new(0x3554, 0xF54F, "雷神 ML6 PRO", Compx, Interface: 1),
        new(0x3554, 0xF5E1, "IROK HE3", Compx, Interface: 1),
        new(0x3554, 0xFB5A, "Red Square Kiro", Compx, Interface: 1),
        new(0x3554, 0xF5C4, "ARDOR GAMING Phantom Pro", Compx, Interface: 1),
        new(0x391D, 0x1005, "VGN Dragonfly 3 Master+", Compx, Wired: true, Interface: 1),
        new(0x3554, 0xF520, "Teevolution Terra Pro", Compx),
        new(0x260D, 0x1114, "Zenith Pro", Compx),
        new(0x3299, 0x00A7, "ENDORFY LIV Plus Wireless", Compx),
        new(0x342D, 0xE479, "EPOMAKER P75", Sonix),
        new(0x342D, 0xE471, "EPOMAKER TIDE 75", Sonix),
        new(0x342D, 0xE4BC, "Redragon Arlokks K742B", Sonix),
        new(0x342D, 0xE485, "Royal Kludge R75", Sonix),
        new(0x342D, 0xE537, "WEIKAV MAX102", Sonix),
        new(0x0DB0, 0x8A8F, "MSI FORGE GK600 TKL WIRELESS", Sonix),
        new(0x36B0, 0x3122, "CIDOO QK104 PRO", Sonix),
        new(0x388D, 0x0003, "Lofree Flow2", Sonix),
        new(0x36B0, 0x3035, "CIDOO QK61", Sonix),
        new(0x046A, 0x01C3, "CHERRY XTRFY MX 8.2 TKL Wireless XAGA", Cherry),
        new(0x3554, 0xF57C, "Kysona M600", Compx),
        new(0x3554, 0xF57D, "Kysona M600", Compx, Wired: true),
        new(0x3554, 0xF53E, "Dark Project Nexus", Compx),
        new(0x3554, 0xF539, "ARDOR GAMING Alpha", Compx),
        new(0x3554, 0xF567, "AJAZZ AJ199 4K", Compx, Interface: 1),
        new(0x3554, 0xFB16, "Lofree Hypace", Compx, ChargingConfirmed: true),
        new(0x3554, 0xFB14, "Lofree Hypace", Compx, Wired: true),
        new(0x3554, 0xFB5C, "Kreo Anzu", Compx),
        new(0x379A, 0x3328, "HATOR Quasar 3 PRO", Compx),
        new(0x379A, 0x0CEC, "HATOR Quasar 3 Ultra", Compx),
        new(0x379A, 0x3319, "HATOR Quasar 3 Ultima", Compx),
        new(0x260D, 0x1115, "DAREU A950 PRO", Compx, Interface: 1),
        new(0x6D66, 0x8572, "Meletrix Zoom64", Sonix),
        new(0x342D, 0xE407, "Lucky65 V2", Sonix),
        new(0x362D, 0xD028, "SKN Qinglong", Sonix),
        new(0x55D4, 0x0664, "W-SOFLE", Sonix),
        new(0xFFFE, 0x0047, "Vortex NS75", Sonix),
        new(0x373B, 0x1193, "REKT Hiro 60", Sonix),
        new(0x342D, 0xEA80, "IO Custom 68", Sonix),
        new(0x373B, 0x111F, "ATK A87 Pro", Sonix),
        new(0x373B, 0x1151, "ATK A98 Pro", Sonix),
        new(0x373B, 0x11FF, "ATK YOGO 75 PRO", Sonix),
        new(0x379A, 0x3901, "HATOR Pulsar 3 Ultra", Compx),
        new(0x379A, 0x3904, "HATOR Pulsar 3 PRO", Compx),
        new(0x379A, 0x0CF0, "HATOR Quasar 3WL", Compx),
        new(0x260D, 0x1156, "DAREU CM610 MAX", Compx),
        new(0x260D, 0x1261, "DAREU AE6 V2", Compx),
        new(0x260D, 0x1154, "DAREU A950 Wing", Compx),
        new(0x3554, 0xF514, "AJAZZ AJ179 V2", Compx),
        new(0x3554, 0xF548, "GravaStar Mercury M1 Pro", Compx),
        new(0x3662, 0x2012, "Pwnage Symm 3", Compx),
        new(0x3554, 0xFB4A, "VGN UFO Pro", Compx),
        new(0x342D, 0xE4C2, "MonsGeek M1 V5 VIA", Sonix),
        new(0x0DB0, 0x0CA0, "MSI FORGE TKL W FRIEREN EDITION", Sonix),
        new(0x36B0, 0x30BD, "Essential75", Sonix),
        new(0x342D, 0xE49F, "Spade65", Sonix),
        new(0xFFFE, 0x003D, "CM81 Zeno", Sonix),
        new(0x373B, 0x1053, "ATK MAD60", Sonix),
        new(0x6D66, 0x8888, "Meletrix Zoom75", Sonix),
        new(0x362D, 0xD107, "JZM5", Sonix),
        new(0x046A, 0x01CF, "CHERRY MX 3.0S Wireless Pokémon Edition", Cherry),
        new(0x342D, 0xE411, "Dark Project ALU87A Onionite", Gsky, Product: "ONIONITE87_2.4G")
    ];

    internal static Profile Find(ushort vid, ushort pid) => Array.Find(Profiles, p => p.Vid == vid && p.Pid == pid);
    internal static bool IsReader(string reader) => reader is "ExtraMouse:" + Compx or
        "ExtraKeyboard:" + Cherry or "ExtraKeyboard:" + Sonix or "ExtraKeyboard:" + Gsky;

    internal static HidDiscovery.VendorCollectionInfo SelectChannel(Profile profile, string instance,
        IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels)
    {
        if (string.IsNullOrEmpty(instance) || channels == null) return null;
        var matches = channels.Where(c => profile.Matches(c) &&
            InstanceScope.MatchesUsbInstance(instance, c.Path, c.Vid, c.Pid)).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    internal static bool MatchesReports(Profile profile, ExpansionHidMetadata metadata) =>
        metadata.HasInput(profile.Report, profile.Input) &&
        metadata.HasOutput(profile.Report, profile.Unnumbered ? profile.Input : profile.Output);

    internal static ReferenceBatteryProtocol.Reading ReadDevice(ushort vid, ushort pid, string product,
        IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels, BatteryReplay.Trace trace)
    {
        string instance = InstanceScope.Current;
        if (Find(vid, pid) is not { } profile || SelectChannel(profile, instance, channels) is not { } channel)
            return ReferenceBatteryProtocol.Reading.Failed("Missing or ambiguous battery collection");

        return ReferenceQueryGate.Run(channel.Path, () =>
        {
            using var link = new VendorProtocol.ExpansionHidLink(new(profile.Family, profile.Matches,
                (_, metadata) => Require(MatchesReports(profile, metadata), "Battery report descriptor mismatch"),
                UnnumberedInput: profile.Unnumbered, OutputAllowed: request => QueryAllowed(profile, request)), channel, trace);
            return ReadWire(profile, new ExpansionWire(link, profile.Input, profile.Output, budget: TransactionMs), trace);
        }, TransactionMs + 300);
    }

    internal static byte[] Request(Profile profile, bool status = false)
    {
        if (profile.Family == Compx) return CompxMouseBattery.CreateCommand(status ? (byte)3 : (byte)4);
        if (profile.Family == Cherry) return Packet(64, 4, 0x72, 0, 0x1A, 3, 0, 0, 0x55);
        if (profile.Family == Gsky) return Packet(33, 0, 5, 1, 1, 0x0A, 7, 0x8B);
        var query = Packet(33, 0, 0x20, 1);
        query[^1] = 0x21;
        return query;
    }

    internal static bool QueryAllowed(Profile profile, byte[] packet) =>
        packet.AsSpan().SequenceEqual(Request(profile)) ||
        profile.Family == Compx && !profile.Wired && packet.AsSpan().SequenceEqual(Request(profile, status: true));

    internal static ReferenceBatteryProtocol.Reading ReadWire(Profile profile, ExpansionWire wire, BatteryReplay.Trace trace)
    {
        try
        {
            return Read(profile, (request, accepts) =>
            {
                wire.Drain();
                wire.Send(request);
                trace?.Add(RequestStage, true, raw: request, keep: true);
                var raw = wire.Wait(accepts, ReplyMs);
                trace?.Add(ResponseStage, true, raw: Redact(profile, request, raw), keep: true);
                return raw;
            });
        }
        catch (IOException)
        {
            trace?.Add("peripheral-power-deadline", false);
            return ReferenceBatteryProtocol.Reading.Failed("Fresh matching battery response not received");
        }
    }

    internal static ReferenceBatteryProtocol.Reading Read(Profile profile,
        Func<byte[], Func<byte[], bool>, byte[]> exchange)
    {
        bool IsLinked()
        {
            // 08/03 可附带配对地址。这里只使用在线标志，诊断里不保留地址。
            var raw = exchange(Request(profile, status: true), r => CompxPairedMouseProtocol.DecodeLink(r).HasValue);
            return CompxPairedMouseProtocol.DecodeLink(raw) == true;
        }

        ReferenceBatteryProtocol.Reading Poll()
        {
            var query = Request(profile);
            return Decode(profile, exchange(query, r => Decode(profile, r) != null));
        }

        // 接收器在电源关闭时仍会枚举。电量读数前后都需要鼠标无线链路在线。
        if (profile.Family == Compx && !profile.Wired)
        {
            if (!IsLinked()) return new(-1, false, false, ReferenceBatteryProtocol.State.Sleep, "Mouse link unavailable");
            var reading = Poll();
            if (reading != null && IsLinked()) return reading;
        }
        else if (Poll() != null && Poll() is { } latest) return latest;

        return ReferenceBatteryProtocol.Reading.Failed("Battery response or peripheral link unavailable");
    }

    internal static ReferenceBatteryProtocol.Reading Decode(Profile profile, byte[] raw)
    {
        if (raw?.Length != profile.Input) return null;
        int level;
        bool? charging = null;
        switch (profile.Family)
        {
            case Compx:
                if (raw[2] != 0 || raw[3] != 0 || raw[4] != 0 || raw[5] is < 2 or > 10 ||
                    !CompxMouseBattery.TryRead(raw, out level, out _) || raw[7] > 1) return null;
                // 拒绝无电压且未充电的全零占位值，保留带真实电压的低电量读数。
                if (level == 0 && raw[7] == 0 && ((raw[8] << 8) | raw[9]) is not (>= 2500 and <= 5000)) return null;
                if (profile.ChargingConfirmed) charging = raw[7] == 1;
                break;
            case Cherry:
                if (!raw.AsSpan(0, 8).SequenceEqual(Request(profile).AsSpan(0, 8)) || raw[9] > 1) return null;
                level = raw[8];
                if (level == 0 && (!profile.Wired || raw[9] == 0)) return null;
                // 该位表示接入 USB 电源。接入电源也可能是在满电维持状态。
                if (raw[9] == 0) charging = false;
                break;
            case Gsky:
                if (raw is not [5, 0xA1, 1, 0x0A, 7, 0x8B, ..] || raw[8] == 0) return null;
                level = raw[8];
                break;
            case Sonix:
                if (raw[0] != 0x20 || raw[1] != 1 || raw[2] != 0 || raw[3] == 0) return null;
                level = raw[3];
                break;
            default:
                return null;
        }

        return level <= 100 ? Value(level, charging, "Battery response") with
        {
            Model = profile.Model,
            MouseTypeConfirmed = profile.Kind == DeviceKind.Mouse
        } : null;
    }

    private static byte[] Redact(Profile profile, byte[] request, byte[] raw)
    {
        if (profile.Family == Gsky) return PassiveBatteryNotifications.Mask(raw, 0, 1, 2, 3, 4, 5, 8);
        int publicLength = profile.Family == Sonix ? 4 :
            profile.Family == Compx && request[1] == 3 ? 7 : 10;
        var masked = new byte[raw.Length];
        raw.AsSpan(0, publicLength).CopyTo(masked);
        if (profile.Family == Compx) masked[^1] = CompxMouseBattery.ChecksumFor(masked.AsSpan(0, masked.Length - 1));
        return masked;
    }
}
