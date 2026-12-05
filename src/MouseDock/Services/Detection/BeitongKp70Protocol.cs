using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static MouseDock.Services.Detection.ExpansionFacts;

namespace MouseDock.Services.Detection;

internal static class BeitongKp70Protocol
{
    internal const string Family = "BeitongKp70";
    internal const string Reader = "ExtraController:" + Family;
    internal const string Model = "北通鲲鹏70";
    internal const string RequestStage = "beitong-kp70-request";
    internal const string ResponseStage = "beitong-kp70-response";
    internal const int ReportLength = 64;
    internal const int ReplyTimeoutMs = 800;
    private const int WireBudgetMs = 2 * (ReplyTimeoutMs + 375);
    private const byte ReportId = 2;
    private const byte BaseInfo = 0x15;
    private static readonly byte[] BatteryRequest = Packet(ReportLength, ReportId, BaseInfo);
    internal static readonly string RequestHex = Convert.ToHexString(BatteryRequest);

    internal static bool IsReceiver(ushort vid, ushort pid) => (vid, pid) == (0x20BC, 0x5130);

    internal static bool MatchesCollection(string label, ushort page, ushort usage, int input, int output, int feature) =>
        label == "MI_01/COL_01" && (page, usage, input, output, feature) == (0x00FF, 3, ReportLength, ReportLength, 0);

    private static bool Matches(HidDiscovery.VendorCollectionInfo channel)
    {
        if (channel?.Path == null || !IsReceiver(channel.Vid, channel.Pid)) return false;
        HidInventory.ParsePath(channel.Path, out _, out _, out string label);
        return MatchesCollection(label, channel.UsagePage, channel.Usage, channel.Input, channel.Output, channel.Feature);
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
        if (!IsReceiver(vid, pid) || SelectChannel(instance, channels) is not { } channel)
            return ReferenceBatteryProtocol.Reading.Failed("KP70 missing or ambiguous USB battery collection");

        return ReferenceQueryGate.Run(instance + ":" + Family, () =>
        {
            using var link = new VendorProtocol.ExpansionHidLink(new(Family, Matches,
                (_, metadata) => Require(metadata.HasInput(ReportId, ReportLength) &&
                    metadata.HasOutput(ReportId, ReportLength), "KP70 Input/Output Report 02 missing"),
                OutputAllowed: IsBatteryRequest), channel, trace);
            var wire = new ExpansionWire(link, ReportLength, ReportLength, budget: WireBudgetMs);
            return Read(wire, trace);
        }, WireBudgetMs + 250);
    }

    // KP70 的公开百分比为明文，不能复用同系列其他机型的编码或充电解释。
    // 只插接收器时还没有可对照的 0% 样本，且全零电量也可能是查询回显。
    internal static int? Decode(byte[] payload) => payload is { Length: ReportLength } &&
        payload[0] == ReportId && payload[1] == BaseInfo && payload[2] is >= 1 and <= 100 ? payload[2] : null;

    internal static ReferenceBatteryProtocol.Reading Read(ExpansionWire wire, BatteryReplay.Trace trace)
    {
        int Get()
        {
            wire.Drain();
            wire.Send((byte[])BatteryRequest.Clone());
            trace?.Add(RequestStage, true, raw: BatteryRequest, keep: true);
            long start = wire.Link.Now;
            try
            {
                var reply = wire.Wait(frame => Decode(frame).HasValue, ReplyTimeoutMs);
                if (wire.Link.Now - start > ReplyTimeoutMs) throw new IOException("KP70 response arrived late");
                // 只导出包头和已核实的百分比。
                trace?.Add(ResponseStage, true, raw: Packet(ReportLength, reply[0], reply[1], reply[2]), keep: true);
                return reply[2];
            }
            catch (IOException)
            {
                trace?.Add(ResponseStage + "-deadline", false);
                throw;
            }
        }

        Get();
        return Value(Get(), diagnostic: "KP70 live percentage; charging unknown") with { Model = Model };
    }
}
