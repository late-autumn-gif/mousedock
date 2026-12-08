using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static MouseDock.Services.Detection.ExpansionFacts;

namespace MouseDock.Services.Detection;

internal static class RapooMouseStatusProtocol
{
    internal const ushort Vendor = 0x24AE;
    internal const int ListenTimeoutMs = 3500;
    internal sealed record Profile(ushort Pid, string Family, string Model, string TracePrefix,
        ushort MousePid = 0, byte BbVariant = 0, string Product = null, bool ChargingVerified = false, int DpiMaximum = 0)
    {
        internal string Reader => "ExtraMouse:" + Family;
        internal string ListenStage => TracePrefix + "-listen";
        internal string InputStage => TracePrefix + "-response";
        internal byte ReportId => MousePid == 0 ? (byte)0xBB : (byte)7;
        internal ushort ReportLength => MousePid == 0 ? (ushort)7 : (ushort)19;

        internal bool MatchesCollection(string product, string label, ushort page, ushort usage, int input, int output, int feature) =>
            (Product == null || Name(product) == Name(Product)) &&
            (label == "MI_01" || label?.StartsWith("MI_01/COL_", StringComparison.Ordinal) == true) &&
            page == 0xFF00 && usage == 2 && input == ReportLength &&
            (output == ReportLength || Pid == 0x14A5 && output == 0) && feature == 0;
    }

    internal static readonly Profile Vt3sV2 = new(0x1464, "RapooVt3sV2", "雷柏 VT3S V2", "vt3sv2",
        MousePid: 0x4664, DpiMaximum: 45000);
    internal static readonly Profile Vt3V2 = new(0x1462, "RapooVt3V2", "雷柏 VT3 V2", "vt3v2", MousePid: 0x4662);
    internal static readonly Profile Vt3ProV2 = new(0x14A5, "RapooVt3ProV2", "雷柏 VT3 PRO V2", "vt3prov2",
        MousePid: 0x46A5, ChargingVerified: true);
    internal static readonly Profile Vt9Pro1k = new(0x185A, "RapooVt9Pro1k", "雷柏 VT9 PRO", "vt9pro-1k",
        BbVariant: 0x42, Product: "Rapoo Gaming Device", ChargingVerified: true);
    internal static readonly Profile Vt9Pro1601 = new(0x1601, "RapooVt9Pro1601", "雷柏 VT9 PRO", "vt9pro-1601",
        BbVariant: 0x43, Product: "HID KEYBOARD DEVICE");
    internal static readonly Profile Vt9Pro1211 = new(0x1211, "RapooVt9Pro1211", "雷柏 VT9 PRO", "vt9pro-1211",
        BbVariant: 0x51, Product: "Rapoo Gaming Device");

    private static readonly Profile[] Profiles = [Vt3sV2, Vt3V2, Vt3ProV2, Vt9Pro1k, Vt9Pro1601, Vt9Pro1211];
    internal static Profile Find(ushort vid, ushort pid) => vid == Vendor ? Profiles.FirstOrDefault(p => p.Pid == pid) : null;
    internal static Profile FindReader(string reader) => Profiles.FirstOrDefault(p => p.Reader == reader);

    private static bool Matches(Profile profile, HidDiscovery.VendorCollectionInfo channel)
    {
        if (channel?.Path == null || channel.Vid != Vendor || channel.Pid != profile.Pid) return false;
        HidInventory.ParsePath(channel.Path, out _, out _, out string label);
        return profile.MatchesCollection(channel.Product, label, channel.UsagePage, channel.Usage,
            channel.Input, channel.Output, channel.Feature);
    }

    internal static HidDiscovery.VendorCollectionInfo SelectChannel(Profile profile, string instance,
        IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels)
    {
        if (string.IsNullOrEmpty(instance) || channels == null) return null;
        var matches = channels.Where(c => Matches(profile, c) &&
            InstanceScope.MatchesUsbInstance(instance, c.Path, c.Vid, c.Pid)).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    internal static ReferenceBatteryProtocol.Reading ReadDevice(ushort vid, ushort pid, string product,
        IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels, BatteryReplay.Trace trace)
    {
        string instance = InstanceScope.Current;
        var profile = Find(vid, pid);
        if (profile == null || profile.Product != null && Name(profile.Product) != Name(product) ||
            SelectChannel(profile, instance, channels) is not { } channel)
            return ReferenceBatteryProtocol.Reading.Failed("Rapoo mouse missing or ambiguous USB battery collection");

        return ReferenceQueryGate.Run(instance + ":" + profile.Family, () =>
        {
            using var link = new VendorProtocol.ExpansionHidLink(new(profile.Family, c => Matches(profile, c),
                (_, metadata) => Require(metadata.HasInput(profile.ReportId, profile.ReportLength),
                    "Rapoo mouse battery input descriptor missing"), Passive: true), channel, trace);
            return Read(profile, new ExpansionWire(link, profile.ReportLength, 0, budget: ListenTimeoutMs + 250), trace);
        }, ListenTimeoutMs + 500);
    }

    internal static ReferenceBatteryProtocol.Reading Decode(Profile profile, byte[] raw, bool allowLegacyReplay = false)
    {
        if (raw?.Length != profile.ReportLength || raw[0] != profile.ReportId) return null;
        if (profile.MousePid != 0)
        {
            if ((raw[1] & 0x0F) != 0 || (raw[18] & 0x80) == 0 || U16(raw, 13) != profile.MousePid ||
                raw[8] is < 1 or > 100 || raw[7] != 1 && !(profile.ChargingVerified && raw[7] == 2)) return null;
            return Value(raw[8], profile.ChargingVerified ? raw[7] == 2 : null,
                "Fresh Rapoo Input 07 battery status") with { Model = profile.Model };
        }

        if (raw[1] != 0xB0 || raw[6] is < 1 or > 100) return null;
        // 旧版 1K 诊断只保存了帧头和电量字段，仍可复算电量，但无法恢复充电状态。
        if (allowLegacyReplay && profile == Vt9Pro1k && raw.AsSpan(2, 4).IndexOfAnyExcept((byte)0) < 0)
            return Value(raw[6], diagnostic: "Legacy Rapoo BB battery evidence") with { Model = profile.Model };

        if (raw[2] != profile.BbVariant || raw[5] != 1 && !(profile.ChargingVerified && raw[5] == 2))
            return null;
        return Value(raw[6], profile.ChargingVerified ? raw[5] == 2 : null,
            "Fresh Rapoo Input BB battery status") with { Model = profile.Model };
    }

    internal static ReferenceBatteryProtocol.Reading Read(Profile profile, ExpansionWire wire, BatteryReplay.Trace trace)
    {
        trace?.Add(profile.ListenStage, true);
        long start = wire.Link.Now;
        try
        {
            var raw = wire.Wait(b => Decode(profile, b) != null, ListenTimeoutMs);
            if (wire.Link.Now - start > ListenTimeoutMs) throw new IOException("Rapoo battery report arrived late");
            // 保留判定型号、在线、状态和电量的最少字段，隐藏 DPI、信号强度及其它字段。
            byte[] sample;
            if (profile.MousePid == 0) sample = PassiveBatteryNotifications.Mask(raw, 0, 1, 2, 5, 6);
            else
            {
                sample = PassiveBatteryNotifications.Mask(raw, 0, 1, 7, 8, 13, 14, 18);
                sample[1] &= 0x0F;
                sample[18] &= 0x80;
            }
            trace?.Add(profile.InputStage, true, raw: sample, keep: true);
            var result = Decode(profile, raw);
            return profile.DpiMaximum == 0 ? result :
                RapooStatusDpi.Attach(result, raw, profile.MousePid, false, profile.DpiMaximum);
        }
        catch (IOException)
        {
            trace?.Add(profile.TracePrefix + "-response-deadline", false);
            throw;
        }
    }
}
