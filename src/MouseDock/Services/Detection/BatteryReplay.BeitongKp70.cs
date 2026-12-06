using System;
using System.Linq;
using static MouseDock.Services.Detection.BeitongKp70Protocol;

namespace MouseDock.Services.Detection;

internal static partial class BatteryReplay
{
    private static Result ReplayBeitongKp70(Query query, Collection[] collections)
    {
        Result Missing(string status) => new(query.Receiver, query.Interface, query.Protocol, status,
            null, null, null, "unavailable");
        if (query.Status != "Online") return Missing(query.Status);

        var channels = collections.Where(c => !c.Excluded && c.Receiver == query.Receiver && IsReceiver(c.Vid, c.Pid) &&
            MatchesCollection(c.InterfaceLabel, c.Page, c.Usage, c.Input, c.Output, c.Feature)).Take(2).ToArray();
        if (channels.Length != 1 || (query.Interface.HasValue && query.Interface != channels[0].Interface) ||
            channels[0].ReportIds != "IN[02] OUT[02] FEATURE[]")
            return Missing("collection-mismatch");

        int? level = ReplayTwoFixedQueries(query, RequestStage, ResponseStage, RequestHex, ReportLength, ReplyTimeoutMs, Decode);
        return level.HasValue ? new(query.Receiver, channels[0].Interface, query.Protocol, query.Status,
            Model, level, null, "captured-redacted") : Missing("invalid-captured-frame");
    }
}
