using System;
using System.Linq;

namespace MouseDock.Services.Detection;

internal static partial class BatteryReplay
{
    private static Result ReplayRapooMouseStatus(Query query, Collection[] collections, RapooMouseStatusProtocol.Profile profile)
    {
        Result Missing(string status) => new(query.Receiver, query.Interface, query.Protocol, status,
            null, null, null, "unavailable");
        if (query.Status is not ("Online" or "Charging")) return Missing(query.Status);

        var matches = collections.Where(c => !c.Excluded && c.Receiver == query.Receiver &&
            c.Vid == RapooMouseStatusProtocol.Vendor && c.Pid == profile.Pid &&
            profile.MatchesCollection(c.Product, c.InterfaceLabel, c.Page, c.Usage, c.Input, c.Output, c.Feature)).ToArray();
        if (matches.Length != 1 || (query.Interface.HasValue && query.Interface != matches[0].Interface) ||
            matches[0].ReportIds?.StartsWith($"IN[{profile.ReportId:X2}] ", StringComparison.Ordinal) != true)
            return Missing("collection-mismatch");

        var steps = (query.Samples ?? []).Where(s => s?.Stage == profile.ListenStage || s?.Stage == profile.InputStage).ToArray();
        int length = profile.ReportLength;
        if (steps.Length != 2 || steps[0] is not { Ok: true, At: { } start } || steps[0].Stage != profile.ListenStage ||
            steps[1] is not { Ok: true, Hex: { } hex, At: { } at } || steps[1].Stage != profile.InputStage ||
            steps[1].Length != length || hex.Length != length * 2 || at < start ||
            at - start > TimeSpan.FromMilliseconds(RapooMouseStatusProtocol.ListenTimeoutMs))
            return Missing("invalid-captured-frame");

        try
        {
            var value = RapooMouseStatusProtocol.Decode(profile, Convert.FromHexString(hex), allowLegacyReplay: true);
            return value != null && query.Status == value.Status.ToString()
                ? new(query.Receiver, matches[0].Interface, query.Protocol, query.Status, value.Model,
                    value.Level, value.ChargingKnown ? value.Charging : null, "captured-redacted")
                : Missing("invalid-captured-frame");
        }
        catch (FormatException) { return Missing("invalid-captured-frame"); }
    }
}
