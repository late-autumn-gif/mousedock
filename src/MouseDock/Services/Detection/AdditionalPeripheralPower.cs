using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MouseDock.Models;
using static MouseDock.Services.Detection.ExpansionFacts;

namespace MouseDock.Services.Detection;

internal static partial class AdditionalPeripheralPower
{
    internal const string Compx = "CompXPeripheralPower";
    internal const string Cherry = "CherryMxWirelessPower";
    internal const string Sonix = "SonixKeyboardPower";
    internal const string Gsky = "GskyKeyboardPower";
    internal const string RequestStage = "peripheral-power-request";
    internal const string ResponseStage = "peripheral-power-response";
    internal const int ReplyMs = 700;
    private const int TransactionMs = 4800;

    internal sealed record Profile(ushort Vid, ushort Pid, string Model, string Family, bool Wired = false,
        int? Interface = null, bool ChargingConfirmed = false, string Product = null,
        byte Variant = 0, int? ReportLength = null, int? InputLength = null)
    {
        internal DeviceKind Kind => Family switch
        {
            Compx or Kc2 or Sinowealth or RkMg6 or CherryM50 or CoolerMaster or NordicMouse or VgnHubMouse or DareuMouse or HechiMouse or AeroxMouse or XiaomiGamingMouse or Endgame4k or SavageMouse or HyperXMouse or VaxeePower or GWolvesWired or LamzuAuroraWired or AlienwareAw610m => DeviceKind.Mouse,
            Aula55 or Xiberia55 or RazerMediaTek or HecateWired or BragiHeadset or EposWired or G533 or RogHeadset or MchoseTurboHeadset or ArctisLegacy or ArctisNine or XiberiaActions or
                HyperXFlight or HyperXFlightPs or HyperXFlightS or RazerWiredHeadset or JabraLink390 or StingerCore => DeviceKind.Headset,
            _ => DeviceKind.Keyboard
        };
        internal string Reader => "Extra" + Kind + ":" + Family;
        internal bool Unnumbered => Report == 0;
        internal bool FeatureOnly => Family is Sinowealth or RazerBoard or DareuBoard or DareuMouse or SxsPad or XiaomiGamingMouse or RongyuanBoard or Endgame4k or VaxeePower or StingerCore or GWolvesWired or LamzuAuroraWired;
        internal bool FeatureQuery => FeatureOnly || Family == AlienwareBoard;

        internal bool MayFallBackAfter(byte[] request) => HasSonixFallback && request[1] == 0x20;
        internal bool MayOmitResponse(byte[] request) => Family == VaxeePower && request[2] == 0x10;
        internal bool UsesSequence => Family is Evision or SxsPad or JabraLink390;
        internal byte FeatureId => Family switch { DareuBoard or DareuMouse => 0x0A, SxsPad => 6, XiaomiGamingMouse => 5, Endgame4k => 0xA1, VaxeePower => 0x0E, StingerCore => 0xFF, _ => 0 };
        internal bool MatchesProduct(string product) => Product == null ||
            (Family == Evision && Vid == 0x320F && Pid == 0x5055
                ? EvisionProductKey(product) == EvisionProductKey(Product)
                : Name(product) == Name(Product));
        internal byte Report => Family switch
        {
            Compx or LofreeFlowLite => 8, VgnV4Cable => 9, Alumix => 7, Cherry or Evision or CherryK63 => 4, Kc2 => 0xB3, Aula55 or Xiberia55 or MchoseTurboHeadset or XiberiaActions => 0x55,
            CherryM50 => 0xA0, RazerMediaTek or BragiHeadset => 2, HecateWired => 0xE0, EposWired => 1, G533 => 0x11, RogHeadset => 0xCC, HechiMouse => 0x0B, ArctisLegacy or HyperXFlightPs or HyperXFlightS => 6,
            HyperXFlight => 0x21, RazerWiredHeadset => 2, JabraLink390 => 5, _ => 0
        };
        internal byte? AlternateInputReport => Family switch { HechiMouse => 0x0A, HyperXFlightS => 0x0B, _ => null };
        internal bool HasConstantOutput => Family == XiberiaActions;
        internal bool HasSonixFallback => Family == HfdDeviceInfo && Vid == 0x05AC || Family == AjazzWireless && Output == 33;
        internal bool PaddedOutput => Family is HechiMouse or HyperXFlightS;
        internal byte InputReport => Family switch { Kc2 => 0xB4, CherryM50 => 0xA1, BragiHeadset => Variant, _ => Report };
        internal int Output => ReportLength ?? (Family switch
        {
            Compx => 17,
            Sonix or Gsky or Alumix or Ganss => 33,
            NuPhyIo or Semico => 65,
            RainyV2 => 257,
            Sinowealth or RkMg6 or AlienwareBoard or AjazzBoard or RogBoard or DareuBoard or DareuMouse or NordicMouse or VgnHubMouse or AeroxMouse or RongyuanBoard or CorsairK65 or SavageMouse or HyperXMouse => 65,
            CoolerMaster or Urx => 33, RazerBoard => 91, SxsPad => 41,
            _ => 64
        });
        internal int Input => InputLength ?? (Unnumbered && !FeatureOnly ? Output - 1 : Output);
        internal int Exchanges => Family switch
        {
            Compx when !Wired => Variant == 1 ? 4 : 3, CherryK63 => 3, BragiHeadset => 9,
            RazerMediaTek when Variant == 0 => 3, RazerMediaTek or Ganss => 1,
            Sonix when Pid == 0xFEFE => 1,
            RazerBoard => 3, RogHeadset when Variant != CetraStatus => 3,
            Endgame4k or JabraLink390 => 4,
            VaxeePower or StingerCore => 3,
            LofreeFlowLite => 4,
            ArctisLegacy when Variant == Arctis2019 => 3, RazerWiredHeadset => 1,
            AlienwareBoard or AjazzBoard => 1, _ => 2
        };
        internal int WaitMs => Family is Evision or RainyV2 ? 2000 : Family == RogHeadset ? 1200 : Family == GWolvesWired ? 850 : ReplyMs;

        internal bool Matches(string label, ushort page, ushort usage, int input, int output, int feature) =>
            (Family == StingerCore ? feature is 32 or 64 :
                FeatureOnly ? feature == Output : Family == AlienwareBoard ? input == Output && feature == Output :
                Family switch
                {
                    CoolerMaster => input == output && input is 33 or 65,
                    AeroxMouse => input == output && input is 64 or 65,
                    ArctisLegacy => input is 8 or 64 && output is 8 or 64,
                    ArctisNine => input is 13 or 65 && output is 13 or 65,
                    AjazzWireless => input == output && input is 33 or 65,
                    HyperXFlightPs => input == 20 && output is 20 or 52,
                    HyperXFlightS => input is >= 8 and <= 64 && output is >= 16 and <= 64,
                    HechiMouse => (input is 64 or 128) && (output == input || input == 64 && output is 128 or 256),
                    _ => input == Output && output == Output
                }) &&
            (!Interface.HasValue || label == $"MI_{Interface:X2}" ||
                label?.StartsWith($"MI_{Interface:X2}/COL_", StringComparison.Ordinal) == true) &&
            Family switch
            {
                Compx => page == 0xFF02 && usage == 2 && feature == 0,
                Cherry => page == 0xFF1C && usage == 0x92,
                Sonix or Gsky or RainyV2 or Alumix or Ganss => page == 0xFF60 && usage == 0x61,
                Kc2 => page == 0xFFC1 && usage == 1 && feature == 0,
                Evision or CherryK63 => page == 0xFF1C && usage == 0x92,
                NuPhyIo => page == 1 && usage == 0 && feature == 0,
                Semico or HecateWired => page == 0xFF02 && usage == 2,
                Aula55 or MchoseTurboHeadset => page == 0xFF90 && usage == 1,
                Xiberia55 => page is 0xFF90 or 0xFF82 && usage == 1,
                RazerMediaTek => page == 0xFF14 && usage == 1,
                BragiHeadset => page == 0xFF42 && feature == 0,
                EposWired => page == 0xFFFF && usage == 1,
                G533 => page == 0xFF43 && usage == 0x0202,
                Sinowealth => Vid == 0x258A ? page is 0xFFA0 or 0xFFFF : page == 0xFFFF && usage == 0,
                RkMg6 => page == (Wired ? 0xFFF2 : 0xFF00) && usage == 1,
                CherryM50 => page == 0xFFA0 && usage == 2,
                CoolerMaster => page == 0xFF0A && feature == 0,
                Urx => page == 0xFF60 && usage == 0x61,
                RazerBoard => page >= 0xFF00 || page == 1 && usage == 6,
                DareuBoard or DareuMouse => page == 0x000C && usage == 1,
                SxsPad => page == 0xFF01 && usage == 1,
                AlienwareBoard or RogBoard => page == 0xFF00 && usage == 1,
                AjazzBoard => page == 0xFF68 && usage == 0x61,
                NordicMouse => page == 0xFF0A && usage == 1 && feature == 0,
                VgnHubMouse => page == 0xFF01 && usage == 0x10 && feature == 0,
                AulaHfdBoard => page == 0xFF68 && usage == 0x61,
                AjazzWireless or VgnV4Cable => page == 0xFF60 && usage == 0x61 && feature == 0,
                LofreeFlowLite => page == 0xFF02 && usage == 2 && feature == 0,
                RogHeadset => page == 0xFF00 && usage == 1,
                HechiMouse => page == 0xFFA0 && usage == 2,
                AeroxMouse => page == 0xFFC0 && usage == 1 && feature == 0,
                XiaomiGamingMouse => page == 0xFFEF && usage is 0 or 1,
                HfdDeviceInfo => page == (Pid == 0xFEFC ? 0xFF80 : 0xFF60) && usage == (Pid == 0xFEFC ? 1 : 0x61),
                RongyuanBoard => page == 0xFFFF && usage == 2,
                CorsairK65 => page == 0xFF42 && usage == 1 && feature == 0,
                ArctisLegacy => page == 0xFF43 && usage == 0x0202 && feature == 0,
                ArctisNine => page == 0xFF00 && usage == 1 && feature == 0,
                XiberiaActions => page == 0xFF90 && usage == 1,
                HyperXFlight or HyperXFlightPs => page == 0xFF90 && usage == 0x0303,
                HyperXFlightS => page == 0xFF13 && usage == 1,
                RazerWiredHeadset => page == 0xFF14 && usage == 1,
                Endgame4k => page == 0xFF01 && usage == 2,
                SavageMouse => page == 0xFF02 && usage == 1 && feature == 0,
                HyperXMouse or AlienwareAw610m => page == 0xFF00 && usage == 1 && feature == 0,
                JabraLink390 => page == 0xFF00 && usage == 5 && feature == 0,
                VaxeePower => page == 0xFF05 && usage == 1,
                StingerCore => page == 0xFF00 && usage == 1,
                GWolvesWired => page >= 0xFF00,
                LamzuAuroraWired => feature == 65 &&
                    (usage == 1 && page is 0xFFA0 or 0xFFFF && label.Contains("MI_01", StringComparison.OrdinalIgnoreCase) ||
                     usage == 0 && page == 0xFFFF && label.Contains("MI_02", StringComparison.OrdinalIgnoreCase)),
                _ => false
            };

        internal Profile BindReportLength(int output, int input = 0) => Family switch
        {
            HechiMouse or ArctisLegacy or HyperXFlightPs or HyperXFlightS => this with { ReportLength = output, InputLength = input },
            ArctisNine => this with { ReportLength = output, InputLength = input - 1 },
            CoolerMaster or AeroxMouse or AjazzWireless => this with { ReportLength = output },
            _ => this
        };

        internal Profile BindFeatureLength(int feature) =>
            Family == StingerCore ? this with { ReportLength = feature } : this;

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
        new(0x3554, 0xFB0A, "Dark Project Novus", Compx, ChargingConfirmed: true, Product: "Dark Project Novus Receiver"),
        new(0x373B, 0x103F, "VXE MAD R", Compx, Wired: true, Interface: 1, ChargingConfirmed: true, Product: "MAD R"),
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

    internal static Profile Find(ushort vid, ushort pid) =>
        Array.Find(Profiles, p => p.Vid == vid && p.Pid == pid) ??
        Array.Find(NewProfiles, p => p.Vid == vid && p.Pid == pid) ??
        Array.Find(ContinuedProfiles, p => p.Vid == vid && p.Pid == pid) ??
        Array.Find(ExtendedProfiles, p => p.Vid == vid && p.Pid == pid) ??
        Array.Find(SelectedProfiles, p => p.Vid == vid && p.Pid == pid) ??
        Array.Find(ScopedProfiles, p => p.Vid == vid && p.Pid == pid) ??
        Array.Find(ManufacturerProfiles, p => p.Vid == vid && p.Pid == pid) ??
        Array.Find(LamzuAuroraProfiles, p => p.Vid == vid && p.Pid == pid);

    internal static Profile Find(ushort vid, ushort pid, string product) =>
        Array.Find(Profiles, p => p.Vid == vid && p.Pid == pid && p.MatchesProduct(product)) ??
        Array.Find(NewProfiles, p => p.Vid == vid && p.Pid == pid && p.MatchesProduct(product)) ??
        Array.Find(ContinuedProfiles, p => p.Vid == vid && p.Pid == pid && p.MatchesProduct(product)) ??
        Array.Find(ExtendedProfiles, p => p.Vid == vid && p.Pid == pid && p.MatchesProduct(product)) ??
        Array.Find(SelectedProfiles, p => p.Vid == vid && p.Pid == pid && p.MatchesProduct(product)) ??
        Array.Find(ScopedProfiles, p => p.Vid == vid && p.Pid == pid && p.MatchesProduct(product)) ??
        Array.Find(ManufacturerProfiles, p => p.Vid == vid && p.Pid == pid && p.MatchesProduct(product)) ??
        Array.Find(LamzuAuroraProfiles, p => p.Vid == vid && p.Pid == pid && p.MatchesProduct(product));

    internal static bool IsReader(string reader) =>
        reader != null && (Array.Exists(Profiles, p => p.Reader == reader) ||
            Array.Exists(NewProfiles, p => p.Reader == reader) || Array.Exists(ContinuedProfiles, p => p.Reader == reader) ||
            Array.Exists(ExtendedProfiles, p => p.Reader == reader) || Array.Exists(SelectedProfiles, p => p.Reader == reader) ||
            Array.Exists(ScopedProfiles, p => p.Reader == reader) || Array.Exists(ManufacturerProfiles, p => p.Reader == reader) ||
            Array.Exists(LamzuAuroraProfiles, p => p.Reader == reader));

    internal static HidDiscovery.VendorCollectionInfo SelectChannel(Profile profile, string instance,
        IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels)
    {
        if (string.IsNullOrEmpty(instance) || channels == null) return null;
        var matches = channels.Where(c => profile.Matches(c) &&
            InstanceScope.MatchesUsbInstance(instance, c.Path, c.Vid, c.Pid)).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    internal static bool MatchesReports(Profile profile, ExpansionHidMetadata metadata) =>
        (!profile.FeatureQuery || metadata.HasFeature(profile.FeatureId,
            profile.Output - (profile.FeatureId == 0 ? 1 : 0))) &&
        (profile.FeatureOnly || metadata.HasInput(profile.InputReport, profile.Input) ||
            profile.AlternateInputReport is byte alternate && metadata.HasInput(alternate, profile.Input)) &&
        (profile.FeatureQuery || metadata.HasOutput(profile.Report, profile.Unnumbered ? profile.Input : profile.Output) ||
            profile.Family == HechiMouse && metadata.HasOutput(profile.Report, 64) ||
            profile.HasConstantOutput && metadata.ConstantOnlyOutput ||
            profile.Family == HyperXFlightS && metadata.OutputSizes.GetValueOrDefault(profile.Report) is >= 16) &&
        (profile.Family != Kc2 || metadata.FeatureSizes.Count == 0);

    internal static ReferenceBatteryProtocol.Reading ReadDevice(ushort vid, ushort pid, string product,
        IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels, BatteryReplay.Trace trace)
    {
        string instance = InstanceScope.Current;
        if (Find(vid, pid, product) is not { } profile || SelectChannel(profile, instance, channels) is not { } channel)
            return ReferenceBatteryProtocol.Reading.Failed("Missing or ambiguous battery collection");

        profile = profile.BindReportLength(channel.Output, channel.Input).BindFeatureLength(channel.Feature);
        int budget = profile.Family == BragiHeadset ? 7400 : TransactionMs;
        return ReferenceQueryGate.Run(channel.Path, () =>
        {
            if (profile.Family == SavageMouse && VendorProgramRunning("savage", "savage_wireless_8km_esport"))
                return ReferenceBatteryProtocol.Reading.Failed("SAVAGE driver is using the mouse");
            if (profile.Family == XiberiaActions && VendorProgramRunning("xiberia hub", "xiberia x hub"))
                return ReferenceBatteryProtocol.Reading.Failed("XIBERIA HUB is using the headset receiver");
            if (profile.Family == LofreeFlowLite && VendorProgramRunning("lofree control hub"))
                return ReferenceBatteryProtocol.Reading.Failed("Lofree Control HUB is using the keyboard receiver");
            if ((profile.Family == RazerWiredHeadset || profile.Family == RazerMediaTek && profile.Variant == 2) && !AllowMediaTekPoll(channel.Path))
                return ReferenceBatteryProtocol.Reading.Failed("Razer battery poll interval has not elapsed");
            byte sequence = profile.UsesSequence ? NextEvisionSequence() : (byte)0;
            using var link = new VendorProtocol.ExpansionHidLink(new(profile.Family, profile.Matches,
                (_, metadata) => Require(MatchesReports(profile, metadata), "Battery report descriptor mismatch"),
                UnnumberedInput: profile.Unnumbered, OutputAllowed: request => QueryAllowed(profile, request, sequence),
                FeatureOnly: profile.FeatureOnly,
                NumberedByteArrays: profile.Family is Kc2 or BragiHeadset or G533 or RogHeadset or MchoseTurboHeadset or HechiMouse or HyperXFlight or HyperXFlightPs or HyperXFlightS or JabraLink390 or VgnV4Cable,
                PaddedOutput: profile.PaddedOutput), channel, trace);
            return ReadWire(profile, new ExpansionWire(link, profile.Input, profile.Output, channel.Feature, metadata: link.Metadata, budget: budget), trace, sequence);
        }, budget + 300);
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

    internal static bool QueryAllowed(Profile profile, byte[] packet, byte sequence = 1) =>
        IsNewProtocol(profile) ? NewQueryAllowed(profile, packet, sequence) :
            packet.AsSpan().SequenceEqual(Request(profile)) ||
            profile.Family == Compx && !profile.Wired && packet.AsSpan().SequenceEqual(Request(profile, status: true));

    internal static ReferenceBatteryProtocol.Reading ReadWire(Profile profile, ExpansionWire wire, BatteryReplay.Trace trace, byte sequence = 1)
    {
        try
        {
            return Read(profile, (request, accepts) =>
            {
                if (!QueryAllowed(profile, request, sequence)) throw new InvalidDataException("Unexpected battery request");
                byte[] raw;
                if (profile.FeatureOnly)
                {
                    trace?.Add(RequestStage, true, sequence, request, keep: true);
                    raw = ReadSupplementalFeature(profile, wire, request, accepts);
                    if (raw == null)
                    {
                        if (profile.MayOmitResponse(request)) trace?.Add(ResponseStage, false, sequence);
                        return null;
                    }
                }
                else
                {
                    wire.Drain();
                    if (profile.FeatureQuery)
                        Require(wire.Feature == request.Length && wire.Link.SetFeature(request), "Battery Feature query failed");
                    else wire.Send(request, setOutput: profile.Family == RazerWiredHeadset || profile.Family == RazerMediaTek && profile.Variant != 0);
                    trace?.Add(RequestStage, true, sequence, request, keep: true);
                    raw = wire.Wait(b => !(profile.Unnumbered ? b.AsSpan().SequenceEqual(request.AsSpan(1)) : b.AsSpan().SequenceEqual(request)) &&
                        (profile.AlternateInputReport == null || wire.Metadata == null || wire.Metadata.HasInput(b[0], profile.Input)) &&
                        accepts(b), profile.WaitMs, allowTimeout: profile.MayFallBackAfter(request));
                    if (raw == null)
                    {
                        trace?.Add(ResponseStage, false, sequence);
                        return null;
                    }
                }
                trace?.Add(ResponseStage, true, sequence, Redact(profile, request, raw), keep: true);
                return raw;
            }, sequence);
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            trace?.Add("peripheral-power-deadline", false);
            return ReferenceBatteryProtocol.Reading.Failed("Fresh matching battery response not received");
        }
    }

    internal static ReferenceBatteryProtocol.Reading Read(Profile profile,
        Func<byte[], Func<byte[], bool>, byte[]> exchange, byte sequence = 1)
    {
        if (profile.Family == JabraLink390) return ReadJabra(sequence, exchange);
        if (IsNewProtocol(profile)) return ReadNew(profile, sequence, exchange);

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
            // VGN 的既有通道要连续收到两个电量应答。保留该门禁再核对拔线、休眠或换接收器。
            if (reading != null && profile.Variant == 1) reading = Poll();
            if (reading != null && IsLinked()) return reading;
        }
        else if (Poll() is { } first) return profile.Exchanges == 1 ? first :
            Poll() ?? ReferenceBatteryProtocol.Reading.Failed("Second live response unavailable");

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
            Millivolts = profile.Model == "VXE MAD R" ? CompxMouseBattery.MadRMillivolts(raw) : null,
            MouseTypeConfirmed = profile.Kind == DeviceKind.Mouse
        } : null;
    }

    private static byte[] Redact(Profile profile, byte[] request, byte[] raw)
    {
        if (IsNewProtocol(profile)) return RedactNew(profile, raw);
        if (profile.Family == Gsky) return PassiveBatteryNotifications.Mask(raw, 0, 1, 2, 3, 4, 5, 8);
        int publicLength = profile.Family == Sonix ? 4 :
            profile.Family == Compx && request[1] == 3 ? 7 : 10;
        var masked = new byte[raw.Length];
        raw.AsSpan(0, publicLength).CopyTo(masked);
        if (profile.Family == Compx) masked[^1] = CompxMouseBattery.ChecksumFor(masked.AsSpan(0, masked.Length - 1));
        return masked;
    }
}
