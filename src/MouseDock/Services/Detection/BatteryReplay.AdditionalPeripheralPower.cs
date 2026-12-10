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
        model = model.BindReportLength(channel.Output, channel.Input).BindFeatureLength(channel.Feature);
        var layout = System.Text.RegularExpressions.Regex.Match(channel.ReportIds ?? "",
            @"^IN\[([0-9A-F,]*)\] OUT\[([0-9A-F,]*)\] FEATURE\[([0-9A-F,]*)\]$");
        bool HasId(int group, byte id) => layout.Groups[group].Value.Split(',').Contains($"{id:X2}");
        if (!layout.Success || !model.FeatureOnly && !HasId(1, model.InputReport) &&
            !(model.AlternateInputReport is byte alternate && HasId(1, alternate)) ||
            !model.FeatureQuery && !HasId(2, model.Report) && !(model.HasConstantOutput && layout.Groups[2].Value.Length == 0) ||
            model.FeatureQuery && !HasId(3, model.FeatureId) ||
            model.Family == Compx && channel.ReportIds != "IN[08] OUT[08] FEATURE[]" ||
            query.Interface.HasValue && query.Interface != channel.Interface) return Missing("collection-mismatch");
        if (model.Model != null && query.Model != model.Model) return Missing("model-mismatch");

        var samples = (query.Samples ?? []).Where(s => s?.Stage is RequestStage or ResponseStage).ToArray();
        if (samples.Length != 2 * model.Exchanges && !(model.HasSonixFallback && samples.Length == 6))
            return Missing("invalid-captured-frame");
        byte sequence = model.UsesSequence ? samples[0].Sequence : (byte)1;
        if (sequence == 0 || sequence == 255) return Missing("invalid-captured-frame");
        int index = 0;
        DateTimeOffset? previous = null;
        var reading = Read(model, (request, accept) =>
        {
            if (samples.Length - index < 2) return null;
            var tx = samples[index++];
            var rx = samples[index++];
            if (tx.Stage != RequestStage || rx.Stage != ResponseStage || !tx.Ok ||
                model.UsesSequence && (tx.Sequence != sequence || rx.Sequence != sequence) ||
                tx.Length != model.Output || tx.Hex != Convert.ToHexString(request) ||
                tx.At is not { } sent || rx.At is not { } received || received < sent ||
                sent < previous || received - sent > TimeSpan.FromMilliseconds(model.WaitMs + 50))
            {
                index = samples.Length + 1;
                return null;
            }
            previous = received;
            if (!rx.Ok && (index == 2 && model.MayFallBackAfter(request) || model.MayOmitResponse(request)) &&
                rx.Hex == null && rx.Length == 0)
                return null;
            try
            {
                if (rx.Ok && rx.Length == model.Input && rx.Hex?.Length == 2 * model.Input)
                {
                    var raw = Convert.FromHexString(rx.Hex);
                    bool proven = model.AlternateInputReport == null || HasId(1, raw[0]);
                    if (proven && accept(raw)) return raw;
                }
            }
            catch (FormatException) { }
            index = samples.Length + 1;
            return null;
        }, sequence);

        int? reported = reading.IsBatteryEstimated ? null : reading.Level;
        return index == samples.Length && reading.Level >= 0 && reading.Model == query.Model && reported == query.ObservedPercent &&
            reading.Status.ToString() == query.Status
            ? new(query.Receiver, channel.Interface, query.Protocol, query.Status, reading.Model,
                reading.Level, reading.ChargingKnown ? reading.Charging : null,
                reading.IsBatteryEstimated ? "captured-estimated" : "captured-redacted")
            : Missing("invalid-captured-frame");
    }
}
