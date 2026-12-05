using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static MouseDock.Services.Detection.ExpansionFacts;

namespace MouseDock.Services.Detection;

internal static class MsiGm31Protocol
{
    internal const string Family = "MsiGm31";
    internal const string Reader = "ExtraMouse:" + Family;
    internal const string Model = "MSI CLUTCH GM31 LIGHTWEIGHT WIRELESS";
    internal const string ReceiverLabel = "MSI CLUTCH GM31 Receiver";
    internal const string RequestStage = "msi-gm31-request";
    internal const string ResponseStage = "msi-gm31-response";
    internal const int PayloadLength = 64;
    internal const int ReportLength = PayloadLength + 1;
    internal const int ReplyTimeoutMs = 1000;
    private const int WireBudgetMs = 2 * (ReplyTimeoutMs + 375);
    private const int BatteryOffset = 14;
    private static readonly byte[] BatteryRequest = Packet(ReportLength, 0, 0x0F, 0x20);
    internal static readonly string RequestHex = Convert.ToHexString(BatteryRequest);

    internal static bool IsReceiver(ushort vid, ushort pid) => (vid, pid) == (0x0DB0, 0x0D3C);

    internal static bool MatchesCollection(string label, ushort page, ushort usage, int input, int output) =>
        (label == "MI_01" || label?.StartsWith("MI_01/COL_", StringComparison.Ordinal) == true) &&
        (page, usage, input, output) == (0xFF00, 1, ReportLength, ReportLength);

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

    internal static bool IsBatteryRequest(byte[] raw) => raw.AsSpan().SequenceEqual(BatteryRequest);

    internal static ReferenceBatteryProtocol.Reading ReadDevice(ushort vid, ushort pid, string product,
        IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels, BatteryReplay.Trace trace)
    {
        string instance = InstanceScope.Current;
        if (!IsReceiver(vid, pid) || SelectChannel(instance, channels) is not { } channel)
            return ReferenceBatteryProtocol.Reading.Failed("MSI GM31 missing or ambiguous USB battery collection");

        return ReferenceQueryGate.Run(instance + ":" + Family, () =>
        {
            using var link = new VendorProtocol.ExpansionHidLink(new(Family, Matches,
                (_, metadata) => Require(metadata.HasInput(0, PayloadLength) && metadata.HasOutput(0, PayloadLength),
                    "MSI GM31 unnumbered Input/Output reports missing"),
                UnnumberedInput: true, OutputAllowed: IsBatteryRequest), channel, trace);
            // MSI Center 的 41 80 会切换控制模式。此处只放行 0F 20，并只记录脱敏后的回应。
            return Read(new ExpansionWire(link, PayloadLength, ReportLength, budget: WireBudgetMs), trace);
        }, WireBudgetMs + 250);
    }

    internal static ReferenceBatteryProtocol.Reading Decode(byte[] payload)
    {
        if (payload is not { Length: > BatteryOffset and <= PayloadLength } ||
            payload[0] != 0x0F || payload[1] != 0x20)
            return null;
        int level = payload[BatteryOffset] & 0x7F;
        bool charging = (payload[BatteryOffset] & 0x80) != 0;
        if (level > 100) return null;
        if (level == 0 && !charging)
            return new(-1, false, false, ReferenceBatteryProtocol.State.Sleep, "MSI GM31 has no live battery");
        return Value(level, charging, "MSI GM31 battery status") with { Model = Model };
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
                // 纯零填充的 Output 回显也满足 0F 20 帧头，不能当成设备离线应答。
                var reply = wire.Wait(raw => !raw.AsSpan().SequenceEqual(BatteryRequest.AsSpan(1)) &&
                    (reading = Decode(raw)) != null, ReplyTimeoutMs);
                if (wire.Link.Now - start > ReplyTimeoutMs) throw new IOException("MSI GM31 response arrived late");
                if (trace != null)
                    trace.Add(ResponseStage, true, raw: PassiveBatteryNotifications.Mask(reply, 0, 1, BatteryOffset), keep: true);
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
