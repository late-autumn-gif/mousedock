using System;
using System.Linq;
using static MouseDock.Services.Detection.AdditionalPeripheralPower;

namespace MouseDock.Services.Detection;

internal static partial class BatteryReplay
{
    private static Result ReplayAdditionalPeripheralPower(Query query, Collection[] collections)
    {
        Result Missing(string reason) => new(query.Receiver, query.Interface, query.Protocol, reason,
            null, null, null, "unavailable");
        if (query.Status is not ("Online" or "Charging" or "Full")) return Missing(query.Status);

        var candidates = collections.Where(c => c.Receiver == query.Receiver && !c.Excluded)
            .Select(c => (Channel: c, Profile: Find(c.Vid, c.Pid, c.Product)))
            .Where(item => item.Profile is { } profile && profile.Reader == query.Protocol && profile.MatchesProduct(item.Channel.Product) &&
                profile.Matches(item.Channel.InterfaceLabel, item.Channel.Page, item.Channel.Usage,
                    item.Channel.Input, item.Channel.Output, item.Channel.Feature)).Take(2).ToArray();
        if (candidates.Length != 1) return Missing("collection-mismatch");
        var (channel, model) = candidates[0];
        model = model.BindReportLength(channel.Output);
        var layout = System.Text.RegularExpressions.Regex.Match(channel.ReportIds ?? "",
            @"^IN\[([0-9A-F,]*)\] OUT\[([0-9A-F,]*)\] FEATURE\[([0-9A-F,]*)\]$");
        bool HasId(int group, byte id) => layout.Groups[group].Value.Split(',').Contains($"{id:X2}");
        if (!layout.Success || !model.FeatureOnly && !HasId(1, model.InputReport) ||
            !model.FeatureQuery && !HasId(2, model.Report) || model.FeatureQuery && !HasId(3, model.FeatureId) ||
            model.Family == Compx && channel.ReportIds != "IN[08] OUT[08] FEATURE[]" ||
            query.Interface.HasValue && query.Interface != channel.Interface) return Missing("collection-mismatch");
        if (query.Model != model.Model) return Missing("model-mismatch");

        var samples = (query.Samples ?? []).Where(s => s?.Stage is RequestStage or ResponseStage).ToArray();
        if (samples.Length != 2 * model.Exchanges) return Missing("invalid-captured-frame");
        byte sequence = model.UsesSequence ? samples[0].Sequence : (byte)1;
        if (sequence == 0 || sequence == 255) return Missing("invalid-captured-frame");
        int index = 0;
        DateTimeOffset? previous = null;
        var reading = Read(model, (request, accept) =>
        {
            if (samples.Length - index < 2) return null;
            var tx = samples[index++];
            var rx = samples[index++];
            if (tx.Stage != RequestStage || rx.Stage != ResponseStage || !tx.Ok || !rx.Ok ||
                model.UsesSequence && (tx.Sequence != sequence || rx.Sequence != sequence) ||
                tx.Length != model.Output || rx.Length != model.Input || tx.Hex != Convert.ToHexString(request) ||
                rx.Hex?.Length != 2 * model.Input || tx.At is not { } sent || rx.At is not { } received ||
                received < sent || sent < previous || received - sent > TimeSpan.FromMilliseconds(model.WaitMs + 50))
                return null;
            previous = received;
            try
            {
                var raw = Convert.FromHexString(rx.Hex);
                return accept(raw) ? raw : null;
            }
            catch (FormatException) { return null; }
        }, sequence);

        int? reported = reading.IsBatteryEstimated ? null : reading.Level;
        return index == samples.Length && reading.Level >= 0 && reported == query.ObservedPercent &&
            reading.Status.ToString() == query.Status
            ? new(query.Receiver, channel.Interface, query.Protocol, query.Status, model.Model,
                reading.Level, reading.ChargingKnown ? reading.Charging : null,
                reading.IsBatteryEstimated ? "captured-estimated" : "captured-redacted")
            : Missing("invalid-captured-frame");
    }
}
