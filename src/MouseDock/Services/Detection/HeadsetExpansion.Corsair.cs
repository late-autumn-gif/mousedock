using System;
using System.Collections.Generic;
using System.Linq;
using MouseDock.Models;
using static MouseDock.Services.Detection.ExpansionFacts;
using Reading = MouseDock.Services.Detection.ReferenceBatteryProtocol.Reading;
using State = MouseDock.Services.Detection.ReferenceBatteryProtocol.State;

namespace MouseDock.Services.Detection;

internal static class HeadsetExpansionCorsair
{
    internal const string Family = "CorsairReceiverStatus";
    private const ushort Corsair = 0x1B1C;
    private const byte StatusRequestId = 0xC9;
    private const byte StatusInputId = 0x64;
    private const byte WirelessOnline = 0xB1;
    private const int StatusLength = 5;

    internal sealed record Profile(string Model, bool VoidStatus = false);

    internal static Profile Find(ushort vid, ushort pid) => vid == Corsair ? pid switch
    {
        0x0A2B => new("Corsair VOID RGB Wireless", VoidStatus: true),
        0x0A14 => new("Corsair VOID PRO RGB Wireless", VoidStatus: true),
        0x0A51 or 0x0A55 => new("Corsair VOID RGB ELITE Wireless", VoidStatus: true),
        0x0A38 => new("Corsair HS70 Wireless"),
        0x0A4F => new("Corsair HS70 PRO Wireless"),
        _ => null
    } : null;

    internal static ExtraDeviceRoutes.Route FindRoute(ushort vid, ushort pid) => Find(vid, pid) != null
        ? new(DeviceKind.Headset, Family, "2.4G") { Query = ReadNative }
        : null;

    private static bool Matches(HidDiscovery.VendorCollectionInfo channel, ushort vid, ushort pid) =>
        channel.Vid == vid && channel.Pid == pid &&
        Mi(channel, 3) && channel.UsagePage == 0xFFC5 && channel.Usage == 1 &&
        channel.Input is >= StatusLength and <= 64 && channel.Output is >= 2 and <= 64;

    internal static HidDiscovery.VendorCollectionInfo SelectChannel(string instance, ushort vid, ushort pid,
        IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels)
    {
        if (string.IsNullOrEmpty(instance) || channels == null || Find(vid, pid) == null) return null;
        var matches = channels.Where(channel => channel != null && Matches(channel, vid, pid) &&
            InstanceScope.MatchesUsbInstance(instance, channel.Path, vid, pid)).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    internal static void ValidateReports(ExpansionHidMetadata metadata) =>
        Require(metadata.InputIds.Contains(StatusInputId) && !metadata.InputIds.Contains(0) &&
            metadata.OutputIds.Contains(StatusRequestId) && !metadata.OutputIds.Contains(0),
            "Corsair 缺少有编号的 64/C9 状态报告");

    internal static bool AllowsOutput(byte[] packet, int outputLength) =>
        outputLength is >= 2 and <= 64 && packet?.Length == outputLength &&
        packet[0] == StatusRequestId && packet[1] == StatusInputId &&
        !packet.AsSpan(2).ContainsAnyExcept((byte)0);

    internal static Reading Decode(Profile profile, ReadOnlySpan<byte> report)
    {
        if (report.Length < StatusLength || report[0] != StatusInputId || report[1] != 0 ||
            report[StatusLength..].ContainsAnyExcept((byte)0)) return null;

        byte status = report[4];
        if (status == 0 || report[3] is 0x10 or 0x26 or 0x31 or 0x33 or 0x34)
            return new(-1, false, false, State.Sleep, "Corsair 耳机未通过此接收器连接");

        // The high bit of the capacity byte is the microphone boom position.
        int level = report[2] & 0x7F;
        if (report[3] != WirelessOnline || level > 100 || status is not (1 or 2 or 4 or 5)) return null;

        // VOID documentation distinguishes full from charging. The HS70 sources disagree on code 04.
        if (status == 4 && profile.VoidStatus)
            return new(level, false, true, State.Full, "Corsair 接收器报告充满", profile.Model);
        return Value(level, status == 4 ? null : status == 5, "Corsair 接收器上报电量") with
        {
            Model = profile.Model
        };
    }

    internal static Reading Read(ExpansionWire wire, Profile profile)
    {
        Reading result = null;
        wire.Exchange(Packet(wire.Output, StatusRequestId, StatusInputId), reply =>
        {
            if (reply.Length > wire.Input) return false;
            result = Decode(profile, reply);
            return result != null;
        });
        return result;
    }

    private static Reading ReadNative(ushort vid, ushort pid, string product,
        IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels, BatteryReplay.Trace trace)
    {
        string instance = InstanceScope.Current;
        if (SelectChannel(instance, vid, pid, channels) is not { } channel)
            return Reading.Failed("Corsair 缺少唯一且属于本实例的状态集合");

        var profile = Find(vid, pid);
        var rules = new ExpansionHidRules(Family, candidate => Matches(candidate, vid, pid),
            (_, metadata) => ValidateReports(metadata), OutputAllowed: packet => AllowsOutput(packet, channel.Output));
        return ReferenceQueryGate.Run(instance + ":corsair-status", () =>
        {
            using var link = new VendorProtocol.ExpansionHidLink(rules, channel, trace);
            return Read(link.Wire(1400), profile);
        }, 1800);
    }
}
