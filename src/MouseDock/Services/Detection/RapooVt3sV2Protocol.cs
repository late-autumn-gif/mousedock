using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static MouseDock.Services.Detection.ExpansionFacts;

namespace MouseDock.Services.Detection;

internal static class RapooVt3sV2Protocol
{
    internal const string Family = "RapooVt3sV2";
    internal const string Reader = "ExtraMouse:" + Family;
    internal const string Model = "雷柏 VT3S V2";
    internal const string ListenStage = "vt3sv2-listen";
    internal const string InputStage = "vt3sv2-response";
    internal const int ReportLength = 19;
    internal const int ListenTimeoutMs = 3500;

    internal static bool IsCandidate(ushort vid, ushort pid) => vid == 0x24AE && pid == 0x1464;

    internal static bool MatchesCollection(string label, ushort page, ushort usage, int input, int output, int feature) =>
        (label == "MI_01" || label?.StartsWith("MI_01/COL_", StringComparison.Ordinal) == true) &&
        page == 0xFF00 && usage == 2 && input == ReportLength && output == ReportLength && feature == 0;

    private static bool Matches(HidDiscovery.VendorCollectionInfo channel)
    {
        if (channel?.Path == null || !IsCandidate(channel.Vid, channel.Pid)) return false;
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
        if (!IsCandidate(vid, pid) || SelectChannel(instance, channels) is not { } channel)
            return ReferenceBatteryProtocol.Reading.Failed("VT3S V2 missing or ambiguous USB battery collection");

        return ReferenceQueryGate.Run(instance + ":" + Family, () =>
        {
            using var link = new VendorProtocol.ExpansionHidLink(new(Family, Matches,
                (_, metadata) => Require(metadata.HasInput(7, ReportLength), "VT3S V2 Input 07 descriptor missing"),
                Passive: true), channel, trace);
            return Read(new ExpansionWire(link, ReportLength, 0), trace);
        }, ListenTimeoutMs + 500);
    }

    // 只接受实机样本验证过的状态值 1，并确认报文属于无线在线的 4664 鼠标。
    internal static int? Decode(byte[] raw) =>
        raw is { Length: ReportLength } && raw[0] == 7 && (raw[1] & 0x0F) == 0 &&
        raw[7] == 1 && raw[8] is >= 1 and <= 100 && U16(raw, 13) == 0x4664 &&
        (raw[18] & 0x80) != 0 ? raw[8] : null;

    internal static ReferenceBatteryProtocol.Reading Read(ExpansionWire input, BatteryReplay.Trace trace)
    {
        trace?.Add(ListenStage, true);
        long start = input.Link.Now;
        try
        {
            var raw = input.Wait(b => Decode(b).HasValue, ListenTimeoutMs);
            if (input.Link.Now - start > ListenTimeoutMs) throw new IOException("VT3S V2 report arrived late");
            // 仅保存复算电量和校验归属所需的字节。去除传感器类别、DPI、RSSI 与其他状态。
            var sample = PassiveBatteryNotifications.Mask(raw, 0, 1, 7, 8, 13, 14, 18);
            sample[1] &= 0x0F;
            sample[18] &= 0x80;
            trace?.Add(InputStage, true, raw: sample, keep: true);
            var result = Value(raw[8], diagnostic: "VT3S V2 device-reported percentage; charging unknown") with { Model = Model };
            return RapooStatusDpi.Attach(result, raw, 0x4664, false, 45000);
        }
        catch (IOException)
        {
            trace?.Add("vt3sv2-response-deadline", false);
            throw;
        }
    }
}
