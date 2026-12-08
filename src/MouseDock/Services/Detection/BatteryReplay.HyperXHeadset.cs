using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace MouseDock.Services.Detection;

internal static partial class BatteryReplay
{
    private static Result ReplayHyperXHeadset(Query query, Collection[] collections, string family)
    {
        Result Missing(string status) => new(query.Receiver, query.Interface, query.Protocol, status,
            null, null, null, "unavailable");
        if (query.Status is not ("Online" or "Charging" or "Full")) return Missing(query.Status);

        var matches = collections.Where(c => !c.Excluded && c.Receiver == query.Receiver &&
            c.Input is >= 0 and <= 64 && c.Output is >= 0 and <= 64 && c.Feature is >= 0 and <= ushort.MaxValue &&
            HeadsetExpansionHyperX.Find(c.Vid, c.Pid).Family == family).Select(c => (Capture: c, Channel: new HidDiscovery.VendorCollectionInfo
            {
                Path = "#&" + (c.InterfaceLabel ?? "").Replace("/", "&").Replace("COL_", "COL") + "#",
                Vid = c.Vid, Pid = c.Pid, UsagePage = c.Page, Usage = c.Usage,
                Input = (ushort)c.Input, Output = (ushort)c.Output, Feature = (ushort)c.Feature
            })).Where(c => HeadsetExpansionProfiles.Matches(family, c.Channel)).Take(2).ToArray();
        if (matches.Length != 1 || query.Interface.HasValue && query.Interface != matches[0].Capture.Interface)
            return Missing("collection-mismatch");

        var (capture, channel) = matches[0];
        try
        {
            var layout = Regex.Match(capture.ReportIds ?? "", @"^IN\[([0-9A-F,]*)\] OUT\[([0-9A-F,]*)\] FEATURE\[([0-9A-F,]*)\]$");
            if (!layout.Success) return Missing("collection-mismatch");
            HashSet<byte> Ids(int group) => layout.Groups[group].Value
                .Split(',', StringSplitOptions.RemoveEmptyEntries).Select(id => Convert.ToByte(id, 16)).ToHashSet();
            static Dictionary<byte, int> Sizes(HashSet<byte> ids, int length) =>
                ids.Count == 1 ? new() { [ids.Single()] = length } : new();
            var inputIds = Ids(1);
            var outputIds = Ids(2);
            var featureIds = Ids(3);
            HeadsetExpansionProfiles.Validate(family, channel, new()
            {
                InputIds = inputIds, OutputIds = outputIds, FeatureIds = featureIds,
                InputSizes = Sizes(inputIds, channel.Input), OutputSizes = Sizes(outputIds, channel.Output),
                FeatureSizes = Sizes(featureIds, channel.Feature)
            });

            var link = new HyperXHeadsetReplayLink(query.Samples ?? []);
            var reading = HeadsetExpansionHyperX.Read(new(link, channel.Input, channel.Output, channel.Feature), family);
            return link.Consumed && reading.Level == query.ObservedPercent && reading.Status.ToString() == query.Status
                ? new(query.Receiver, capture.Interface, query.Protocol, query.Status,
                    HeadsetExpansionHyperX.Find(capture.Vid, capture.Pid).Model, reading.Level,
                    reading.ChargingKnown ? reading.Charging : null, "captured-redacted")
                : Missing("invalid-captured-frame");
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or IOException or InvalidDataException)
        { return Missing("invalid-captured-frame"); }
    }

    // 重放只使用保留下来的 HID 读写步骤。查询超时和跨命令串帧仍由运行时同一个读取器处理。
    private sealed class HyperXHeadsetReplayLink : ReferenceBatteryProtocol.ILink
    {
        private readonly Queue<(string Stage, bool Ok, long At, byte[] Data)> steps = new();
        public long Now { get; private set; }
        internal bool Consumed => steps.Count == 0;

        internal HyperXHeadsetReplayLink(IEnumerable<Sample> samples)
        {
            DateTimeOffset? start = null;
            long previous = 0;
            foreach (var sample in samples.Where(s => s.Stage is "expansion-input" or "expansion-output" or "expansion-set-feature"))
            {
                if (sample.At is not { } at || sample.Length is < 1 or > 64 || sample.Hex?.Length != sample.Length * 2)
                    throw new FormatException("Invalid HyperX replay sample");
                start ??= at;
                long elapsed = (at - start.Value).Ticks / TimeSpan.TicksPerMillisecond;
                if (elapsed < previous) throw new FormatException("Invalid HyperX replay order");
                previous = elapsed;
                steps.Enqueue((sample.Stage, sample.Ok, elapsed, Convert.FromHexString(sample.Hex)));
            }
        }

        public byte[] Read(int timeoutMs)
        {
            if (steps.TryPeek(out var step) && step.Stage == "expansion-input" && step.At <= Now + timeoutMs)
            {
                steps.Dequeue();
                Now = Math.Max(Now, step.At);
                return step.Data;
            }
            Now += timeoutMs;
            return null;
        }

        private bool Send(string stage, byte[] report)
        {
            if (!steps.TryDequeue(out var step) || step.Stage != stage || !step.Data.AsSpan().SequenceEqual(report))
                throw new FormatException("Unexpected HyperX replay command");
            Now = Math.Max(Now, step.At);
            return step.Ok;
        }

        public bool Write(byte[] report, int timeoutMs) => Send("expansion-output", report);
        public bool SetFeature(byte[] report) => Send("expansion-set-feature", report);
        public byte[] GetFeature(byte id, int size) => throw new FormatException("Unexpected HyperX Feature response");
        public void Delay(int milliseconds) => Now += milliseconds;
    }
}
