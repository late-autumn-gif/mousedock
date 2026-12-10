using System;
using System.Collections.Generic;
using System.Linq;
using MouseDock.Models;
using static MouseDock.Services.Detection.ExpansionFacts;
using Reading = MouseDock.Services.Detection.ReferenceBatteryProtocol.Reading;
using State = MouseDock.Services.Detection.ReferenceBatteryProtocol.State;

namespace MouseDock.Services.Detection;

internal static class HeadsetExpansionSteelSeries
{
    internal const string Family = "SteelSeriesArctisStatus";
    private const ushort Vendor = 0x1038;
    private const byte StatusCommand = 0xB0;
    internal const string RequestStage = "arctis-status-request";
    internal const string ResponseStage = "arctis-status-response";

    internal enum Layout { Arctis7Plus, Nova3P, Nova7Steps, Nova7Percent, Omni, GameBuds, NovaProBase }
    internal readonly record struct Profile(string Model, Layout BatteryLayout, bool NewModel = false)
    {
        internal byte ReportId => BatteryLayout switch { Layout.Omni => 1, Layout.NovaProBase => 6, _ => 0 };
        internal int Interface => BatteryLayout == Layout.NovaProBase ? 4 : 3;
    }

    internal static Profile? Find(ushort vid, ushort pid) => vid == Vendor ? pid switch
    {
        0x220E => new("SteelSeries Arctis 7+", Layout.Arctis7Plus),
        0x2212 => new("SteelSeries Arctis 7P+", Layout.Arctis7Plus, true),
        0x2216 => new("SteelSeries Arctis 7X+", Layout.Arctis7Plus, true),
        0x2236 => new("SteelSeries Arctis 7+ Destiny 2 Edition", Layout.Arctis7Plus, true),
        0x12E0 => new("SteelSeries Arctis Nova Pro Wireless", Layout.NovaProBase, true),
        0x12E5 or 0x225D => new("SteelSeries Arctis Nova Pro Wireless X", Layout.NovaProBase, true),
        0x2244 or 0x2270 => new("SteelSeries Arctis Nova Elite", Layout.Omni, true),
        0x2269 => new("SteelSeries Arctis Nova 3P Wireless", Layout.Nova3P),
        0x2202 => new("SteelSeries Arctis Nova 7", Layout.Nova7Steps),
        0x22A1 => new("SteelSeries Arctis Nova 7", Layout.Nova7Percent),
        0x2290 => new("SteelSeries Arctis Nova Pro Omni", Layout.Omni),
        0x230A => new("SteelSeries Arctis GameBuds", Layout.GameBuds),
        0x227E => new("SteelSeries Arctis Nova 7 Gen 2", Layout.Nova7Percent, true),
        0x2206 or 0x22A4 => new("SteelSeries Arctis Nova 7X", Layout.Nova7Steps, true),
        0x2258 or 0x229E or 0x22A5 or 0x22AD => new("SteelSeries Arctis Nova 7X", Layout.Nova7Percent, true),
        0x220A => new("SteelSeries Arctis Nova 7P", Layout.Nova7Steps, true),
        0x22A7 => new("SteelSeries Arctis Nova 7P", Layout.Nova7Percent, true),
        0x223A => new("SteelSeries Arctis Nova 7 Diablo IV", Layout.Nova7Steps, true),
        0x22A9 => new("SteelSeries Arctis Nova 7 Diablo IV", Layout.Nova7Percent, true),
        0x227A => new("SteelSeries Arctis Nova 7 World of Warcraft", Layout.Nova7Steps, true),
        0x22AB => new("SteelSeries Arctis Nova 7 World of Warcraft", Layout.Nova7Percent, true),
        0x2232 => new("SteelSeries Arctis Nova 5", Layout.Nova3P, true),
        0x2253 => new("SteelSeries Arctis Nova 5X", Layout.Nova3P, true),
        0x226D => new("SteelSeries Arctis Nova 3X Wireless", Layout.Nova3P, true),
        0x2317 => new("SteelSeries Arctis GameBuds X", Layout.GameBuds, true),
        _ => null
    } : null;

    internal static ExtraDeviceRoutes.Route FindRoute(ushort vid, ushort pid) => Find(vid, pid) is { } profile
        ? new(DeviceKind.Headset, Family, "2.4G")
        { Query = ReadNative, LiveSampleName = profile.NewModel ? profile.Model : null } : null;

    internal static bool Matches(HidDiscovery.VendorCollectionInfo channel, Profile profile)
    {
        HidInventory.ParsePath(channel.Path, out _, out _, out string label);
        return Find(channel.Vid, channel.Pid) == profile &&
            FitsCollection(profile, label, channel.UsagePage, channel.Usage, channel.Input, channel.Output);
    }

    internal static bool FitsCollection(Profile profile, string label, ushort page, ushort usage, int input, int output) =>
        (label == $"MI_{profile.Interface:X2}" || label?.StartsWith($"MI_{profile.Interface:X2}/COL_", StringComparison.Ordinal) == true) &&
        page == 0xFFC0 && usage == 1 &&
        (profile.ReportId == 0
            ? input is 64 or 65 && output is 64 or 65
            : input == 64 && output == 64);

    internal static void Validate(HidDiscovery.VendorCollectionInfo channel, ExpansionHidMetadata metadata, Profile profile)
    {
        int prefix = profile.ReportId == 0 ? 1 : 0;
        Require(Matches(channel, profile) && metadata.HasInput(profile.ReportId, channel.Input - prefix) &&
            metadata.HasOutput(profile.ReportId, channel.Output - prefix), "Arctis 状态报告编号或长度不匹配");
        metadata.UnnumberedInput = prefix != 0;
    }

    internal static bool AllowsOutput(byte[] packet, byte reportId, int length) =>
        packet?.Length == length && length is 64 or 65 && packet[0] == reportId &&
        packet[1] == StatusCommand && !packet.AsSpan(2).ContainsAnyExcept((byte)0);

    internal static Reading Read(ExpansionWire wire, Profile profile, BatteryReplay.Trace trace = null)
    {
        Reading result = null;
        var request = Packet(wire.Output, profile.ReportId, StatusCommand);
        wire.Drain();
        wire.Send(request);
        trace?.Add(RequestStage, true, raw: request, keep: true);
        var raw = wire.Wait(reply =>
        {
            if (reply.AsSpan().SequenceEqual(request)) return false;
            result = Decode(profile, reply, wire.Input);
            return result != null;
        }, budget: 900);
        byte[] sample = profile.BatteryLayout switch
        {
            Layout.Omni => PassiveBatteryNotifications.Mask(raw, 0, 1, 6, 14, 15),
            Layout.NovaProBase => PassiveBatteryNotifications.Mask(raw, 0, 1, 6, 15),
            Layout.GameBuds => PassiveBatteryNotifications.Mask(raw, 0, 3, 4, 5, 6),
            _ => ExpansionFacts.Packet(raw.Length, raw[..5])
        };
        trace?.Add(ResponseStage, true, raw: sample, keep: true);
        return result;
    }

    internal static Reading Decode(Profile profile, ReadOnlySpan<byte> reply, int length)
    {
        if (length is not (63 or 64) || reply.Length != length) return null;
        if (profile.BatteryLayout == Layout.NovaProBase)
        {
            if (length != 64 || reply[0] != 6 || reply[1] != StatusCommand) return null;
            if (reply[15] == 1) return Offline();
            if (reply[6] > 8 || reply[15] is not (2 or 8)) return null;
            return Value(reply[6] * 100 / 8, reply[15] == 2, "Arctis 底座上报的九档耳机电量") with
            { Model = profile.Model, IsBatteryEstimated = true };
        }
        if (profile.ReportId == 1)
            return length == 64 && reply[0] == 1 && reply[1] == StatusCommand ? DecodeOmni(profile, reply) : null;
        if (reply[0] != StatusCommand) return null;
        if (profile.BatteryLayout == Layout.GameBuds) return DecodeBuds(profile, reply);

        byte link = reply[1];
        if (link > 3) return null;
        bool sevenPlus = profile.BatteryLayout == Layout.Arctis7Plus;
        if (sevenPlus ? link == 1 : link != 3) return Offline();

        bool nova3P = profile.BatteryLayout == Layout.Nova3P;
        int charge = reply[nova3P ? 4 : 3];
        int value = reply[nova3P ? 3 : 2];
        bool discrete = sevenPlus || profile.BatteryLayout == Layout.Nova7Steps;
        if (charge > 3 || value > (discrete ? 4 : 100)) return null;
        if (profile.NewModel && !nova3P && charge == 0) return Offline();
        // With no link or charge signal, an all-zero 7+ status carries no battery evidence.
        if (sevenPlus && link == 0 && charge == 0 && value == 0) return Offline();
        // The two documented Nova 7 implementations disagree on charge code 2.
        bool? charging = charge switch { 1 => true, 3 => false, 2 when sevenPlus || nova3P => false, _ => null };
        return discrete
            ? Value(value * 25, charging, "Arctis 设备上报的五档电量") with { Model = profile.Model, IsBatteryEstimated = true }
            : Value(value, charging, "Arctis 设备上报电量") with { Model = profile.Model };
    }

    private static Reading DecodeOmni(Profile profile, ReadOnlySpan<byte> reply)
    {
        byte link = reply[14];
        if (link is 1 or 2 or 4) return Offline();
        if (link != 8 || reply[6] > 100 || reply[15] is not (1 or 2 or 4 or 8)) return null;
        bool? charging = reply[15] switch { 2 => true, 4 or 8 => false, _ => null };
        return Value(reply[6], charging, "Arctis GameHub 上报的耳机电量") with { Model = profile.Model };
    }

    private static Reading DecodeBuds(Profile profile, ReadOnlySpan<byte> reply)
    {
        if (reply[3] > 3 || reply[4] > 3) return null;
        bool leftOnline = reply[3] == 3;
        bool rightOnline = reply[4] == 3;
        if (!leftOnline && !rightOnline) return Offline();
        if (leftOnline && reply[5] > 100 || rightOnline && reply[6] > 100) return null;
        int level = leftOnline && rightOnline ? Math.Min(reply[5], reply[6]) : reply[leftOnline ? 5 : 6];
        return Value(level, diagnostic: "Arctis 已连接耳塞的最低电量") with { Model = profile.Model };
    }

    private static Reading Offline() => new(-1, false, false, State.Sleep, "Arctis 耳机未连接或已休眠");

    internal static Reading ReadNative(ushort vid, ushort pid, string product,
        IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels, BatteryReplay.Trace trace)
    {
        string instance = InstanceScope.Current;
        if (string.IsNullOrEmpty(instance) || Find(vid, pid) is not { } profile || channels == null)
            return Reading.Failed("Arctis 未确认接收器实例");
        var selected = channels.Where(c => c != null && c.Vid == vid && c.Pid == pid &&
            InstanceScope.MatchesUsbInstance(instance, c.Path, vid, pid) && Matches(c, profile)).ToArray();
        if (selected.Length != 1) return Reading.Failed("Arctis 缺少唯一的状态查询集合");
        var channel = selected[0];
        return ReferenceQueryGate.Run(instance + ":arctis-status", () =>
        {
            try
            {
                var rules = new ExpansionHidRules(Family, c => Matches(c, profile), (c, m) => Validate(c, m, profile),
                    NumberedByteArrays: profile.BatteryLayout == Layout.NovaProBase,
                    OutputAllowed: packet => AllowsOutput(packet, profile.ReportId, channel.Output));
                using var link = new VendorProtocol.ExpansionHidLink(rules, channel, trace);
                return Read(new ExpansionWire(link, channel.Input - (profile.ReportId == 0 ? 1 : 0),
                    channel.Output, budget: 1500), profile, trace);
            }
            catch (Exception ex) { return Reading.Failed("Arctis：" + ex.Message); }
        }, 1800);
    }
}
