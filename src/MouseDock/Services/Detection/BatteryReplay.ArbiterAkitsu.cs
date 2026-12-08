using System;
using System.Linq;
using static MouseDock.Services.Detection.ArbiterAkitsuProtocol;

namespace MouseDock.Services.Detection;

internal static partial class BatteryReplay
{
    private static Result ReplayArbiterAkitsu(Query query, Collection[] collections)
    {
        Result Missing(string status) => new(query.Receiver, query.Interface, query.Protocol, status,
            null, null, null, "unavailable");
        if (query.Status is not ("Online" or "Charging")) return Missing(query.Status);

        var channels = collections.Where(c => c.Receiver == query.Receiver && !c.Excluded &&
            Find(c.Vid, c.Pid) != null && MatchesCollection(c.Page, c.Usage, c.Feature) &&
            c.ReportIds?.EndsWith(" FEATURE[00]", StringComparison.Ordinal) == true).Take(2).ToArray();
        if (channels.Length != 1 || query.Interface.HasValue && query.Interface != channels[0].Interface)
            return Missing("collection-mismatch");

        var profile = Find(channels[0].Vid, channels[0].Pid);
        var samples = (query.Samples ?? []).Where(s => s?.Stage is RequestStage or ResponseStage).ToArray();
        if (samples.Length != 6 || query.Model != profile.Model) return Missing("invalid-captured-frame");

        byte[] Exchange(int index, byte[] command)
        {
            var tx = samples[index];
            var rx = samples[index + 1];
            if (tx.Stage != RequestStage || rx.Stage != ResponseStage || !tx.Ok || !rx.Ok ||
                tx.Length != ReportLength || rx.Length != ReportLength ||
                tx.Hex != Convert.ToHexString(command) || rx.Hex?.Length != ReportLength * 2 ||
                tx.At is not { } sent || rx.At is not { } received || received < sent ||
                (received - sent).TotalMilliseconds > ReplyBudgetMs || index > 0 && sent < samples[index - 1].At)
                return null;
            try { return Convert.FromHexString(rx.Hex); }
            catch (FormatException) { return null; }
        }

        if (!ConfirmsProfile(profile, Exchange(0, IdentityRequest())) || !ConfirmsProfile(profile, Exchange(4, IdentityRequest())))
            return Missing("model-mismatch");

        var reading = DecodeBattery(profile, Exchange(2, BatteryRequest()));
        return reading?.Level == query.ObservedPercent && reading?.Status.ToString() == query.Status
            ? new(query.Receiver, channels[0].Interface, query.Protocol, query.Status, profile.Model, reading.Level,
                reading.ChargingKnown ? reading.Charging : null, "captured-redacted")
            : Missing("invalid-captured-frame");
    }
}
