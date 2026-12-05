using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static MouseDock.Services.Detection.ExpansionFacts;

namespace MouseDock.Services.Detection;

internal static class HyperXPulsefireSagaProProtocol
{
    internal const string Family = "HyperXPulsefireSagaPro";
    internal const string Reader = "ExtraMouse:" + Family;
    internal const string Model = "HyperX Pulsefire Saga Pro";
    internal const string RequestStage = "saga-pro-request";
    internal const string ResponseStage = "saga-pro-response";
    internal const int ReportLength = 64;
    internal const int ReplyTimeoutMs = 800;
    private const int MinimumReplyLength = 8;
    private const int ReplyIntervalMs = 10;
    private const int WireBudgetMs = 2 * (ReplyTimeoutMs + 375) + ReplyIntervalMs;
    private const byte OutputReport = 0x50;
    private const byte InputReport = 0x51;
    private const byte BatteryCommand = 2;
    private static readonly byte[] BatteryRequest = Packet(ReportLength, OutputReport, BatteryCommand);
    internal static readonly string RequestHex = Convert.ToHexString(BatteryRequest);

    internal static bool IsReceiver(ushort vid, ushort pid) => (vid, pid) == (0x03F0, 0x06BF);

    internal static bool MatchesCollection(ushort page, ushort usage, int input, int output) =>
        page == 0xFF00 && usage == 1 && input is >= MinimumReplyLength and <= ReportLength && output == ReportLength;

    private static bool Matches(HidDiscovery.VendorCollectionInfo channel) =>
        channel?.Path != null && IsReceiver(channel.Vid, channel.Pid) &&
        MatchesCollection(channel.UsagePage, channel.Usage, channel.Input, channel.Output);

    internal static HidDiscovery.VendorCollectionInfo SelectChannel(string instance,
        IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels)
    {
        if (string.IsNullOrEmpty(instance) || channels == null) return null;
        var matches = channels.Where(c => Matches(c) &&
            InstanceScope.MatchesUsbInstance(instance, c.Path, c.Vid, c.Pid)).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    internal static bool HasBatteryReports(ExpansionHidMetadata metadata) =>
        metadata.InputIds.Contains(InputReport) && metadata.OutputIds.Contains(OutputReport);

    internal static bool IsBatteryRequest(byte[] raw) => raw.AsSpan().SequenceEqual(BatteryRequest);

    internal static ReferenceBatteryProtocol.Reading ReadDevice(ushort vid, ushort pid, string product,
        IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels, BatteryReplay.Trace trace)
    {
        string instance = InstanceScope.Current;
        if (!IsReceiver(vid, pid) || SelectChannel(instance, channels) is not { } channel)
            return ReferenceBatteryProtocol.Reading.Failed("Saga Pro missing or ambiguous USB battery collection");

        return ReferenceQueryGate.Run(instance + ":" + Family, () =>
        {
            using var link = new VendorProtocol.ExpansionHidLink(new(Family, Matches,
                (_, metadata) => Require(HasBatteryReports(metadata), "Saga Pro Report 50/51 missing"),
                OutputAllowed: IsBatteryRequest), channel, trace);
            return Read(new ExpansionWire(link, channel.Input, ReportLength, budget: WireBudgetMs), trace);
        }, WireBudgetMs + 250);
    }

    internal static ReferenceBatteryProtocol.Reading Decode(byte[] payload)
    {
        if (payload is not { Length: >= MinimumReplyLength and <= ReportLength } ||
            payload[0] != InputReport || payload[1] != BatteryCommand || payload[2] > 100)
            return null;

        // 只有同时报告 100% 和已充满时才显示满充。充电错误或未知状态仍可提供有效百分比。
        byte level = payload[2];
        byte status = payload[3];
        if (level == 100 && status == 2)
            return new(level, true, true, ReferenceBatteryProtocol.State.Full, "Saga Pro battery status", Model);
        bool? charging = status switch { 0 => false, 1 or 2 => true, _ => null };
        return Value(level, charging, "Saga Pro battery status") with { Model = Model };
    }

    internal static ReferenceBatteryProtocol.Reading Read(ExpansionWire wire, BatteryReplay.Trace trace)
    {
        ReferenceBatteryProtocol.Reading Get()
        {
            wire.Drain();
            wire.Send((byte[])BatteryRequest.Clone());
            trace?.Add(RequestStage, true, raw: BatteryRequest, keep: true);
            long start = wire.Link.Now;
            ReferenceBatteryProtocol.Reading reading = null;
            try
            {
                var reply = wire.Wait(raw => raw.Length <= wire.Input && (reading = Decode(raw)) != null, ReplyTimeoutMs);
                if (wire.Link.Now - start > ReplyTimeoutMs) throw new IOException("Saga Pro response arrived late");
                // 温度、电压和剩余字段不进入日志。导出固定长度的脱敏回应。
                trace?.Add(ResponseStage, true, raw: Packet(ReportLength, reply[..4]), keep: true);
                return reading;
            }
            catch (IOException)
            {
                trace?.Add(ResponseStage + "-deadline", false);
                throw;
            }
        }

        Get();
        wire.Link.Delay(ReplyIntervalMs);
        return Get();
    }
}
