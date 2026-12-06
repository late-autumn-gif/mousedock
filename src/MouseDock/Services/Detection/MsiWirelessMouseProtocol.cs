using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static MouseDock.Services.Detection.ExpansionFacts;

namespace MouseDock.Services.Detection;

internal static class MsiWirelessMouseProtocol
{
    internal const ushort Vid = 0x0DB0;
    internal const string Gm31Reader = "ExtraMouse:MsiGm31";
    internal const string Gm31ReceiverLabel = "MSI CLUTCH GM31 Receiver";

    internal sealed record Profile(ushort Pid, ushort UsagePage, ushort Usage, string Family, string Model,
        string TracePrefix, bool ChargingConfirmed)
    {
        internal string Reader => "ExtraMouse:" + Family;
        internal string RequestStage => TracePrefix + "-request";
        internal string ResponseStage => TracePrefix + "-response";
        internal bool MatchesDevice(ushort vid, ushort pid) => vid == Vid && pid == Pid;
    }

    internal static readonly Profile Gm31 = new(0x0D3C, 0xFF00, 1, "MsiGm31",
        "MSI CLUTCH GM31 LIGHTWEIGHT WIRELESS", "msi-gm31", ChargingConfirmed: true);
    internal static readonly Profile Versa = new(0x9E22, 0xFF0D, 0x00B0, "MsiVersa300Elite",
        "MSI VERSA 300 ELITE WIRELESS", "msi-versa-300", ChargingConfirmed: false);

    internal const int PayloadLength = 64;
    internal const int ReportLength = PayloadLength + 1;
    internal const int ReplyTimeoutMs = 1000;
    private const int WireBudgetMs = 2 * (ReplyTimeoutMs + 375);
    private const int BatteryOffset = 14;
    private static readonly byte[] BatteryRequest = Packet(ReportLength, 0, 0x0F, 0x20);
    internal static readonly string RequestHex = Convert.ToHexString(BatteryRequest);

    internal static Profile Find(ushort vid, ushort pid) =>
        Gm31.MatchesDevice(vid, pid) ? Gm31 : Versa.MatchesDevice(vid, pid) ? Versa : null;

    internal static Profile FindReader(string reader) =>
        reader == Gm31Reader ? Gm31 : reader == Versa.Reader ? Versa : null;

    internal static bool MatchesCollection(Profile profile, string label, ushort page, ushort usage, int input, int output) =>
        (label == "MI_01" || label?.StartsWith("MI_01/COL_", StringComparison.Ordinal) == true) &&
        (page, usage, input, output) == (profile.UsagePage, profile.Usage, ReportLength, ReportLength);

    private static bool Matches(Profile profile, HidDiscovery.VendorCollectionInfo channel)
    {
        if (channel?.Path == null || !profile.MatchesDevice(channel.Vid, channel.Pid)) return false;
        HidInventory.ParsePath(channel.Path, out _, out _, out string label);
        return MatchesCollection(profile, label, channel.UsagePage, channel.Usage, channel.Input, channel.Output);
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
            return ReferenceBatteryProtocol.Reading.Failed("MSI missing or ambiguous USB battery collection");

        return ReferenceQueryGate.Run(instance + ":" + profile.Family, () =>
        {
            using var link = new VendorProtocol.ExpansionHidLink(new(profile.Family, c => Matches(profile, c),
                (_, metadata) => Require(metadata.HasInput(0, PayloadLength) && metadata.HasOutput(0, PayloadLength),
                    "MSI unnumbered Input/Output reports missing"),
                UnnumberedInput: true, OutputAllowed: IsBatteryRequest), channel, trace);
            // MSI Center 的 41 80 会切换控制模式。此处只放行 0F 20，并只记录脱敏后的回应。
            return Read(profile, new ExpansionWire(link, PayloadLength, ReportLength, budget: WireBudgetMs), trace);
        }, WireBudgetMs + 250);
    }

    internal static ReferenceBatteryProtocol.Reading Decode(Profile profile, byte[] payload)
    {
        if (payload is not { Length: > BatteryOffset and <= PayloadLength } ||
            payload[0] != 0x0F || payload[1] != 0x20)
            return null;
        int level = payload[BatteryOffset] & 0x7F;
        bool charging = (payload[BatteryOffset] & 0x80) != 0;
        if (level > 100) return null;
        if (level == 0 && (!profile.ChargingConfirmed || !charging))
            return new(-1, false, false, ReferenceBatteryProtocol.State.Sleep, "MSI mouse has no live battery");
        return Value(level, profile.ChargingConfirmed ? charging : null, "MSI battery status") with { Model = profile.Model };
    }

    internal static ReferenceBatteryProtocol.Reading Read(Profile profile, ExpansionWire wire, BatteryReplay.Trace trace)
    {
        ReferenceBatteryProtocol.Reading Get()
        {
            wire.Drain();
            wire.Send((byte[])BatteryRequest.Clone());
            trace?.Add(profile.RequestStage, true, raw: BatteryRequest, keep: true);
            long start = wire.Link.Now;
            ReferenceBatteryProtocol.Reading reading = null;
            try
            {
                // 纯零填充的 Output 回显也满足 0F 20 帧头，不能当成设备离线应答。
                var reply = wire.Wait(raw => !raw.AsSpan().SequenceEqual(BatteryRequest.AsSpan(1)) &&
                    (reading = Decode(profile, raw)) != null, ReplyTimeoutMs);
                if (wire.Link.Now - start > ReplyTimeoutMs) throw new IOException("MSI response arrived late");
                if (trace != null)
                {
                    var visible = PassiveBatteryNotifications.Mask(reply, 0, 1, BatteryOffset);
                    if (!profile.ChargingConfirmed) visible[BatteryOffset] &= 0x7F;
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
