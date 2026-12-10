using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static MouseDock.Services.Detection.ExpansionFacts;
using Reading = MouseDock.Services.Detection.ReferenceBatteryProtocol.Reading;
using State = MouseDock.Services.Detection.ReferenceBatteryProtocol.State;

namespace MouseDock.Services.Detection;

internal static partial class HeadsetReceiverPower
{
    internal sealed record Profile(ushort Vid, ushort Pid, string Family, string Model, string Transport,
        ushort? Page, ushort Usage, string Interface, int? Input, int? Output, int? Feature,
        byte? InputId = null, byte? OutputId = null, byte? FeatureId = null, string Product = null,
        RadioProtocol Radio = RadioProtocol.None)
    {
        internal string Reader => "ExtraHeadset:" + Family;
        internal bool IsJblV3 => Vid == 0x0ECB && FeatureId == 0x88;
        internal bool IsRaceExpansion => Family is "SkullcandyPlyr" or "SkullcandyCrusherPlyr720" or "EndorfyViro" or "AkgN9Hybrid";
        internal bool IsJbl => Vid == 0x0ECB && FeatureId == JblBattery;
        internal bool IsStrixGo => Family is "RogStrixGo24" or "RogStrixGo24ElectroPunk";
        internal bool IsRazerStatus => Family is Nari or Barracuda2021 or NariEssential;
        internal bool UsesStatusExchange => IsRazerStatus || Family is Scape or G321 or G325 or AulaA7;
        internal bool MatchesProduct(string product) => Product == null || Name(product) == Name(Product);

        internal bool Matches(string label, string product, ushort page, ushort usage, int input, int output, int feature) =>
            (!Page.HasValue || (page, usage) == (Page.Value, Usage) || IsJblV3 && page == Page.Value ||
                (Radio == RadioProtocol.AstroGen3 || Radio == RadioProtocol.AstroGen4 && Pid is 0x002A or 0x002D) &&
                    (page, usage) == ((ushort)0xFF31, Usage)) &&
            (!IsJbl || feature is >= 2 and <= 65) &&
            (!IsJblV3 || input is >= 16 and <= 65 && feature is >= 11 and <= 65) &&
            MatchesProduct(product) &&
            (!Input.HasValue || Input == input) && (!Output.HasValue || Output == output) &&
            (!Feature.HasValue || Feature == feature) &&
            (Interface == null || label == Interface || label?.StartsWith(Interface + "/COL_", StringComparison.Ordinal) == true);

        internal bool HasReports(IReadOnlySet<byte> input, IReadOnlySet<byte> output, IReadOnlySet<byte> feature) =>
            (!InputId.HasValue || input.Contains(InputId.Value)) &&
            (!OutputId.HasValue || output.Contains(OutputId.Value)) &&
            (!FeatureId.HasValue || feature.Contains(FeatureId.Value)) &&
            (!IsJbl || feature.Contains(JblLink));
    }

    private static readonly Profile[] Profiles =
    [
        new(0x413C, 0xA515, "AlienwareAw920H", "Alienware AW920H", "2.4G",
            0xFF13, 1, "MI_05", 62, 62, null, InputId: 0x07, OutputId: 0x06),
        new(0x3329, 0x4B1A, "AudezeMaxwellUsb", "Audeze Maxwell", "USB",
            0xFF13, 1, null, 62, 62, null, InputId: 0x07, OutputId: 0x06, Product: "Audeze Maxwell Headset"),
        new(0x3329, 0x4B19, "AudezeMaxwell", "Audeze Maxwell", "2.4G",
            0xFF13, 1, null, 62, 62, null, InputId: 0x07, OutputId: 0x06, Product: "Audeze Maxwell HID"),
        new(0x3329, 0x4B18, "AudezeMaxwellXbox", "Audeze Maxwell (Xbox)", "2.4G",
            0xFF13, 1, null, 62, 62, null, InputId: 0x07, OutputId: 0x06, Product: "Audeze Maxwell HID"),
        new(0x3329, 0x4B29, "AudezeMaxwell2", "Audeze Maxwell 2", "2.4G",
            0xFF13, 1, null, 62, 62, null, InputId: 0x07, OutputId: 0x06, Product: "Audeze Maxwell 2 HID"),
        new(0x3329, 0x4B28, "AudezeMaxwell2Xbox", "Audeze Maxwell 2 (Xbox)", "2.4G",
            0xFF13, 1, null, 62, 62, null, InputId: 0x07, OutputId: 0x06, Product: "Audeze Maxwell 2 HID"),
        new(0x0B05, 0x18D6, "RogStrixGo24", "ROG Strix Go 2.4", "2.4G",
            0xFF00, 1, "MI_03", null, null, 64, FeatureId: 0xFF),
        new(0x0B05, 0x194F, "RogStrixGo24ElectroPunk", "ROG Strix Go 2.4 Electro Punk", "2.4G",
            0xFF00, 1, "MI_03", null, null, 64, FeatureId: 0xFF),
        new(0x3142, 0x00C3, "FifineHt6", "FIFINE HT6 Wireless", "2.4G",
            0xFF90, 1, null, 64, 64, null, InputId: 0x55, OutputId: 0x55),
        new(0x0ECB, 0x203E, "JblQuantum800", "JBL Quantum 800", "2.4G",
            0xFF00, 1, "MI_05", null, null, 64, FeatureId: 0x49),
        new(0x17EF, 0xA07D, "LenovoVoip", "Lenovo Wireless VoIP Headset", "USB 接收器",
            0xFF07, 0x0222, "MI_03", 61, null, 61, InputId: 0x27, FeatureId: 0x24),
        new(0x0ECB, 0x206B, "JblQuantum350", "JBL Quantum 350 Wireless", "2.4G",
            0x0001, 0, "MI_03", null, null, null, FeatureId: JblBattery),
        new(0x0ECB, 0x2115, "JblQuantum360", "JBL Quantum 360 Wireless", "2.4G",
            0x0001, 0, "MI_05", null, null, null, FeatureId: JblBattery),
        new(0x0ECB, 0x205C, "JblQuantum610", "JBL Quantum 610 Wireless", "2.4G",
            null, 0, "MI_05", null, null, null, FeatureId: JblBattery),
        new(0x0ECB, 0x2069, "JblQuantum810", "JBL Quantum 810 Wireless", "2.4G",
            null, 0, "MI_05", null, null, null, FeatureId: JblBattery),
        new(0x36BC, 0x0001, Scape, "Fractal Scape", "2.4G",
            0xFF00, 1, null, 64, 64, null, InputId: 0x02, OutputId: 0x02),
        new(0x046D, 0x0B39, G321, "Logitech G321 LIGHTSPEED", "2.4G",
            0xFF00, 0x0212, "MI_03/COL_02", 61, null, 67, InputId: 0x27, FeatureId: 0x24),
        new(0x046D, 0x0B21, G325, "Logitech G325 LIGHTSPEED", "2.4G",
            0xFFA0, 1, "MI_03", 64, 64, null, InputId: 0x50, OutputId: 0x50),
        new(0x38A6, 0x0001, AulaA7, "AULA A7 Pro", "2.4G",
            0xFF90, 1, "MI_00", 64, 64, null, InputId: 0x55, OutputId: 0x55, Product: "AULA-A7Pro"),
        new(0x1532, 0x051C, Nari, "Razer Nari", "2.4G",
            0xFF00, 1, "MI_05", null, null, 64, FeatureId: 0xFF),
        new(0x1532, 0x0536, Barracuda2021, "Razer Barracuda X (2021)", "2.4G",
            0xFF00, 1, null, null, null, 64, FeatureId: 0xFF),
        new(0x1532, 0x051E, NariEssential, "Razer Nari Essential", "2.4G",
            0xFF00, 1, null, null, null, 64, FeatureId: 0xFF),
        new(0x046D, 0x0AF7, "LogitechGProX2", "Logitech G PRO X 2 LIGHTSPEED", "2.4G",
            0xFFA0, 1, "MI_03", 64, 64, null, InputId: 0x51, OutputId: 0x51, Radio: RadioProtocol.Centurion),
        new(0x046D, 0x0B18, "LogitechG522", "Logitech G522 LIGHTSPEED", "2.4G",
            0xFFA0, 1, "MI_03", 64, 64, null, InputId: 0x50, OutputId: 0x50, Radio: RadioProtocol.Centurion),
        new(0x046D, 0x0B35, "LogitechAstroA20X", "Logitech ASTRO A20 X", "2.4G",
            0xFFA0, 1, "MI_05", 64, 64, null, InputId: 0x50, OutputId: 0x50, Radio: RadioProtocol.Centurion),
        new(0x9886, 0x002C, "AstroA50Gen4", "ASTRO A50 Gen 4", "USB 基座",
            0xFF32, 0x74, null, 64, 64, null, InputId: 0x02, OutputId: 0x02, Radio: RadioProtocol.AstroGen4),
        new(0x9886, 0x0015, "AstroA50Gen3", "ASTRO A50 Gen 3", "USB 基座",
            0xFF32, 0x74, null, 64, 64, null, InputId: 0x02, OutputId: 0x02, Radio: RadioProtocol.AstroGen3),
        AstroBase(0x002A, false), AstroBase(0x002D, false),
        AstroBase(0x0014, true), AstroBase(0x0018, true), AstroBase(0x001D, true), AstroBase(0x0026, true),
        new(0x1532, 0x056C, "RazerKrakenV4", "Razer Kraken V4", "2.4G",
            0xFF14, 1, null, 64, 64, null, InputId: 0x02, OutputId: 0x02, Radio: RadioProtocol.Kraken),
        new(0x1532, 0x057D, "RazerBlackSharkV3X", "Razer BlackShark V3 X HyperSpeed", "2.4G",
            null, 0, "MI_00", null, null, 64, FeatureId: 0x07, Radio: RadioProtocol.BlackSharkV3X),
        new(0x1532, 0x057C, "RazerBlackSharkV3XUsb", "Razer BlackShark V3 X HyperSpeed", "USB",
            0xFF82, 1, "MI_00", null, null, 64, FeatureId: 0x07, Radio: RadioProtocol.BlackSharkV3X),
        new(0x3654, 0x6901, "DarkrimShadow", "DARKRIM SHADOW", "2.4G",
            0xFF02, 2, "MI_03", 65, 65, null, InputId: 0, OutputId: 0, Radio: RadioProtocol.Darkrim)
    ];

    private static Profile AstroBase(ushort pid, bool gen3) => new(0x9886, pid, gen3 ? "AstroA50Gen3" : "AstroA50Gen4",
        gen3 ? "ASTRO A50 Gen 3" : "ASTRO A50 Gen 4", "USB 基座",
        0xFF32, 0x74, null, 64, 64, null, InputId: 0x02, OutputId: 0x02,
        Radio: gen3 ? RadioProtocol.AstroGen3 : RadioProtocol.AstroGen4);

    internal const string RequestStage = "receiver-power-request";
    internal const string ResponseStage = "receiver-power-response";
    private const int WireBudgetMs = 1900;
    internal const byte JblLink = 0x68;
    internal const byte JblBattery = 0x49;

    internal static Profile Find(ushort vid, ushort pid) => Array.Find(Profiles, p => (p.Vid, p.Pid) == (vid, pid)) ??
        Array.Find(ReceiverAdditions, p => (p.Vid, p.Pid) == (vid, pid));
    internal static Profile FindReader(string reader) => Array.Find(Profiles, p => p.Reader == reader) ??
        Array.Find(ReceiverAdditions, p => p.Reader == reader);

    private static bool Matches(Profile profile, HidDiscovery.VendorCollectionInfo channel)
    {
        if (channel?.Path == null || (channel.Vid, channel.Pid) != (profile.Vid, profile.Pid)) return false;
        HidInventory.ParsePath(channel.Path, out _, out _, out string label);
        return profile.Matches(label, channel.Product, channel.UsagePage, channel.Usage, channel.Input, channel.Output, channel.Feature);
    }

    internal static HidDiscovery.VendorCollectionInfo SelectChannel(Profile profile, string instance,
        IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels)
    {
        if (profile == null || string.IsNullOrEmpty(instance) || channels == null) return null;
        var matches = channels.Where(c => Matches(profile, c) &&
            InstanceScope.MatchesUsbInstance(instance, c.Path, profile.Vid, profile.Pid)).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    internal static Reading ReadDevice(ushort vid, ushort pid, string product,
        IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels, BatteryReplay.Trace trace)
    {
        var profile = Find(vid, pid);
        string instance = InstanceScope.Current;
        if (SelectChannel(profile, instance, channels) is not { } channel)
            return Reading.Failed("Missing or ambiguous USB headset power collection");

        return ReferenceQueryGate.Run(instance + ":" + profile.Family, () =>
        {
            bool unnumbered = profile.Radio == RadioProtocol.Darkrim;
            var rules = new ExpansionHidRules(profile.Family, c => Matches(profile, c),
                (_, metadata) => Require(profile.HasReports(metadata.InputIds, metadata.OutputIds, metadata.FeatureIds),
                    "Required headset battery report IDs are missing"),
                UnnumberedInput: unnumbered,
                OutputAllowed: packet => profile.Radio != RadioProtocol.None ? IsRadioQuery(profile, packet) :
                    profile.OutputId.HasValue && packet.AsSpan().SequenceEqual(Request(profile)),
                FeatureOnly: profile.IsJbl || profile.IsRazerStatus || profile.IsStrixGo || profile.Radio == RadioProtocol.BlackSharkV3X);
            using var link = new VendorProtocol.ExpansionHidLink(rules, channel, trace);
            return Read(new(link, unnumbered ? channel.Input - 1 : channel.Input, channel.Output, channel.Feature,
                budget: profile.Radio == RadioProtocol.None ? WireBudgetMs : RadioBudgetMs), profile, trace);
        }, (profile.Radio == RadioProtocol.None ? WireBudgetMs : RadioBudgetMs) + 300);
    }

    internal static byte[] Request(Profile profile) => profile.Family switch
    {
        "AlienwareAw920H" => Packet(62, 0x06, 0xC0, 0x0A),
        _ when profile.IsRaceExpansion || profile.Family.StartsWith("AudezeMaxwell", StringComparison.Ordinal) => Packet(62, 0x06, 0x07, 0x80, 0x05, 0x5A, 0x03, 0x00, 0xD6, 0x0C, 0x00),
        "FifineHt6" => Packet(64, 0x55, 0x65, 0x01, 0x00),
        "LenovoVoip" => Packet(61, 0x24, 0x01),
        _ when profile.IsStrixGo => Packet(64, 0xFF, 8, 0, 0xFD, 4, 0x12, 0xF1, 3, 0x52, 1),
        _ => StatusRequest(profile)
    };

    internal static Reading Read(ExpansionWire wire, Profile profile, BatteryReplay.Trace trace)
    {
        if (profile.Radio != RadioProtocol.None) return ReadRadio(wire, profile, trace);
        if (profile.IsJbl) return ReadJbl(wire, profile, trace);
        if (profile.IsJblV3) return ReadJblV3(wire, profile, trace);
        if (profile.IsRaceExpansion) return ReadRaceExpansion(wire, profile, trace);
        if (profile.UsesStatusExchange) return ReadStatus(wire, profile, trace);
        if (profile.IsStrixGo) return ReadStrixGo(wire, profile, trace);

        byte[] request = Request(profile);
        if (profile.Family.StartsWith("AudezeMaxwell", StringComparison.Ordinal)) return ReadMaxwell(wire, profile, request, trace);
        if (profile.Family == "AlienwareAw920H") return ReadAlienware(wire, profile, request, trace);

        wire.Drain();
        if (profile.Family == "LenovoVoip")
            Require(wire.Feature == request.Length && wire.Link.SetFeature(request), "Lenovo battery query could not be sent");
        else wire.Send(request);
        trace?.Add(RequestStage, true, raw: request, keep: true);

        var reply = wire.Wait(b => b.Length == wire.Input && (profile.Family == "LenovoVoip"
            ? b is [0x27, 0x01, ..]
            : (b is [0x55, 0x65 or 0x0A, ..] || b is [0x55, _, _, 0x1A, ..]) &&
                !b.AsSpan().SequenceEqual(request)), 1100);
        var sample = reply.AsSpan(0, profile.Family == "LenovoVoip" ? 8 : 4).ToArray();
        trace?.Add(ResponseStage, true, raw: sample, keep: true);
        return Decode(profile, sample) ?? Reading.Failed("Invalid headset power response");
    }

    private static Reading ReadJbl(ExpansionWire wire, Profile profile, BatteryReplay.Trace trace)
    {
        byte? Get(byte id)
        {
            wire.CheckTime();
            trace?.Add(RequestStage, true, raw: [id], keep: true);
            byte[] reply = wire.Link.GetFeature(id, wire.Feature);
            wire.CheckTime();
            if (reply == null || reply.Length != wire.Feature || reply.Length < 2 || reply[0] != id) return null;
            trace?.Add(ResponseStage, true, raw: reply[..2], keep: true);
            return reply[1];
        }
        var link = Get(JblLink);
        if (link == 0) return Offline("JBL wireless link inactive");
        if (link != 1) return Reading.Failed("JBL wireless link unknown");
        byte? level = Get(JblBattery);
        if (level is not (<= 100)) return Reading.Failed("Invalid JBL battery data");
        return Get(JblLink) switch
        {
            1 => WithModel(profile, level.Value),
            0 => Offline("JBL wireless link lost during read"),
            _ => Reading.Failed("JBL wireless link could not be rechecked")
        };
    }

    private static Reading ReadAlienware(ExpansionWire wire, Profile profile, byte[] request, BatteryReplay.Trace trace)
    {
        Require(wire.Link is IExpansionInputReport, "Alienware current input report unavailable");
        wire.Send(request, setOutput: true);
        trace?.Add(RequestStage, true, raw: request, keep: true);
        for (int i = 0; i < 12; i++)
        {
            wire.Link.Delay(i == 0 ? 20 : 15);
            wire.CheckTime();
            var reply = ((IExpansionInputReport)wire.Link).GetInputReport(0x07);
            wire.CheckTime();
            if (reply is not { Length: 62 } || Decode(profile, reply.AsSpan(0, 14)) is not { } reading) continue;
            trace?.Add(ResponseStage, true, raw: reply[..14], keep: true);
            return reading;
        }
        return Reading.Failed("No checksum-valid Alienware battery response");
    }

    internal static Reading Decode(Profile profile, ReadOnlySpan<byte> sample)
    {
        if (profile.IsJblV3) return DecodeJblV3(profile, sample);
        if (profile.IsRaceExpansion) return DecodeRaceExpansion(profile, sample);
        switch (profile.Family)
        {
            case "AlienwareAw920H":
                if (sample is not [0x07, 0xC0, 0x0A, 0x09, ..] || sample.Length != 14 ||
                    sample[6] is 0 or > 100 || sample[8] > 1) break;
                byte xor = 0;
                foreach (byte field in sample[3..13]) xor ^= field;
                int level = sample[sample[8] == 1 ? 11 : 6];
                if (xor == sample[13] && level <= 100)
                    return WithModel(profile, level, sample[7] <= 1 ? sample[7] == 1 : null);
                break;
            case "FifineHt6":
                if (sample is [0x55, 0x0A, _, _] || sample is [0x55, _, _, 0x1A])
                    return Offline("FIFINE HT6 wireless link inactive");
                if (sample is [0x55, 0x65, <= 100, _])
                    return WithModel(profile, sample[2], sample[3] switch { 2 => false, 3 => true, _ => null });
                break;
            case "LenovoVoip":
                if (sample is not [0x27, 0x01, _, _, _, _, _, _]) break;
                if (sample[2] != 0) return Offline("Lenovo wireless link inactive");
                if (sample[7] <= 100) return WithModel(profile, sample[7]);
                break;
            case "AudezeMaxwellUsb":
            case "AudezeMaxwell":
            case "AudezeMaxwellXbox":
            case "AudezeMaxwell2":
            case "AudezeMaxwell2Xbox":
                if (sample is [0x05, 0x5B, 0x03, 0, 0xD6, 0x0C, 0,
                    0x05, 0x5D, 0x05, 0, 0xD6, 0x0C, 0, 0, <= 100])
                    return WithModel(profile, sample[15]);
                break;
        }
        return profile.IsStrixGo ? DecodeStrixGo(profile, sample) :
            profile.UsesStatusExchange ? DecodeStatus(profile, sample) : null;
    }

    internal static Reading WithModel(Profile profile, int level, bool? charging = null) =>
        Value(level, charging) with { Model = profile.Model };

    private static Reading Offline(string reason) => new(-1, false, false, State.Sleep, reason);
}
