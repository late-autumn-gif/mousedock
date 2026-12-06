using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static MouseDock.Services.Detection.ExpansionFacts;

namespace MouseDock.Services.Detection;

internal static class RapooVt9Pro1kProtocol
{
    internal const string Family = "RapooVt9Pro1k";
    internal const string Reader = "ExtraMouse:" + Family;
    internal const string Model = "雷柏 VT9 PRO";
    internal const string ListenStage = "vt9pro-1k-listen";
    internal const string InputStage = "vt9pro-1k-response";
    internal const byte ReportId = 0xBB;
    internal const int ReportLength = 7;
    internal const int ListenTimeoutMs = 3500;

    // GameDev 的型号表中 185A = VT9PRO_WIRELESS，VT9S_WIRELESS 则为 1851。
    internal static bool IsReceiver(ushort vid, ushort pid) => vid == 0x24AE && pid == 0x185A;

    internal static bool MatchesProduct(string product) =>
        string.Equals(product?.Trim(), "Rapoo Gaming Device", StringComparison.OrdinalIgnoreCase);

    internal static bool MatchesCollection(string label, ushort page, ushort usage, int input, int output, int feature) =>
        (label == "MI_01" || label?.StartsWith("MI_01/COL_", StringComparison.Ordinal) == true) &&
        page == 0xFF00 && usage == 2 && input == ReportLength && output == ReportLength && feature == 0;

    private static bool Matches(HidDiscovery.VendorCollectionInfo channel)
    {
        if (channel?.Path == null || !IsReceiver(channel.Vid, channel.Pid) || !MatchesProduct(channel.Product))
            return false;
        HidInventory.ParsePath(channel.Path, out _, out _, out string label);
        return MatchesCollection(label, channel.UsagePage, channel.Usage, channel.Input, channel.Output, channel.Feature);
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
        if (!IsReceiver(vid, pid) || !MatchesProduct(product) || SelectChannel(instance, channels) is not { } channel)
            return ReferenceBatteryProtocol.Reading.Failed("VT9 PRO 1K missing or ambiguous USB battery collection");

        return ReferenceQueryGate.Run(instance + ":" + Family, () =>
        {
            using var link = new VendorProtocol.ExpansionHidLink(new(Family, Matches,
                (_, metadata) => Require(metadata.HasInput(ReportId, ReportLength), "VT9 PRO 1K Input BB descriptor missing"),
                Passive: true), channel, trace);
            return Read(new ExpansionWire(link, ReportLength, 0, budget: ListenTimeoutMs + 250), trace);
        }, ListenTimeoutMs + 500);
    }

    // 公开实机只确认了帧头与百分比。中间字节不用于识别型号或判断充电。
    internal static int? Decode(byte[] raw) => raw is { Length: ReportLength } &&
        raw[0] == ReportId && raw[1] == 0xB0 && raw[6] is >= 1 and <= 100 ? raw[6] : null;

    internal static ReferenceBatteryProtocol.Reading Read(ExpansionWire wire, BatteryReplay.Trace trace)
    {
        trace?.Add(ListenStage, true);
        long started = wire.Link.Now;
        try
        {
            var raw = wire.Wait(data => Decode(data).HasValue, ListenTimeoutMs);
            if (wire.Link.Now - started > ListenTimeoutMs) throw new IOException("VT9 PRO 1K report arrived late");
            trace?.Add(InputStage, true, raw: PassiveBatteryNotifications.Mask(raw, 0, 1, 6), keep: true);
            return Value(raw[6], diagnostic: "VT9 PRO 1K live percentage; charging unknown") with { Model = Model };
        }
        catch (IOException)
        {
            trace?.Add("vt9pro-1k-response-deadline", false);
            throw;
        }
    }
}
