using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static MouseDock.Services.Detection.ExpansionFacts;
using Reading = MouseDock.Services.Detection.ReferenceBatteryProtocol.Reading;
using State = MouseDock.Services.Detection.ReferenceBatteryProtocol.State;

namespace MouseDock.Services.Detection;

internal static partial class ArbiterAkitsuProtocol
{
    internal const ushort Vid = 0x373E;
    internal const string Family = "ArbiterAkitsu";
    internal const string Reader = "ExtraMouse:" + Family;
    internal const int ReportLength = 65;
    internal const byte ReportId = 0;
    internal const int ReplyBudgetMs = 450;
    internal const string RequestStage = "akitsu-request";
    internal const string ResponseStage = "akitsu-response";
    internal const byte Firmware = 0x81, Battery = 0x83, ActiveProfile = 0x85;
    private const byte MouseTarget = 2;

    internal sealed record Profile(ushort Pid, ushort MousePid, string Model, int Maximum)
    {
        internal bool Wired => Pid == MousePid;
        internal DpiProfile Dpi => new(Vid, Pid, 0xFFFF, 0, Model, DpiFamily.ArbiterAkitsu, Wired);
    }

    private static readonly Profile[] Profiles =
    [
        new(0x0009, 0x0009, "Arbiter Studio Akitsu 3395", 26000),
        new(0x000A, 0x0009, "Arbiter Studio Akitsu 3395", 26000),
        new(0x0038, 0x0038, "Arbiter Studio Akitsu 3950", 30000),
        new(0x0039, 0x0038, "Arbiter Studio Akitsu 3950", 30000),
        new(0x0066, 0x0066, "Arbiter Studio Akitsu Medium 3950", 30000),
        new(0x0067, 0x0066, "Arbiter Studio Akitsu Medium 3950", 30000)
    ];

    internal static Profile Find(ushort vid, ushort pid) => vid == Vid ? Array.Find(Profiles, p => p.Pid == pid) : null;

    internal static bool MatchesCollection(ushort page, ushort usage, int feature) =>
        (page, usage, feature) == (0xFFFF, 0, ReportLength);

    private static bool Matches(HidDiscovery.VendorCollectionInfo c) =>
        c?.Path != null && c.Vid == Vid && Find(c.Vid, c.Pid) != null && MatchesCollection(c.UsagePage, c.Usage, c.Feature);

    internal static HidDiscovery.VendorCollectionInfo SelectChannel(ushort pid, string instance,
        IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels)
    {
        if (string.IsNullOrEmpty(instance) || channels == null) return null;
        var matches = channels.Where(c => Matches(c) && c.Pid == pid &&
            InstanceScope.MatchesUsbInstance(instance, c.Path, Vid, pid)).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    internal static Reading ReadDevice(ushort vid, ushort pid, string product,
        IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels, BatteryReplay.Trace trace)
    {
        string instance = InstanceScope.Current;
        if (Find(vid, pid) is not { } profile || SelectChannel(pid, instance, channels) is not { } channel)
            return Reading.Failed("Akitsu missing or ambiguous USB control collection");

        return ReferenceQueryGate.Run(instance + ":" + Family, () =>
        {
            using var link = new VendorProtocol.ExpansionHidLink(new(Family, Matches,
                (_, metadata) => Require(metadata.HasFeature(ReportId, 64), "Akitsu Feature 00 descriptor mismatch"),
                FeatureOnly: true), channel, trace);
            return ReadBattery(profile, link, trace);
        }, 1650);
    }

    internal static byte[] Request(byte page, byte command, byte declaredLength, params byte[] args)
    {
        var packet = Packet(ReportLength, ReportId, 0, 0, MouseTarget, declaredLength, page, command);
        args.CopyTo(packet, 7);
        return packet;
    }

    internal static byte[] IdentityRequest() => Request(0, Firmware, 16);
    internal static byte[] BatteryRequest() => Request(0, Battery, 2);

    private static ReadOnlySpan<byte> Payload(ReadOnlySpan<byte> report, byte page, byte command)
    {
        if (report.Length == ReportLength && report[0] == ReportId) report = report[1..];
        if (report.Length != 64 || report[0] != 0xA1 || report[1] != 0 || report[2] != MouseTarget ||
            report[3] is 0 or > 58 || report[4] != page || report[5] != command) return default;
        return report.Slice(6, report[3]);
    }

    internal static bool ConfirmsProfile(Profile profile, byte[] report)
    {
        var body = Payload(report, 0, Firmware);
        return body.Length is >= 6 and <= 16 && body[..4].ContainsAnyExcept((byte)0) &&
            !body[..4].SequenceEqual(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF }) &&
            BinaryPrimitives.ReadUInt16BigEndian(body[4..]) == profile.MousePid;
    }

    private static byte[] Query(ReferenceBatteryProtocol.ILink link, byte[] request, int minimum, int maximum,
        BatteryReplay.Trace trace = null)
    {
        Require(link.SetFeature(request), "Akitsu status request was not sent");
        trace?.Add(RequestStage, true, raw: request, keep: true);
        long start = link.Now;
        for (int attempt = 0; attempt < 5 && link.Now - start < ReplyBudgetMs; attempt++)
        {
            link.Delay(attempt == 0 ? 100 : 50);
            byte[] report = link.GetFeature(ReportId, ReportLength);
            if (link.Now - start > ReplyBudgetMs) break;
            if (report is [0, 0xA0, 0, MouseTarget, _, _, _, ..] && report.Length == ReportLength &&
                report[5] == request[5] && report[6] == request[6])
                throw new IOException("Akitsu mouse is asleep or not paired");
            var payload = Payload(report, request[5], request[6]);
            if (payload.Length < minimum || payload.Length > maximum) continue;
            if (trace != null)
            {
                // 保留固定头和解析所需字段，避免导出固件应答尾部或同一接口的其他数据。
                var visible = Packet(ReportLength, ReportId, 0xA1, 0, MouseTarget, (byte)minimum, request[5], request[6]);
                payload[..minimum].CopyTo(visible.AsSpan(7));
                trace.Add(ResponseStage, true, raw: visible, keep: true);
            }
            return report;
        }
        trace?.Add(ResponseStage + "-deadline", false);
        throw new TimeoutException("No fresh Akitsu reply for the requested command");
    }

    private static void Confirm(Profile profile, ReferenceBatteryProtocol.ILink link, BatteryReplay.Trace trace = null) =>
        Require(ConfirmsProfile(profile, Query(link, IdentityRequest(), 6, 16, trace)),
            "Akitsu mouse identity does not match this USB channel");

    internal static Reading DecodeBattery(Profile profile, byte[] report)
    {
        if (Payload(report, 0, Battery) is not [_, <= 100] body) return null;
        if (body[1] == 0 && !profile.Wired)
            return new(-1, false, false, State.Sleep, "Akitsu receiver battery unavailable");
        bool? charging = body[0] switch { 0 => false, 1 => true, _ => null };
        return Value(body[1], charging, "Akitsu live mouse battery") with { Model = profile.Model, MouseTypeConfirmed = true };
    }

    internal static Reading ReadBattery(Profile profile, ReferenceBatteryProtocol.ILink link, BatteryReplay.Trace trace)
    {
        Confirm(profile, link, trace);
        var reading = DecodeBattery(profile, Query(link, BatteryRequest(), 2, 2, trace));
        if (reading is not { Level: >= 0 }) return reading ?? Reading.Failed("Invalid Akitsu battery reply");
        Confirm(profile, link, trace);
        return reading;
    }
}
