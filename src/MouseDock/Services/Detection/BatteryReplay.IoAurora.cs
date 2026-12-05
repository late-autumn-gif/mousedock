using System;
using System.Linq;
using static MouseDock.Services.Detection.IoAuroraProtocol;

namespace MouseDock.Services.Detection;

internal static partial class BatteryReplay
{
    private static Result ReplayIoAurora(Query query, Collection[] collections)
    {
        Result Missing(string status) => new(query.Receiver, query.Interface, query.Protocol, status,
            null, null, null, "unavailable");
        if (query.Status is not ("Online" or "Charging" or "Full")) return Missing(query.Status);

        ushort pid = query.Protocol == ReceiverReader ? ReceiverPid : WiredPid;
        var channels = collections.Where(c => !c.Excluded && c.Receiver == query.Receiver && c.Pid == pid &&
            IsDevice(c.Vid, c.Pid, c.Product) && MatchesCollection(c.InterfaceLabel, c.Page, c.Usage, c.Input, c.Output))
            .Take(2).ToArray();
        if (channels.Length != 1 || (query.Interface.HasValue && query.Interface != channels[0].Interface) ||
            channels[0].ReportIds?.StartsWith("IN[08] OUT[08] FEATURE[", StringComparison.Ordinal) != true)
            return Missing("collection-mismatch");

        var reading = ReplayTwoFixedQueries(query, RequestStage, ResponseStage, RequestHex, ReportLength,
            ReplyTimeoutMs, raw => Decode(raw) is { Level: >= 0 } parsed ? parsed : null);
        return reading?.Status.ToString() == query.Status
            ? new(query.Receiver, channels[0].Interface, query.Protocol, query.Status, Model,
                reading.Level, reading.ChargingKnown ? reading.Charging : null, "captured-redacted")
            : Missing("invalid-captured-frame");
    }
}
