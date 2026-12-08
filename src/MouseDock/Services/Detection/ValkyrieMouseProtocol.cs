using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static MouseDock.Services.Detection.ExpansionFacts;

namespace MouseDock.Services.Detection;

internal static class ValkyrieMouseProtocol
{
    internal const string Family = "ValkyrieLegacy64";
    internal const string Reader = "ExtraMouse:" + Family;
    internal const ushort Vid = 0x374A;
    internal const byte ReportId = 3;
    internal const int FeatureLength = 64;
    internal const int ReplyLength = 16;
    internal const int ReplyBudgetMs = 400;
    internal const string RequestStage = "vk-legacy-query";
    internal const string IdentityStage = "vk-legacy-identity";
    internal const string BatteryStage = "vk-legacy-battery";

    internal sealed record Profile(ushort Pid, string Model, ulong Uuid, bool Wired, bool HighDpi = false)
    {
        internal DpiProfile Dpi => new(Vid, Pid, 0xFF00, 1, Model, DpiFamily.ValkyrieLegacy64, Wired);
    }

    // Valkyrie VK 1.0.4.5 config.xml. The M5 PRO A328/A329 generation uses a different protocol.
    private static readonly Profile[] profiles =
    [
        new(0xA301, "VK M1 PRO", 0x090000000009, true, true),
        new(0xA302, "VK M1 PRO", 0x090000000009, false, true),
        new(0xA304, "VK M2",     0x09000000000D, true),
        new(0xA305, "VK M2",     0x09000000000D, false),
        new(0xA307, "VK M2 PRO", 0x090000000003, true, true),
        new(0xA308, "VK M2 PRO", 0x090000000003, false, true),
        new(0xA312, "VK M3",     0x09000000001E, true),
        new(0xA313, "VK M3",     0x09000000001E, false),
        new(0xA315, "VK M3 PRO", 0x090000000022, true, true),
        new(0xA316, "VK M3 PRO", 0x090000000022, false, true),
        new(0xA324, "VK M5 PRO", 0x09000000005D, true, true),
        new(0xA325, "VK M5 PRO", 0x09000000005D, false, true),
        new(0xA327, "VK M5 PRO", 0x09000000005D, false, true)
    ];

    internal static Profile Find(ushort vid, ushort pid) =>
        vid == Vid ? Array.Find(profiles, p => p.Pid == pid) : null;

    internal static bool MatchesCollection(ushort page, ushort usage, int feature) =>
        page is 0xFF00 or 0xFF06 && usage == 1 && feature == FeatureLength;

    private static bool MatchesCollection(HidDiscovery.VendorCollectionInfo c) =>
        c != null && MatchesCollection(c.UsagePage, c.Usage, c.Feature);

    internal static ReferenceBatteryProtocol.Reading ReadDevice(ushort vid, ushort pid, string product,
        IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels, BatteryReplay.Trace trace)
    {
        string instance = InstanceScope.Current;
        if (Find(vid, pid) is not { } profile || string.IsNullOrEmpty(instance))
            return ReferenceBatteryProtocol.Reading.Failed("Valkyrie physical USB identity unavailable");
        var candidates = (channels ?? []).Where(c => MatchesCollection(c) && c.Vid == vid && c.Pid == pid &&
            InstanceScope.MatchesUsbInstance(instance, c.Path, vid, pid)).ToArray();
        if (candidates.Length is < 1 or > 4)
            return ReferenceBatteryProtocol.Reading.Failed("Valkyrie missing or ambiguous Feature collections");

        return ReferenceQueryGate.Run(instance + ":" + Family, () =>
        {
            var rules = new ExpansionHidRules(Family, MatchesCollection, (_, _) => { }, FeatureOnly: true);
            VendorProtocol.ExpansionHidLink selected = null;
            try
            {
                foreach (var candidate in candidates)
                {
                    var link = new VendorProtocol.ExpansionHidLink(rules, candidate, trace);
                    if (!link.Metadata.HasFeature(ReportId, FeatureLength))
                    {
                        link.Dispose();
                        continue;
                    }
                    if (selected != null)
                    {
                        link.Dispose();
                        return ReferenceBatteryProtocol.Reading.Failed("Multiple Valkyrie Feature 03 collections");
                    }
                    selected = link;
                }
                return selected == null
                    ? ReferenceBatteryProtocol.Reading.Failed("Valkyrie Feature 03 descriptor unavailable")
                    : ReadBattery(profile, selected, trace);
            }
            finally { selected?.Dispose(); }
        }, 1900);
    }

    internal static byte[] IdentityRequest() => Frame(0, 1, 0x47, 0);
    internal static byte[] BatteryRequest() => Frame(0, 2, 0x4F, 0x81);
    internal static byte[] PageRequest(int page) => Frame(0, (byte)(0x0A + page), 0x4F, (byte)(0x40 + page));

    internal static byte[] Frame(byte length, byte type, byte command, byte probe)
    {
        var frame = Packet(FeatureLength, ReportId, 0, 0x50, length, type, command, probe);
        Sign(frame);
        return frame;
    }

    internal static void Sign(byte[] frame) => frame[1] = Checksum(frame);
    private static byte Checksum(byte[] frame)
    {
        int sum = 0;
        foreach (byte b in frame.AsSpan(2)) sum += b;
        return unchecked((byte)sum);
    }

    internal static bool ValidRequest(byte[] frame) =>
        frame is { Length: FeatureLength } && frame[0] == ReportId &&
        frame[2] == 0x50 && frame[1] == Checksum(frame);

    internal static bool IsReply(byte[] frame, byte type, byte probe) =>
        frame != null && frame.Length is ReplyLength or FeatureLength &&
        frame[0] == ReportId && frame[1] == 0x50 && frame[2] == 0 && frame[3] == 0x0B &&
        frame[4] == type && frame[5] == probe;

    internal static bool IsIdentity(Profile profile, byte[] frame) =>
        IsReply(frame, 1, 0x47) && frame[6] == 1 &&
        (BinaryPrimitives.ReadUInt64BigEndian(frame.AsSpan(7, 8)) >> 16) == profile.Uuid;

    internal static int? DecodeBattery(byte[] frame)
    {
        if (!IsReply(frame, 2, 1) || frame[6] == 0 || (frame[6] & 0x7F) > 100) return null;
        return frame[6] & 0x7F;
    }

    internal static byte[] Exchange(ReferenceBatteryProtocol.ILink link, byte[] request, Func<byte[], bool> match,
        BatteryReplay.Trace trace = null, string stage = null, int retain = 0)
    {
        long end = link.Now + ReplyBudgetMs;
        bool sent = link.SetFeature(request);
        trace?.Add(RequestStage, sent, raw: request, keep: true);
        if (!sent) throw new IOException("瓦尔基里 Feature 查询发送失败");
        for (int attempt = 0; attempt < 3 && link.Now < end; attempt++)
        {
            link.Delay(attempt == 0 ? 100 : 45);
            var reply = link.GetFeature(ReportId, FeatureLength);
            if (link.Now > end || !match(reply)) continue;
            if (trace != null)
            {
                // 记录协议头、型号编号或电量字节。其余硬件字段不导出。
                var redacted = new byte[ReplyLength];
                reply.AsSpan(0, retain).CopyTo(redacted);
                trace.Add(stage, true, raw: redacted, keep: true);
            }
            return reply;
        }
        trace?.Add(stage, false);
        throw new TimeoutException("瓦尔基里设备未返回匹配的 Feature 回复");
    }

    internal static void ConfirmReceiver(Profile profile, ReferenceBatteryProtocol.ILink link, BatteryReplay.Trace trace = null)
    {
        if (!profile.Wired)
            Exchange(link, IdentityRequest(), frame => IsIdentity(profile, frame), trace, IdentityStage, 13);
    }

    internal static ReferenceBatteryProtocol.Reading ReadBattery(Profile profile, ReferenceBatteryProtocol.ILink link,
        BatteryReplay.Trace trace = null)
    {
        // 接收器在鼠标离线时仍会枚举。前后核对同一型号，防止切换或离线后沿用旧电量。
        ConfirmReceiver(profile, link, trace);
        byte[] response = null;
        try
        {
            response = Exchange(link, BatteryRequest(), frame => DecodeBattery(frame).HasValue, trace, BatteryStage, 7);
        }
        catch (Exception ex) when (!profile.Wired && ex is (IOException or TimeoutException))
        {
            // 电量未知时仍单独核对鼠标在线身份，DPI 设置可独立使用。
        }
        ConfirmReceiver(profile, link, trace);
        return response == null
            ? new(-1, false, false, ReferenceBatteryProtocol.State.Online,
                "Valkyrie mouse confirmed online; battery unavailable", profile.Model) { MouseTypeConfirmed = true }
            : Reading(profile, response);
    }

    internal static ReferenceBatteryProtocol.Reading Reading(Profile profile, byte[] response) =>
        Value(DecodeBattery(response).Value, (response[6] & 0x80) != 0, "Valkyrie Feature 03 device-reported battery")
        with { Model = profile.Model, MouseTypeConfirmed = true };
}
