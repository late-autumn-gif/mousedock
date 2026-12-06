using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using static MouseDock.Services.Detection.ExpansionFacts;

namespace MouseDock.Services.Detection;

internal static class SonyInzoneH9IiProtocol
{
    internal const string Family = "SonyInzoneH9II";
    internal const string Reader = "ExtraHeadset:" + Family;
    internal const string Model = "Sony INZONE H9 II";
    internal const string RequestStage = "inzone-h9-ii-request";
    internal const string ResponseStage = "inzone-h9-ii-response";
    internal const int ReportLength = 64;
    internal const int ReplyTimeoutMs = 1500;
    private const int WireBudgetMs = 2 * (ReplyTimeoutMs + 375);
    private const byte ReportId = 2;
    private const byte PowerStatus = 4;
    private const byte ResponsePayloadLength = 14;

    internal static bool IsReceiver(ushort vid, ushort pid) => (vid, pid) == (0x054C, 0x0FA8);

    internal static bool MatchesCollection(string label, ushort page, ushort usage, int input, int output) =>
        (label == "MI_05" || label?.StartsWith("MI_05/COL_", StringComparison.Ordinal) == true) &&
        (page, usage, input, output) == (0xFF04, 1, ReportLength, ReportLength);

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
            InstanceScope.MatchesUsbInstance(instance, c.Path, c.Vid, c.Pid)).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    internal static ReferenceBatteryProtocol.Reading ReadDevice(ushort vid, ushort pid, string product,
        IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels, BatteryReplay.Trace trace)
    {
        string instance = InstanceScope.Current;
        if (!IsReceiver(vid, pid) || SelectChannel(instance, channels) is not { } channel)
            return ReferenceBatteryProtocol.Reading.Failed("INZONE H9 II missing or ambiguous USB battery collection");

        return ReferenceQueryGate.Run(instance + ":" + Family, () =>
        {
            using var link = new VendorProtocol.ExpansionHidLink(new(Family, Matches,
                (_, metadata) => Require(metadata.HasInput(ReportId, ReportLength) &&
                    metadata.HasOutput(ReportId, ReportLength), "INZONE H9 II Input/Output Report 02 missing"),
                OutputAllowed: raw => RequestTransaction(raw).HasValue), channel, trace);
            // 只记录下方人工选定的帧，避免导出同一 HID 集合上的其他状态通知。
            var wire = new ExpansionWire(link, ReportLength, ReportLength, budget: WireBudgetMs);
            return Read(wire, trace, (ushort)RandomNumberGenerator.GetInt32(2, ushort.MaxValue));
        }, WireBudgetMs + 250);
    }

    internal static byte[] Request(ushort transaction)
    {
        var report = Packet(ReportLength, ReportId, 12);
        HeadsetExpansionSony.Request(PowerStatus, transaction).CopyTo(report, 2);
        return report;
    }

    internal static ushort? RequestTransaction(byte[] raw)
    {
        if (raw is not { Length: ReportLength }) return null;
        ushort transaction = (ushort)U16(raw, 11);
        return transaction >= 2 && raw.AsSpan().SequenceEqual(Request(transaction)) ? transaction : null;
    }

    // 返回 -1 表示经过校验的离线状态，null 表示格式、序号或电量无效。
    internal static int? Decode(byte[] raw, ushort transaction)
    {
        if (transaction < 2 || raw is not { Length: ReportLength } ||
            raw[0] != ReportId || raw[1] != ResponsePayloadLength) return null;
        var payload = HeadsetExpansionSony.Payload(raw.AsSpan(2, ResponsePayloadLength).ToArray(), PowerStatus, transaction);
        if (payload is not { Length: 2 }) return null;
        if (payload[1] == 0xFF) return -1;
        return payload[0] <= 1 && payload[1] <= 100 ? payload[1] : null;
    }

    internal static ReferenceBatteryProtocol.Reading Read(ExpansionWire wire, BatteryReplay.Trace trace, ushort first)
    {
        int Get(ushort transaction)
        {
            wire.Drain();
            var request = Request(transaction);
            wire.Send(request);
            trace?.Add(RequestStage, true, raw: request, keep: true);
            long start = wire.Link.Now;
            int? level = null;
            try
            {
                var raw = wire.Wait(input => (level = Decode(input, transaction)).HasValue, ReplyTimeoutMs);
                if (wire.Link.Now - start > ReplyTimeoutMs) throw new IOException("INZONE H9 II response arrived late");
                if (trace != null)
                {
                    // 保留事务序号、百分比及校验，将充电字段和填充区归零。
                    var visible = Packet(ReportLength, raw[..16]);
                    visible[15] = unchecked((byte)(visible[15] - visible[13]));
                    visible[13] = 0;
                    trace.Add(ResponseStage, true, raw: visible, keep: true);
                }
                return level.Value;
            }
            catch (IOException)
            {
                trace?.Add(ResponseStage + "-deadline", false);
                throw;
            }
        }

        Require(first is >= 2 and < ushort.MaxValue, "Two Sony power query transaction IDs required");
        int level = Get(first);
        if (level >= 0) level = Get((ushort)(first + 1));
        return level < 0
            ? new(-1, false, false, ReferenceBatteryProtocol.State.Sleep, "INZONE H9 II radio link offline")
            : Value(level, diagnostic: "INZONE H9 II live percentage; charging unknown") with { Model = Model };
    }
}
