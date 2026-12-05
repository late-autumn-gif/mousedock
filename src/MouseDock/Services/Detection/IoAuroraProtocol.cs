using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static MouseDock.Services.Detection.ExpansionFacts;

namespace MouseDock.Services.Detection;

internal static class IoAuroraProtocol
{
    internal const ushort Vid = 0x3554, ReceiverPid = 0xFB08, WiredPid = 0xFB09;
    internal const string Model = "IO Aurora";
    internal const string ReceiverFamily = "IoAuroraReceiver";
    internal const string WiredFamily = "IoAuroraWired";
    internal const string ReceiverReader = "ExtraMouse:" + ReceiverFamily;
    internal const string WiredReader = "ExtraMouse:" + WiredFamily;
    internal const string RequestStage = "io-aurora-request";
    internal const string ResponseStage = "io-aurora-response";
    internal const int ReportLength = 17;
    internal const int ReplyTimeoutMs = 800;
    private const int WireBudgetMs = 2 * (ReplyTimeoutMs + 375);
    private const byte ReportId = 8;
    private static readonly byte[] BatteryRequest = CompxMouseBattery.CreateQuery();
    internal static readonly string RequestHex = Convert.ToHexString(BatteryRequest);

    internal static bool IsDevice(ushort vid, ushort pid, string product) =>
        vid == Vid && (pid switch
        {
            ReceiverPid => string.Equals(product?.Trim(), "IO Aurora Receiver", StringComparison.OrdinalIgnoreCase),
            WiredPid => string.Equals(product?.Trim(), Model, StringComparison.OrdinalIgnoreCase),
            _ => false
        });

    internal static bool MatchesCollection(string label, ushort page, ushort usage, int input, int output) =>
        (label == "MI_01" || label?.StartsWith("MI_01/COL_", StringComparison.Ordinal) == true) &&
        (page, usage, input, output) == (0xFF02, 2, ReportLength, ReportLength);

    private static bool Matches(ushort pid, HidDiscovery.VendorCollectionInfo channel)
    {
        if (channel?.Path == null || channel.Pid != pid || !IsDevice(channel.Vid, channel.Pid, channel.Product)) return false;
        HidInventory.ParsePath(channel.Path, out _, out _, out string label);
        return MatchesCollection(label, channel.UsagePage, channel.Usage, channel.Input, channel.Output);
    }

    internal static HidDiscovery.VendorCollectionInfo SelectChannel(ushort pid, string instance,
        IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels)
    {
        if (string.IsNullOrEmpty(instance) || channels == null) return null;
        var matches = channels.Where(c => Matches(pid, c) &&
            InstanceScope.MatchesUsbInstance(instance, c.Path, c.Vid, c.Pid)).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    internal static bool IsBatteryRequest(byte[] raw) => raw.AsSpan().SequenceEqual(BatteryRequest);

    internal static ReferenceBatteryProtocol.Reading ReadDevice(ushort vid, ushort pid, string product,
        IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels, BatteryReplay.Trace trace)
    {
        string instance = InstanceScope.Current;
        if (!IsDevice(vid, pid, product) || SelectChannel(pid, instance, channels) is not { } channel)
            return ReferenceBatteryProtocol.Reading.Failed("IO Aurora missing or ambiguous USB battery collection");

        string family = pid == ReceiverPid ? ReceiverFamily : WiredFamily;
        return ReferenceQueryGate.Run(instance + ":" + family, () =>
        {
            using var link = new VendorProtocol.ExpansionHidLink(new(family, c => Matches(pid, c),
                (_, metadata) => Require(metadata.HasInput(ReportId, ReportLength) &&
                    metadata.HasOutput(ReportId, ReportLength), "IO Aurora Input/Output Report 08 missing"),
                OutputAllowed: IsBatteryRequest), channel, trace);
            return Read(new ExpansionWire(link, ReportLength, ReportLength, budget: WireBudgetMs), trace);
        }, WireBudgetMs + 250);
    }

    internal static ReferenceBatteryProtocol.Reading Decode(byte[] raw)
    {
        if (raw is not { Length: ReportLength } || raw[2] != 0 || raw[7] > 3 ||
            !CompxMouseBattery.TryRead(raw, out int level, out _) || level > 100)
            return null;

        byte power = raw[7];
        // 无接线证据的零值可能出现在设备离线时。
        if (level == 0 && power != 1)
            return new(-1, false, false, ReferenceBatteryProtocol.State.Sleep, "IO Aurora has no live battery");

        if (level == 100 && power == 2)
            return new(level, true, true, ReferenceBatteryProtocol.State.Full, "IO Aurora battery status", Model);
        bool? charging = power switch { 0 => false, 1 or 2 => true, _ => null };
        return Value(level, charging, "IO Aurora battery status") with { Model = Model };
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
                if (wire.Link.Now - started > ReplyTimeoutMs) throw new IOException("IO Aurora response arrived late");
                if (trace != null)
                {
                    // 去掉电压和多余字段，重算校验以支持脱敏回放。
                    var visible = Packet(ReportLength, reply[..8]);
                    visible[^1] = CompxMouseBattery.ChecksumFor(visible.AsSpan(0, ReportLength - 1));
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
