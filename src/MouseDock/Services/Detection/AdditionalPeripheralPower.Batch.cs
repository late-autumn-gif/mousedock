using System;
using System.Linq;
using System.Collections.Generic;
using static MouseDock.Services.Detection.ExpansionFacts;
using System.Threading;

namespace MouseDock.Services.Detection;

internal static partial class AdditionalPeripheralPower
{
    internal const string Kc2 = "VgnKc2Power";
    internal const string Alumix = "AlumixKeyboardPower";
    internal const string Ganss = "GanssKeyboardPower";
    internal const string Evision = "EvisionKeyboardPower";
    internal const string NuPhyIo = "NuPhyIoPower";
    internal const string Semico = "SemicoKeyboardPower";
    internal const string RainyV2 = "Rainy75V2Power";
    internal const string CherryK63 = "CherryK63Power";
    internal const string Aula55 = "Aula55Power";
    internal const string Xiberia55 = "Xiberia55Power";
    internal const string RazerMediaTek = "RazerMediaTekPower";
    internal const string HecateWired = "HecateWiredPower";
    internal const string EposWired = "EposWiredPower";
    internal const string G533 = "LogitechG533Power";
    internal const string BragiHeadset = "CorsairBragiPower";

    private static readonly Profile[] NewProfiles =
    [
        new(0x391D, 0x1A20, "VGN Dragonfly 3 Turbo", Kc2, Interface: 1),
        new(0x391D, 0x1A21, "VGN Dragonfly 3 Turbo+", Kc2, Interface: 1),
        new(0x391D, 0x1A22, "VGN Dragonfly F1 V5 Turbo", Kc2, Interface: 1),
        new(0x391D, 0x1A23, "VGN Dragonfly F1 V5 Turbo+", Kc2, Interface: 1),
        new(0x391D, 0x1A35, "VGN Dragonfly 3 MINI Turbo", Kc2, Interface: 1),
        new(0x391D, 0x1A36, "VGN Dragonfly 3 MINI Turbo+", Kc2, Interface: 1),
        new(0x391D, 0x1A3B, "VGN Dragonfly F1 V5 Air Turbo", Kc2, Interface: 1),
        new(0x391D, 0x1A3C, "VGN Dragonfly F1 V5 Air Turbo+", Kc2, Interface: 1),
        new(0x391D, 0x1A3E, "VGN Dragonfly 3 RT+", Kc2, Interface: 2),
        new(0x373B, 0x1279, "ATK A9 Air+", Compx, Interface: 1),
        new(0x373B, 0x1286, "ATK X1 Ultimate", Compx, Interface: 1),
        new(0x373B, 0x11F4, "ATK Dragonfly A9 NB Ultra", Compx, Interface: 1),
        new(0x3554, 0xFB4B, "VGN UFO Ultra", Compx, Interface: 1),
        new(0x3554, 0xFB52, "VGN Y2 Master", Compx, Interface: 1),
        new(0x3554, 0xFB54, "VGN Y2 Pro Max", Compx, Interface: 1),
        new(0x391D, 0x1039, "VGN Dragonfly 3 MINI SE+", Compx, Interface: 1),
        new(0x1B1C, 0x2B2A, "Corsair SABRE v2 PRO Ultralight Wireless", Compx),
        new(0x1B1C, 0x2B34, "Corsair SABRE v2 PRO MG Wireless", Compx),
        new(0x3738, 0x00B0, "ENDORFY LIV Wireless", Compx),
        new(0x3554, 0xF5AC, "MPandaMouse 4K", Compx),

        WiredEvision("Kafka108", "Kafka108"),
        WiredEvision("VXE V75 Pro", "VXE V75Pro"),
        WiredEvision("VGN VXE75 V2", "VGN VXE75 V2"),
        new(0x342D, 0xE411, "Red Square Alumix TKL", Alumix, Product: "RSQ_20055_2.4G"),
        new(0x0C45, 0xFEFE, "Attack Shark X66", Sonix, Interface: 3, Product: "X66 2.4G"),
        new(0x0C45, 0xFEFE, "GANSS GS3075T", Ganss, Interface: 3, Product: "GS3075T 2.4G"),
        new(0x19F5, 0x8F0B, "Royal Kludge T98", NuPhyIo, Product: "RK T98 2.4G", Variant: 1),
        WiredEvision("Kokomi Keyboard 108", "Kokomi Keyboard 108"),
        WiredEvision("Acheron Keyboard 108", "Acheron Keyboard 108"),
        WiredEvision("Acheron Keyboard 87", "Acheron Keyboard 87"),
        WiredEvision("Shenhe Keyboard 108", "Shenhe Keyboard 108"),
        WiredEvision("Kafka87", "Kafka87"),
        new(0x19F5, 0xA011, "NuPhy WH80", NuPhyIo, Wired: true),
        new(0x19F5, 0x1037, "NuPhy Node 100 LP", NuPhyIo, Wired: true, Interface: 3, Variant: 1),
        new(0x1A2C, 0xA034, "Attack Shark X98", Semico, Wired: true, Interface: 0),
        new(0x1A2C, 0xA036, "AJAZZ AK820 Max Plus", Semico, Wired: true, Interface: 0),
        new(0x36B0, 0x3071, "WOBKEY Rainy75 V2", RainyV2),
        new(0x36B0, 0x3075, "WOBKEY Rainy75 V2", RainyV2, Wired: true),
        new(0x3738, 0x00BB, "ENDORFY Celeris 1800", Evision),
        new(0x320F, 0x50C3, "AJAZZ AK992", Evision, Product: "2.4G Receiver", Variant: 6),
        new(0x046A, 0x0144, "CHERRY XTRFY K63W Pro", CherryK63),

        new(0x38A6, 0x0025, "AULA G7 V2", Aula55),
        new(0x38A6, 0x0027, "AULA G7 Max", Aula55),
        new(0x38A6, 0x0029, "AULA G7L", Aula55),
        new(0x36F9, 0xF016, "XIBERIA K03S", Xiberia55, Product: "XIBERIA K03S"),
        new(0x1532, 0x0574, "Razer Barracuda X Chroma", RazerMediaTek),
        new(0x1532, 0x0579, "Razer BlackShark V3", RazerMediaTek, Wired: true, Interface: 5, Variant: 1),
        new(0x1532, 0x0A55, "Razer BlackShark V3 Pro for Xbox", RazerMediaTek, Interface: 5, Variant: 2),
        new(0x35BB, 0xA211, "HECATE G5 Max", HecateWired, Wired: true),
        new(0x1395, 0x0101, "EPOS H3PRO Hybrid", EposWired, Wired: true, Interface: 3, ReportLength: 107),
        new(0x046D, 0x0A66, "Logitech G533", G533, Interface: 3, ReportLength: 20),
        new(0x1B1C, 0x0A64, "Corsair VIRTUOSO RGB Wireless XT", BragiHeadset, Variant: 1),
        new(0x1B1C, 0x0A3E, "Corsair VIRTUOSO RGB Wireless SE", BragiHeadset, Variant: 1),
        new(0x1B1C, 0x0A42, "Corsair VIRTUOSO RGB Wireless", BragiHeadset, Variant: 2),
        new(0x1B1C, 0x0A6B, "Corsair HS80 RGB Wireless", BragiHeadset, Variant: 1),
        new(0x1B1C, 0x0A97, "Corsair HS80 MAX Wireless", BragiHeadset, Variant: 2)
    ];

    internal static IReadOnlyList<Profile> BatchProfiles { get; } = Array.AsReadOnly(NewProfiles);

    private static Profile WiredEvision(string model, string product) =>
        new(0x320F, 0x5055, model, Evision, Wired: true, Product: product);

    private static string EvisionProductKey(string product) =>
        new(Name(product).Where(c => !char.IsWhiteSpace(c)).ToArray());

    private static bool IsNewProtocol(Profile profile) => profile.Family is not (Compx or Cherry or Sonix or Gsky);

    private static int evisionSequence;
    private static byte NextEvisionSequence() => (byte)(2 * ((uint)Interlocked.Increment(ref evisionSequence) % 126) + 1);

    private static readonly Dictionary<string, long> MediaTekPolls = new(StringComparer.OrdinalIgnoreCase);
    private static bool AllowMediaTekPoll(string path)
    {
        long now = Environment.TickCount64;
        lock (MediaTekPolls)
        {
            if (MediaTekPolls.TryGetValue(path, out long last) && now - last < 60_000) return false;
            foreach (string expired in MediaTekPolls.Where(p => now - p.Value >= 60_000).Select(p => p.Key).ToArray())
                MediaTekPolls.Remove(expired);
            MediaTekPolls[path] = now;
            return true;
        }
    }
}
