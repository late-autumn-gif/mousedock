using System;
using System.Linq;
using static MouseDock.Services.Detection.RapooVt9Pro1kProtocol;

namespace MouseDock.Services.Detection;

internal static partial class BatteryReplay
{
    private static Result ReplayRapooVt9Pro1k(Query query, Collection[] collections)
    {
        Result Missing(string status) => new(query.Receiver, query.Interface, query.Protocol, status,
            null, null, null, "unavailable");
        if (query.Status != "Online") return Missing(query.Status);

        var matches = collections.Where(c => !c.Excluded && c.Receiver == query.Receiver && IsReceiver(c.Vid, c.Pid) &&
            MatchesProduct(c.Product) && MatchesCollection(c.InterfaceLabel, c.Page, c.Usage, c.Input, c.Output, c.Feature)).ToArray();
        if (matches.Length != 1 || (query.Interface.HasValue && query.Interface != matches[0].Interface) ||
            matches[0].ReportIds?.StartsWith("IN[BB] ", StringComparison.Ordinal) != true)
            return Missing("collection-mismatch");

        var steps = (query.Samples ?? []).Where(s => s?.Stage is ListenStage or InputStage).ToArray();
        if (steps.Length != 2 || steps[0] is not { Stage: ListenStage, Ok: true, At: { } start } ||
            steps[1] is not { Stage: InputStage, Ok: true, Length: ReportLength, Hex: { } hex, At: { } at } ||
            hex.Length != ReportLength * 2 || at < start || at - start > TimeSpan.FromMilliseconds(ListenTimeoutMs))
            return Missing("invalid-captured-frame");

        try
        {
            return Decode(Convert.FromHexString(hex)) is int level
                ? new(query.Receiver, matches[0].Interface, query.Protocol, query.Status, Model, level, null, "captured-redacted")
                : Missing("invalid-captured-frame");
        }
        catch (FormatException) { return Missing("invalid-captured-frame"); }
    }
}
