using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using static MouseDock.Services.Detection.HeadsetReceiverPower;
using Reading = MouseDock.Services.Detection.ReferenceBatteryProtocol.Reading;

namespace MouseDock.Services.Detection;

internal static partial class BatteryReplay
{
    private static Result ReplayHeadsetReceiverPower(Query query, Collection[] collections, Profile profile)
    {
        Result Missing(string status) => new(query.Receiver, query.Interface, query.Protocol, status,
            null, null, null, "unavailable");
        if (query.Status is not ("Online" or "Charging" or "Full")) return Missing(query.Status);
        if (query.Model != profile.Model) return Missing("model-mismatch");

        var channels = collections.Where(c => !c.Excluded && c.Receiver == query.Receiver &&
            (c.Vid, c.Pid) == (profile.Vid, profile.Pid) &&
            profile.Matches(c.InterfaceLabel, c.Product, c.Page, c.Usage, c.Input, c.Output, c.Feature)).Take(2).ToArray();
        if (channels.Length != 1 || (query.Interface.HasValue && query.Interface != channels[0].Interface))
            return Missing("collection-mismatch");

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
                    rx.Length is < 2 or > 16 || rx.Hex?.Length != rx.Length * 2 ||
                    !Convert.FromHexString(tx.Hex).AsSpan().SequenceEqual(request)) return null;
                return Convert.FromHexString(rx.Hex);
            }

            Reading reading = profile.IsJbl
                ? Exchange([JblLink]) is [JblLink, 1] &&
                    Exchange([JblBattery]) is [JblBattery, <= 100] battery &&
                    Exchange([JblLink]) is [JblLink, 1] ? WithModel(profile, battery[1]) : null
                : Decode(profile, Exchange(Request(profile)));

            return index == samples.Length && reading != null &&
                (reading.Level >= 0 ? reading.Level : (int?)null) == query.ObservedPercent &&
                reading.Status.ToString() == query.Status
                ? new(query.Receiver, channels[0].Interface, query.Protocol, query.Status, reading.Model,
                    query.ObservedPercent, reading.ChargingKnown ? reading.Charging : null, "captured-redacted")
                : Missing("invalid-captured-frame");
        }
        catch (Exception ex) when (ex is FormatException or OverflowException)
        {
            return Missing("invalid-captured-frame");
        }
    }
}
