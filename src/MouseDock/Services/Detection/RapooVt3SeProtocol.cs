using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static MouseDock.Services.Detection.ExpansionFacts;

namespace MouseDock.Services.Detection;

internal static class RapooVt3SeProtocol
{
    internal const string Family = "RapooVt3Se";
    internal const string Reader = "ExtraMouse:" + Family;
    internal const string Model = "Rapoo VT3SE";
    internal const string RequestStage = "vt3se-set-feature";
    internal const string ResponseStage = "vt3se-battery-response";
    internal const int InputLength = 8;
    internal const int FeatureLength = 9;
    internal const int ResponseTimeoutMs = 2000;
    internal static ReadOnlySpan<byte> Request => [0x00, 0x80, 0x01, 0, 0, 0, 0, 0, 0x7E];

    internal static bool IsCandidate(ushort vid, ushort pid) => vid == 0x24AE && pid == 0x189F;

    internal static bool MatchesCollection(string label, ushort page, ushort usage, int length, bool input)
    {
        string expected = input ? "MI_01" : "MI_02";
        return usage == 1 && page == (input ? 0xFF01 : 0xFF02) &&
            length == (input ? InputLength : FeatureLength) &&
            (label == expected || label?.StartsWith(expected + "/COL_", StringComparison.Ordinal) == true);
    }

    private static bool Matches(HidDiscovery.VendorCollectionInfo channel, bool input)
    {
        if (channel?.Path == null || !IsCandidate(channel.Vid, channel.Pid)) return false;
        HidInventory.ParsePath(channel.Path, out _, out _, out string label);
        return MatchesCollection(label, channel.UsagePage, channel.Usage, input ? channel.Input : channel.Feature, input);
    }

    internal static (HidDiscovery.VendorCollectionInfo Input, HidDiscovery.VendorCollectionInfo Trigger)? SelectChannels(
        string instance, IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels)
    {
        if (string.IsNullOrEmpty(instance) || channels == null) return null;
        var scoped = channels.Where(c => c != null && IsCandidate(c.Vid, c.Pid) &&
            InstanceScope.MatchesUsbInstance(instance, c.Path, c.Vid, c.Pid)).ToArray();
        var input = scoped.Where(c => Matches(c, input: true)).ToArray();
        var triggers = scoped.Where(c => Matches(c, input: false)).ToArray();
        return input.Length == 1 && triggers.Length == 1 ? (input[0], triggers[0]) : null;
    }

    internal static ReferenceBatteryProtocol.Reading ReadDevice(ushort vid, ushort pid, string product,
        IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels, BatteryReplay.Trace trace)
    {
        string instance = InstanceScope.Current;
        if (!IsCandidate(vid, pid) || SelectChannels(instance, channels) is not { } pair)
            return ReferenceBatteryProtocol.Reading.Failed("VT3SE missing or ambiguous USB collection pair");

        return ReferenceQueryGate.Run(instance + ":" + Family, () =>
        {
            using var input = new VendorProtocol.ExpansionHidLink(new(Family, c => Matches(c, input: true),
                (_, m) => Require(m.HasInput(6, InputLength), "VT3SE Input 06 descriptor missing"),
                Passive: true), pair.Input, trace);
            // 查询与应答经由不同接口。Feature 句柄只用于固定电量查询，输入句柄只读。
            using var trigger = new VendorProtocol.ExpansionHidLink(new(Family, c => Matches(c, input: false),
                (_, m) => Require(m.HasFeature(0, FeatureLength - 1), "VT3SE Feature 00 descriptor missing"),
                FeatureOnly: true), pair.Trigger, trace);
            Require(input.Metadata.Revision == trigger.Metadata.Revision, "VT3SE collection revisions differ");
            return Read(new ExpansionWire(input, InputLength, 0), trigger.SetFeature, trace);
        }, 5000);
    }

    internal static int? Decode(byte[] raw) =>
        raw is { Length: InputLength } && raw[0] == 6 && raw[1] == 0x56 && raw[2] <= 100 ? raw[2] : null;

    internal static ReferenceBatteryProtocol.Reading Read(ExpansionWire input, Func<byte[], bool> trigger,
        BatteryReplay.Trace trace)
    {
        int level = -1;
        for (int sample = 0; sample < 2; sample++)
        {
            input.Drain();
            byte[] request = Request.ToArray();
            bool sent = trigger(request);
            trace?.Add(RequestStage, sent, raw: request, keep: true);
            Require(sent, "VT3SE battery query failed");
            try
            {
                var raw = input.Wait(b => Decode(b).HasValue, ResponseTimeoutMs);
                level = raw[2];
                // 诊断只保留已确认的报文头与电量，其他字段不导出。
                trace?.Add(ResponseStage, true, raw: Packet(InputLength, raw[0], raw[1], raw[2]), keep: true);
            }
            catch (IOException)
            {
                trace?.Add("vt3se-response-deadline", false);
                throw;
            }
        }
        return Value(level, diagnostic: "VT3SE device-reported percentage; charging unknown") with { Model = Model };
    }
}
