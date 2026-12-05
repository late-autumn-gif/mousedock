using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static MouseDock.Services.Detection.ExpansionFacts;

namespace MouseDock.Services.Detection;

internal static class LogitechAstroA50Protocol
{
    internal const string Family = "AstroA50Gen5";
    internal const string Reader = "ExtraHeadset:" + Family;
    internal const string Model = "Logitech ASTRO A50 Gen 5";
    internal const ushort Vid = 0x046D, Gen5Pid = 0x0B1C;
    internal const string RequestStage = "astro-a50-request";
    internal const string ResponseStage = "astro-a50-response";
    internal const int ReportLength = 64;
    internal const int ReplyTimeoutMs = 1000;
    private const int WireBudgetMs = 2 * (ReplyTimeoutMs + 375);
    private const byte ReportId = 2;
    private static readonly byte[] BatteryRequest = Packet(ReportLength, ReportId, 0x0C, 3, 0, 6, 0x0C);
    internal static readonly string RequestHex = Convert.ToHexString(BatteryRequest);

    internal static bool IsBaseStation(ushort vid, ushort pid) => (vid, pid) == (Vid, Gen5Pid);

    internal static bool MatchesCollection(string label, ushort page, ushort usage, int input, int output) =>
        (label == "MI_08" || label?.StartsWith("MI_08/COL_", StringComparison.Ordinal) == true) &&
        (page, usage, input, output) == (0xFF32, 0x0074, ReportLength, ReportLength);

    private static bool Matches(HidDiscovery.VendorCollectionInfo channel)
    {
        if (channel?.Path == null || !IsBaseStation(channel.Vid, channel.Pid)) return false;
        HidInventory.ParsePath(channel.Path, out _, out _, out string label);
        return MatchesCollection(label, channel.UsagePage, channel.Usage, channel.Input, channel.Output);
    }

    internal static HidDiscovery.VendorCollectionInfo SelectChannel(string instance,
        IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels)
    {
        if (string.IsNullOrEmpty(instance) || channels == null) return null;
        var matches = channels.Where(c => Matches(c) &&
            InstanceScope.MatchesUsbInstance(instance, c.Path, c.Vid, c.Pid)).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    internal static bool IsBatteryRequest(byte[] raw) => raw.AsSpan().SequenceEqual(BatteryRequest);

    internal static ReferenceBatteryProtocol.Reading ReadDevice(ushort vid, ushort pid, string product,
        IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels, BatteryReplay.Trace trace)
    {
        string instance = InstanceScope.Current;
        if (!IsBaseStation(vid, pid) || SelectChannel(instance, channels) is not { } channel)
            return ReferenceBatteryProtocol.Reading.Failed("ASTRO A50 missing or ambiguous USB battery collection");

        return ReferenceQueryGate.Run(instance + ":" + Family, () =>
        {
            using var link = new VendorProtocol.ExpansionHidLink(new(Family, Matches,
                (_, metadata) => Require(metadata.HasInput(ReportId, ReportLength) &&
                    metadata.HasOutput(ReportId, ReportLength), "ASTRO A50 Input/Output Report 02 missing"),
                OutputAllowed: IsBatteryRequest), channel, trace);
            return Read(new ExpansionWire(link, ReportLength, ReportLength, budget: WireBudgetMs), trace);
        }, WireBudgetMs + 250);
    }

    internal static ReferenceBatteryProtocol.Reading Decode(byte[] raw)
    {
        if (raw is not { Length: >= 9 and <= ReportLength } || raw[0] != ReportId || raw[1] != 0x0C ||
            raw[2] < 6 || raw[2] + 3 > raw.Length || raw[3] != 0 || raw[4] != 6 || raw[5] is not (0 or 0x0C) ||
            raw[6] > 100 || raw[8] > 1)
            return null;

        // 零电量且离开基座时缺少实机对照，不能用该值确认耳机在线。
        if (raw[6] == 0 && raw[8] == 0)
            return new(-1, false, false, ReferenceBatteryProtocol.State.Sleep, "ASTRO A50 has no live battery");
        return Value(raw[6], raw[8] == 1, "ASTRO A50 battery status") with { Model = Model };
    }

    internal static ReferenceBatteryProtocol.Reading Read(ExpansionWire wire, BatteryReplay.Trace trace)
    {
        ReferenceBatteryProtocol.Reading Get()
        {
            wire.Drain();
            wire.Send((byte[])BatteryRequest.Clone());
            trace?.Add(RequestStage, true, raw: BatteryRequest, keep: true);
            long started = wire.Link.Now;
            ReferenceBatteryProtocol.Reading reading = null;
            try
            {
                var reply = wire.Wait(raw => (reading = Decode(raw)) != null, ReplyTimeoutMs);
                if (wire.Link.Now - started > ReplyTimeoutMs) throw new IOException("ASTRO A50 response arrived late");
                if (trace != null)
                {
                    // 从基座收到的同类报告也可能包含其他状态，只保留所需的电量帧字段。
                    var visible = Packet(ReportLength, reply[..9]);
                    visible[7] = 0;
                    trace.Add(ResponseStage, true, raw: visible, keep: true);
                }
                return reading;
            }
            catch (IOException)
            {
                trace?.Add(ResponseStage + "-deadline", false);
                throw;
            }
        }

        var first = Get();
        return first.Level < 0 ? first : Get();
    }
}
