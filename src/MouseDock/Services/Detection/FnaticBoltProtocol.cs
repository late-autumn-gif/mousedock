using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static MouseDock.Services.Detection.ExpansionFacts;

namespace MouseDock.Services.Detection;

internal static class FnaticBoltProtocol
{
    internal const string Family = "FnaticBolt";
    internal const string Reader = "ExtraMouse:" + Family;
    internal const string Model = "FNATIC BOLT";
    internal const string RequestStage = "fnatic-bolt-request";
    internal const string ResponseStage = "fnatic-bolt-response";
    internal const int PayloadLength = 64;
    internal const int ReportLength = PayloadLength + 1;
    internal const int ReplyTimeoutMs = 1200;
    private const int WireBudgetMs = 2 * (ReplyTimeoutMs + 375);
    private const byte BatteryCommand = 0x0C;
    private static readonly byte[] BatteryRequest = Packet(ReportLength, 0, BatteryCommand);
    internal static readonly string RequestHex = Convert.ToHexString(BatteryRequest);

    internal static bool IsReceiver(ushort vid, ushort pid) => (vid, pid) == (0x2F0E, 0x0203);

    internal static bool MatchesCollection(string label, ushort page, ushort usage, int input, int output) =>
        (label == "MI_01" || label?.StartsWith("MI_01/COL_", StringComparison.Ordinal) == true) &&
        (page, usage, input, output) == (0x00FF, 1, ReportLength, ReportLength);

    private static bool Matches(HidDiscovery.VendorCollectionInfo channel)
    {
        if (channel?.Path == null || !IsReceiver(channel.Vid, channel.Pid)) return false;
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

    internal static bool HasStatusReports(ExpansionHidMetadata metadata) =>
        metadata.HasInput(0, PayloadLength) && metadata.HasOutput(0, PayloadLength);

    internal static bool IsBatteryRequest(byte[] raw) => raw.AsSpan().SequenceEqual(BatteryRequest);

    internal static ReferenceBatteryProtocol.Reading ReadDevice(ushort vid, ushort pid, string product,
        IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels, BatteryReplay.Trace trace)
    {
        string instance = InstanceScope.Current;
        if (!IsReceiver(vid, pid) || SelectChannel(instance, channels) is not { } channel)
            return ReferenceBatteryProtocol.Reading.Failed("FNATIC BOLT missing or ambiguous USB battery collection");

        return ReferenceQueryGate.Run(instance + ":" + Family, () =>
        {
            using var link = new VendorProtocol.ExpansionHidLink(new(Family, Matches,
                (_, metadata) => Require(HasStatusReports(metadata), "FNATIC BOLT unnumbered Input/Output reports missing"),
                UnnumberedInput: true, OutputAllowed: IsBatteryRequest), channel, trace);
            // 只保留自己的请求和脱敏电量响应，忽略同一集合上的其他数据。
            return Read(new ExpansionWire(link, PayloadLength, ReportLength, budget: WireBudgetMs), trace);
        }, WireBudgetMs + 250);
    }

    // Windows 去掉无编号报告的 00 前缀后，查询的回显也是 0C 00。零电量暂不用于确认设备在线。
    internal static int? Decode(byte[] payload) => payload is { Length: PayloadLength } &&
        payload[0] == BatteryCommand && payload[1] is >= 1 and <= 100 ? payload[1] : null;

    internal static ReferenceBatteryProtocol.Reading Read(ExpansionWire wire, BatteryReplay.Trace trace)
    {
        int Get()
        {
            // 此协议没有事务序号。每次发送前清掉积压报告，再等待有效响应。
            wire.Drain();
            wire.Send((byte[])BatteryRequest.Clone());
            trace?.Add(RequestStage, true, raw: BatteryRequest, keep: true);
            long start = wire.Link.Now;
            try
            {
                var reply = wire.Wait(raw => Decode(raw).HasValue, ReplyTimeoutMs);
                if (wire.Link.Now - start > ReplyTimeoutMs) throw new IOException("FNATIC BOLT response arrived late");
                trace?.Add(ResponseStage, true, raw: Packet(PayloadLength, reply[0], reply[1]), keep: true);
                return reply[1];
            }
            catch (IOException)
            {
                trace?.Add(ResponseStage + "-deadline", false);
                throw;
            }
        }

        Get();
        return Value(Get(), diagnostic: "FNATIC BOLT live percentage; charging unknown") with { Model = Model };
    }
}
