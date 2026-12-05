using System;
using System.Linq;
using System.Text.RegularExpressions;
using static MouseDock.Services.Detection.HyperXPulsefireSagaProProtocol;

namespace MouseDock.Services.Detection;

internal static partial class BatteryReplay
{
    private static Result ReplayHyperXPulsefireSagaPro(Query query, Collection[] collections)
    {
        Result Missing(string status) => new(query.Receiver, query.Interface, query.Protocol, status,
            null, null, null, "unavailable");
        if (query.Status is not ("Online" or "Charging" or "Full")) return Missing(query.Status);

        var channels = collections.Where(c => !c.Excluded && c.Receiver == query.Receiver && IsReceiver(c.Vid, c.Pid) &&
            MatchesCollection(c.Page, c.Usage, c.Input, c.Output)).Take(2).ToArray();

        bool HasReport(string layout, string direction, string reportId)
        {
            var fragment = Regex.Match(layout ?? "", $@"\b{direction}\[([0-9A-F,]*)\]");
            return fragment.Success && fragment.Groups[1].Value.Split(',').Contains(reportId, StringComparer.Ordinal);
        }

        if (channels.Length != 1 || (query.Interface.HasValue && query.Interface != channels[0].Interface) ||
            !HasReport(channels[0].ReportIds, "IN", "51") || !HasReport(channels[0].ReportIds, "OUT", "50"))
            return Missing("collection-mismatch");

        var reading = ReplayTwoFixedQueries(query, RequestStage, ResponseStage, RequestHex, ReportLength, ReplyTimeoutMs, Decode);
        return reading?.Status.ToString() == query.Status
            ? new(query.Receiver, channels[0].Interface, query.Protocol, query.Status, Model,
                reading.Level, reading.ChargingKnown ? reading.Charging : null, "captured-redacted")
            : Missing("invalid-captured-frame");
    }
}
