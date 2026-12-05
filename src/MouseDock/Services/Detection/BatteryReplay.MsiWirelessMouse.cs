using System;
using System.Linq;
using static MouseDock.Services.Detection.MsiWirelessMouseProtocol;

namespace MouseDock.Services.Detection;

internal static partial class BatteryReplay
{
    private static Result ReplayMsiWirelessMouse(Query query, Collection[] collections, MsiWirelessMouseProtocol.Profile profile)
    {
        Result Missing(string status) => new(query.Receiver, query.Interface, query.Protocol, status,
            null, null, null, "unavailable");
        if (query.Status is not ("Online" or "Charging")) return Missing(query.Status);

        var channels = collections.Where(c => !c.Excluded && c.Receiver == query.Receiver && profile.MatchesDevice(c.Vid, c.Pid) &&
            MatchesCollection(profile, c.InterfaceLabel, c.Page, c.Usage, c.Input, c.Output)).Take(2).ToArray();
        if (channels.Length != 1 || (query.Interface.HasValue && query.Interface != channels[0].Interface) ||
            channels[0].ReportIds?.StartsWith("IN[00] OUT[00] FEATURE[", StringComparison.Ordinal) != true)
            return Missing("collection-mismatch");

        var reading = ReplayTwoFixedQueries(query, profile.RequestStage, profile.ResponseStage, RequestHex, PayloadLength,
            ReplyTimeoutMs, raw => Decode(profile, raw) is { Level: >= 0 } parsed ? parsed : null);
        return reading?.Status.ToString() == query.Status
            ? new(query.Receiver, channels[0].Interface, query.Protocol, query.Status, profile.Model,
                reading.Level, reading.ChargingKnown ? reading.Charging : null, "captured-redacted")
            : Missing("invalid-captured-frame");
    }
}
