using System;
using System.IO;
using System.Linq;
using static MouseDock.Services.Detection.KeyboardExpansionNotifications;

namespace MouseDock.Services.Detection;

internal static partial class BatteryReplay
{
    private static Result ReplayRapooV700(Query query, Collection[] collections)
    {
        Result Missing(string status) => new(query.Receiver, query.Interface, query.Protocol, status,
            query.Model, null, null, "unavailable");
        if (query.Status is not ("Online" or "Charging")) return Missing(query.Status);

        var candidates = collections.Where(c => !c.Excluded && c.Receiver == query.Receiver &&
            KeyboardExpansionProfiles.Find(c.Vid, c.Pid, c.Product)?.Family == RapooV700Family &&
            IsRapooV700Collection(c.InterfaceLabel, c.Page, c.Usage, c.Input)).ToArray();
        if (candidates.Length != 1) return Missing("collection-mismatch");
        var channel = candidates[0];
        string inputId = channel.Input == RapooV700Length ? "IN[BD] " : "IN[00] ";
        if ((query.Interface.HasValue && query.Interface != channel.Interface) ||
            channel.ReportIds?.StartsWith(inputId, StringComparison.Ordinal) != true)
            return Missing("collection-mismatch");

        var transcript = (query.Samples ?? []).Where(s => s?.Stage is RapooV700Start or RapooV700Input).ToArray();
        if (transcript.Length != 2 || transcript[0] is not { Stage: RapooV700Start, Ok: true, At: { } start } ||
            transcript[1] is not { Stage: RapooV700Input, Ok: true, Length: RapooV700Length, Hex: { } hex, At: { } at } ||
            hex.Length != RapooV700Length * 2 || at < start || at - start > TimeSpan.FromMilliseconds(RapooV700TimeoutMs))
            return Missing("invalid-captured-frame");

        try
        {
            var reading = DecodeRapooV700(Convert.FromHexString(hex));
            if (reading.Status.ToString() != query.Status) return Missing("invalid-captured-frame");
            return new(query.Receiver, channel.Interface, query.Protocol, query.Status, reading.Model,
                reading.Level, reading.Charging, "captured-redacted");
        }
        catch (Exception ex) when (ex is FormatException or InvalidDataException)
        { return Missing("invalid-captured-frame"); }
    }
}
