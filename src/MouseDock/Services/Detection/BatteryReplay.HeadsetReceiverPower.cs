using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using static MouseDock.Services.Detection.HeadsetReceiverPower;
using Reading = MouseDock.Services.Detection.ReferenceBatteryProtocol.Reading;

namespace MouseDock.Services.Detection;

internal static partial class BatteryReplay
{
    internal const string Barracuda24Model = "Razer Barracuda 2.4";

    private static Result ReplayBarracuda24(Query query, Collection[] collections)
    {
        Result Missing(string status) => new(query.Receiver, query.Interface, query.Protocol, status,
            Barracuda24Model, null, null, "unavailable");
        if (query.Status != "Online") return Missing(query.Status);
        var channels = collections.Where(c => c.Receiver == query.Receiver && !c.Excluded &&
            (c.Vid, c.Pid, c.Page, c.Usage, c.Input, c.Output) == (0x1532, 0x053C, 0xFF00, 1, 64, 64)).Take(2).ToArray();
        if (channels.Length != 1 || channels[0].ReportIds?.StartsWith("IN[01] OUT[01] ", StringComparison.Ordinal) != true ||
            query.Interface.HasValue && query.Interface != channels[0].Interface) return Missing("collection-mismatch");

        var start = HeadsetExpansionRazerPa.Request(false, true).AsSpan();
        var poll = HeadsetExpansionRazerPa.Request(false).AsSpan();
        var end = HeadsetExpansionRazerPa.Request(false, false).AsSpan();
        bool active = false;
        DateTimeOffset? sent = null;
        int rounds = 0;
        int currentLevel = -1, lastLevel = -1;
        try
        {
            foreach (var sample in query.Samples ?? [])
            {
                if (sample?.Stage is not ("expansion-output" or "expansion-input" or "expansion-cleanup-output") || !sample.Ok)
                    continue;
                if (sample.Length is < 17 or > 64 || sample.Hex?.Length != 2 * sample.Length)
                    return Missing("invalid-captured-frame");
                var frame = Convert.FromHexString(sample.Hex);
                if (sample.Stage == "expansion-output" && !active && frame.AsSpan().SequenceEqual(start))
                {
                    active = true;
                    sent = null;
                    currentLevel = -1;
                }
                else if (sample.Stage == "expansion-output" && active && currentLevel < 0 && frame.AsSpan().SequenceEqual(poll))
                    sent = sample.At;
                else if (sample.Stage == "expansion-input" && active && sent is { } tx && sample.At is { } rx &&
                    rx >= tx && rx - tx <= TimeSpan.FromMilliseconds(1000) && currentLevel < 0)
                    currentLevel = HeadsetExpansionRazerPa.Decode(frame, false).Level;
                else if (sample.Stage == "expansion-cleanup-output" && active && currentLevel >= 0 && frame.AsSpan().SequenceEqual(end))
                {
                    active = false;
                    rounds++;
                    lastLevel = currentLevel;
                }
                else return Missing("invalid-captured-frame");
            }
        }
        catch (Exception ex) when (ex is FormatException or System.IO.InvalidDataException)
        {
            return Missing("invalid-captured-frame");
        }
        return !active && rounds == 2 && lastLevel == query.ObservedPercent
            ? new(query.Receiver, channels[0].Interface, query.Protocol, query.Status, Barracuda24Model,
                lastLevel, null, "captured-redacted")
            : Missing("invalid-captured-frame");
    }

    private static Result ReplayHeadsetReceiverPower(Query query, Collection[] collections, Profile profile)
    {
        Result Missing(string status) => new(query.Receiver, query.Interface, query.Protocol, status,
            null, null, null, "unavailable");
        if (query.Status is not ("Online" or "Charging" or "Full")) return Missing(query.Status);
        if (query.Model != profile.Model) return Missing("model-mismatch");

        var channels = collections.Where(c => !c.Excluded && c.Receiver == query.Receiver &&
            Find(c.Vid, c.Pid) is { } actual && actual.Reader == profile.Reader &&
            actual.Matches(c.InterfaceLabel, c.Product, c.Page, c.Usage, c.Input, c.Output, c.Feature)).Take(2).ToArray();
        if (channels.Length != 1 || (query.Interface.HasValue && query.Interface != channels[0].Interface))
            return Missing("collection-mismatch");
        profile = Find(channels[0].Vid, channels[0].Pid);

        var layout = Regex.Match(channels[0].ReportIds ?? "", @"^IN\[([0-9A-F,]*)\] OUT\[([0-9A-F,]*)\] FEATURE\[([0-9A-F,]*)\]$");
        if (!layout.Success) return Missing("collection-mismatch");
        try
        {
            HashSet<byte> Ids(int group) => layout.Groups[group].Value.Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(id => Convert.ToByte(id, 16)).ToHashSet();
            if (!profile.HasReports(Ids(1), Ids(2), Ids(3))) return Missing("collection-mismatch");

            var samples = (query.Samples ?? []).Where(s => s.Stage is RequestStage or ResponseStage).ToArray();
            int index = 0;
            byte[] Exchange(byte[] request)
            {
                if (samples.Length - index < 2) return null;
                var tx = samples[index++];
                var rx = samples[index++];
                if (tx.Stage != RequestStage || rx.Stage != ResponseStage || !tx.Ok || !rx.Ok ||
                    tx.At is not { } sentAt || rx.At is not { } readAt || readAt < sentAt ||
                    (readAt - sentAt).TotalMilliseconds > 1900 ||
                    (index > 2 && sentAt < samples[index - 3].At) ||
                    tx.Length != request.Length || tx.Hex?.Length != request.Length * 2 ||
                    (profile.Radio == RadioProtocol.None ? rx.Length is < 2 or > 16 : rx.Length != 64) ||
                    rx.Hex?.Length != rx.Length * 2 ||
                    !Convert.FromHexString(tx.Hex).AsSpan().SequenceEqual(request)) return null;
                return Convert.FromHexString(rx.Hex);
            }

            Reading reading = profile.Radio != RadioProtocol.None
                ? ReadRadio(profile, samples.FirstOrDefault()?.Sequence ?? 0, (request, accept, _) =>
                {
                    byte? sequence = samples.FirstOrDefault()?.Sequence;
                    if (index + 1 >= samples.Length || samples[index].Sequence != sequence ||
                        samples[index + 1].Sequence != sequence) return null;
                    var response = Exchange(request);
                    return response != null && accept(response) ? response : null;
                })
                : profile.IsJbl
                ? Exchange([JblLink]) is [JblLink, 1] &&
                    Exchange([JblBattery]) is [JblBattery, <= 100] battery &&
                    Exchange([JblLink]) is [JblLink, 1] ? WithModel(profile, battery[1]) : null
                : Decode(profile, Exchange(profile.IsJblV3 ? JblV3Request(channels[0].Feature) : Request(profile)));

            return index == samples.Length && reading != null &&
                (reading.Level >= 0 && !reading.IsBatteryEstimated ? reading.Level : (int?)null) == query.ObservedPercent &&
                reading.Status.ToString() == query.Status
                ? new(query.Receiver, channels[0].Interface, query.Protocol, query.Status, reading.Model,
                    reading.Level >= 0 ? reading.Level : null, reading.ChargingKnown ? reading.Charging : null,
                    reading.IsBatteryEstimated ? "captured-estimated" : "captured-redacted")
                : Missing("invalid-captured-frame");
        }
        catch (Exception ex) when (ex is FormatException or OverflowException)
        {
            return Missing("invalid-captured-frame");
        }
    }
}
