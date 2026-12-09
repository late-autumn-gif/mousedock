using System;
using System.Collections.Generic;
using System.Linq;
using static MouseDock.Services.Detection.ExpansionFacts;

namespace MouseDock.Services.Detection;

internal static partial class VendorProtocol
{
    internal static string ExtraHeadsetFamily(ushort vid, ushort pid, string product) =>
        HeadsetExpansionProfiles.Find(vid, pid, product);
    internal static ReferenceBatteryProtocol.Reading ReadExtraHeadset(ushort vid, ushort pid, string product,
        IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels, BatteryReplay.Trace trace)
    {
        string family = ExtraHeadsetFamily(vid, pid, product);
        if (family == null || string.IsNullOrEmpty(InstanceScope.Current) || channels == null)
            return ReferenceBatteryProtocol.Reading.Failed("No scoped headset profile");
        bool v11Pro = family == HeadsetExpansionIkf.V11ProFamily;
        string hyperXModel = HeadsetExpansionHyperX.Find(vid, pid).Model;
        bool barracuda24 = (vid, pid) == (0x1532, 0x053C);
        bool uniqueUsb = v11Pro || hyperXModel != null || barracuda24;
        var selected = channels.Where(c => c != null && c.Vid == vid && c.Pid == pid &&
            InstanceScope.Allows(c.Path) && HeadsetExpansionProfiles.Matches(family, c) &&
            (!uniqueUsb || InstanceScope.MatchesUsbInstance(InstanceScope.Current, c.Path, vid, pid))).ToArray();
        if (selected.Length == 0 || selected.Length > (uniqueUsb ? 1 : 16) ||
            selected.Select(c => c.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count() != selected.Length)
            return ReferenceBatteryProtocol.Reading.Failed("Missing/ambiguous headset collection snapshot");
        return ReferenceQueryGate.Run(InstanceScope.Current + ":headset-expansion", () =>
        {
            var links = new List<ExpansionHidLink>();
            try
            {
                var rules = new ExpansionHidRules(family, c => HeadsetExpansionProfiles.Matches(family, c),
                    (c, m) => HeadsetExpansionProfiles.Validate(family, c, m),
                    family is "AulaG9" or "Jbl" or "SonyH9Serial" or "AtkN9Serial",
                    OutputAllowed: v11Pro ? HeadsetExpansionIkf.IsV11ProQuery : hyperXModel != null
                        ? packet => HeadsetExpansionHyperX.AllowsOutput(family, packet) : barracuda24
                        ? HeadsetExpansionRazerPa.IsBarracudaQuery : null);
                foreach (var c in selected)
                {
                    if (family == "V9Pro")
                    {
                        try
                        {
                            links.Add(new ExpansionHidLink(new("V9ProKnownBatteryQuery",
                                candidate => HeadsetExpansionProfiles.Matches("V9Pro", candidate),
                                HeadsetExpansionProfiles.ValidateV9Passive,
                                OutputAllowed: HeadsetExpansionBolutek.IsV9BatteryQuery), c, trace));
                            continue;
                        }
                        catch (Exception ex)
                        { trace?.Add("v9-reported-channel-rejected", false, result: ex.Message); }
                    }
                    try { links.Add(new ExpansionHidLink(rules, c, trace)); }
                    catch (Exception ex)
                    {
                        trace?.Add("expansion-channel-rejected", false, result: ex.Message);
                        if (selected.Length == 1 || family == "Xiberia") throw;
                    }
                }
                if (family == "Xiberia")
                {
                    if (pid == 0xF002)
                    {
                        var writers55 = links.Where(l => l.Metadata.HasOutput(0x55,64)).ToArray();
                        var readers = links.SelectMany(l => new byte[] { 0x55, 0x41 }
                            .Where(id => l.Metadata.HasInput(id,64)).Select(id => (id, l.Wire()))).ToArray();
                        Require(writers55.Length == 1 && readers.Length >= 1 &&
                            readers.Select(r => r.id).Distinct().Count() == readers.Length, "Ambiguous K06S report layout");
                        return HeadsetExpansionXiberia.Read(writers55[0].Wire(), readers, false, singleQuery:true);
                    }
                    Require(links.Count is >= 1 and <= 2 && links.Select(l => l.Channel.UsagePage).Distinct().Count() == links.Count,
                        "Xiberia collection ambiguity");
                    var writers = links.Where(l => l.Metadata.HasInput(0x55, 64)).ToArray();
                    Require(writers.Length == 1, "Xiberia requires one report55 writer");
                    return HeadsetExpansionXiberia.Read(writers[0].Wire(),
                        links.Select(l => (l.Metadata.HasInput(0x55, 64) ? (byte)0x55 : (byte)0x41, l.Wire())).ToArray(),
                        pid is 0xF001 or 0xF008);
                }
                Require(links.Count == 1, "No unique verified headset battery collection");
                var wire = links[0].Wire(family == "Epos" ? 14000 : 10000);
                if (barracuda24)
                    wire.TraceInput = raw => PassiveBatteryNotifications.Mask(raw, 0, 1, 3, 4, 5, 13, 14, 15, 16);
                if (hyperXModel != null) return HeadsetExpansionHyperX.Read(wire, family) with { Model = hyperXModel };
                if (family == "V9Pro" && links[0].Metadata.OutputIds.Count == 0)
                    return HeadsetExpansionBolutek.ReadV9Reported(wire);
                return family switch
                {
                    "AtkN9V2" or "Bolutek" or "Mhub" or "V9Pro" or "Zhou" => HeadsetExpansionBolutek.Read(wire, family),
                    "Rog" => HeadsetExpansionRog.Read(wire),
                    "Hecate" or "HecateTws" => HeadsetExpansionHecate.Read(wire, family == "HecateTws"),
                    "AulaG9" or "Jbl" => HeadsetExpansionPassive.Read(wire, family),
                    "Siren" => HeadsetExpansionPassive.ReadSiren(wire),
                    "Dailing" or "IkfLegacy" => HeadsetExpansionDailing.Read(wire),
                    "Moondrop" => HeadsetExpansionMoondrop.Read(wire),
                    "Epos" => HeadsetExpansionEpos.Read(wire),
                    "Ikf" or HeadsetExpansionIkf.V11ProFamily => HeadsetExpansionIkf.Read(wire, pid),
                    "Razer2020" => HeadsetExpansionRazerFeature.Read2020(wire),
                    "RazerControl" => HeadsetExpansionRazerFeature.Read2023(wire),
                    "BarracudaPa" when pid == 0x053C => HeadsetExpansionRazerPa.Read(wire, false) with { Model = BatteryReplay.Barracuda24Model },
                    "BlacksharkPa" or "BarracudaPa" => HeadsetExpansionRazerPa.Read(wire, family == "BlacksharkPa"),
                    "RazerV3Pro" => HeadsetExpansionRazerV3.ReadPro(wire, pid == 0x101B),
                    "RazerV3Passive" => HeadsetExpansionRazerV3.ReadPassive(wire),
                    "SonyH5" => HeadsetExpansionSony.ReadH5(wire),
                    "SonyH9Serial" or "AtkN9Serial" => ReadSerialHeadsetNative(family, links[0].Channel, trace),
                    _ => ReferenceBatteryProtocol.Reading.Failed("Unsupported headset family")
                };
            }
            catch (Exception ex) { return ReferenceBatteryProtocol.Reading.Failed(family + ": " + ex.Message); }
            finally { foreach (var link in links) link.Dispose(); }
        }, family == "Epos" ? 14500 : family is "SonyH9Serial" or "AtkN9Serial" ? 12500 : 10500);
    }
}
