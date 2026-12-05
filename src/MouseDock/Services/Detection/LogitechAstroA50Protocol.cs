using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static MouseDock.Services.Detection.ExpansionFacts;

namespace MouseDock.Services.Detection;

internal static class LogitechAstroA50Protocol
{
    private const string Gen5Family = "AstroA50Gen5";
    private const string XFamily = "AstroA50X";
    internal const string Gen5Reader = "ExtraHeadset:" + Gen5Family;
    internal const string XReader = "ExtraHeadset:" + XFamily;
    internal const string Gen5Model = "Logitech ASTRO A50 Gen 5";
    internal const string XModel = "Logitech ASTRO A50 X";
    internal const ushort Vid = 0x046D, Gen5Pid = 0x0B1C, XPid = 0x0B0B;

    internal sealed record Profile(ushort Pid, string Family, string Model, string TracePrefix)
    {
        internal string RequestStage { get; } = TracePrefix + "-request";
        internal string ResponseStage { get; } = TracePrefix + "-response";
        internal bool MatchesDevice(ushort vid, ushort pid) => vid == Vid && pid == Pid;
    }

    internal static readonly Profile Gen5 = new(Gen5Pid, Gen5Family, Gen5Model, "astro-a50");
    internal static readonly Profile A50X = new(XPid, XFamily, XModel, "astro-a50-x");

    internal const int ReportLength = 64;
    internal const int ReplyTimeoutMs = 1000;
    private const int WireBudgetMs = 2 * (ReplyTimeoutMs + 375);
    private const byte ReportId = 2;
    private static readonly byte[] BatteryRequest = Packet(ReportLength, ReportId, 0x0C, 3, 0, 6, 0x0C);
    internal static readonly string RequestHex = Convert.ToHexString(BatteryRequest);

    internal static Profile Find(ushort vid, ushort pid) =>
        Gen5.MatchesDevice(vid, pid) ? Gen5 : A50X.MatchesDevice(vid, pid) ? A50X : null;

    internal static Profile FindReader(string reader) => reader switch
    {
        Gen5Reader => Gen5,
        XReader => A50X,
        _ => null
    };

    internal static bool MatchesCollection(string label, ushort page, ushort usage, int input, int output) =>
        (label == "MI_08" || label?.StartsWith("MI_08/COL_", StringComparison.Ordinal) == true) &&
        (page, usage, input, output) == (0xFF32, 0x0074, ReportLength, ReportLength);

    private static bool Matches(Profile profile, HidDiscovery.VendorCollectionInfo channel)
    {
        if (channel?.Path == null || !profile.MatchesDevice(channel.Vid, channel.Pid)) return false;
        HidInventory.ParsePath(channel.Path, out _, out _, out string label);
        return MatchesCollection(label, channel.UsagePage, channel.Usage, channel.Input, channel.Output);
    }

    internal static HidDiscovery.VendorCollectionInfo SelectChannel(Profile profile, string instance,
        IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels)
    {
        if (string.IsNullOrEmpty(instance) || channels == null) return null;
        var matches = channels.Where(c => Matches(profile, c) &&
            InstanceScope.MatchesUsbInstance(instance, c.Path, c.Vid, c.Pid)).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    internal static bool IsBatteryRequest(byte[] raw) => raw.AsSpan().SequenceEqual(BatteryRequest);

    internal static ReferenceBatteryProtocol.Reading ReadDevice(ushort vid, ushort pid, string product,
        IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels, BatteryReplay.Trace trace)
    {
        string instance = InstanceScope.Current;
        if (Find(vid, pid) is not { } profile || SelectChannel(profile, instance, channels) is not { } channel)
            return ReferenceBatteryProtocol.Reading.Failed("ASTRO A50 missing or ambiguous USB battery collection");

        return ReferenceQueryGate.Run(instance + ":" + profile.Family, () =>
        {
            using var link = new VendorProtocol.ExpansionHidLink(new(profile.Family, c => Matches(profile, c),
                (_, metadata) => Require(metadata.HasInput(ReportId, ReportLength) &&
                    metadata.HasOutput(ReportId, ReportLength), "ASTRO A50 Input/Output Report 02 missing"),
                OutputAllowed: IsBatteryRequest), channel, trace);
            return Read(profile, new ExpansionWire(link, ReportLength, ReportLength, budget: WireBudgetMs), trace);
        }, WireBudgetMs + 250);
    }

    internal static ReferenceBatteryProtocol.Reading Decode(Profile profile, byte[] raw)
    {
        if (raw is not { Length: >= 9 and <= ReportLength } || raw[0] != ReportId || raw[1] != 0x0C ||
            raw[2] < 6 || raw[2] + 3 > raw.Length || raw[3] != 0 || raw[4] != 6 || raw[5] is not (0 or 0x0C) ||
            raw[6] > 100 || raw[8] > 1)
            return null;

        // 零电量且离开基座时缺少实机对照，不能用该值确认耳机在线。
        if (raw[6] == 0 && raw[8] == 0)
            return new(-1, false, false, ReferenceBatteryProtocol.State.Sleep, "ASTRO A50 has no live battery");
        return Value(raw[6], raw[8] == 1, "ASTRO A50 battery status") with { Model = profile.Model };
    }

    internal static ReferenceBatteryProtocol.Reading Read(Profile profile, ExpansionWire wire, BatteryReplay.Trace trace)
    {
        ReferenceBatteryProtocol.Reading Get()
        {
            wire.Drain();
            wire.Send((byte[])BatteryRequest.Clone());
            trace?.Add(profile.RequestStage, true, raw: BatteryRequest, keep: true);
            long started = wire.Link.Now;
            ReferenceBatteryProtocol.Reading reading = null;
            try
            {
                var reply = wire.Wait(raw => (reading = Decode(profile, raw)) != null, ReplyTimeoutMs);
                if (wire.Link.Now - started > ReplyTimeoutMs) throw new IOException("ASTRO A50 response arrived late");
                if (trace != null)
                {
                    // 从基座收到的同类报告也可能包含其他状态，只保留所需的电量帧字段。
                    var visible = Packet(ReportLength, reply[..9]);
                    visible[7] = 0;
                    trace.Add(profile.ResponseStage, true, raw: visible, keep: true);
                }
                return reading;
            }
            catch (IOException)
            {
                trace?.Add(profile.ResponseStage + "-deadline", false);
                throw;
            }
        }

        var first = Get();
        return first.Level < 0 ? first : Get();
    }
}
