using System;
using System.Linq;
using static MouseDock.Services.Detection.HeadsetExpansionSteelSeries;

namespace MouseDock.Services.Detection;

internal static partial class BatteryReplay
{
    private static Result ReplayArctisStatus(Query query, Collection[] collections)
    {
        Result Missing(string status) => new(query.Receiver, query.Interface, query.Protocol, status,
            null, null, null, "unavailable");

        if (query.Status is not ("Online" or "Charging")) return Missing(query.Status);
        var candidates = collections.Where(c => c.Receiver == query.Receiver && !c.Excluded)
            .Select(c => (Channel: c, Profile: Find(c.Vid, c.Pid)))
            .Where(x => x.Profile.HasValue && x.Channel.Page == 0xFFC0 && x.Channel.Usage == 1 &&
                (x.Channel.InterfaceLabel == "MI_03" ||
                    x.Channel.InterfaceLabel?.StartsWith("MI_03/COL_", StringComparison.Ordinal) == true)).Take(2).ToArray();
        if (candidates.Length != 1) return Missing("collection-mismatch");
        var (channel, found) = candidates[0];
        var profile = found.Value;
        int length = channel.Input - (profile.ReportId == 0 ? 1 : 0);
        if (query.Model != profile.Model ||
            query.Interface.HasValue && query.Interface != channel.Interface ||
            profile.ReportId == 1 && (length != 64 || channel.Output != 64) ||
            channel.ReportIds?.StartsWith($"IN[{profile.ReportId:X2}] OUT[{profile.ReportId:X2}] FEATURE[", StringComparison.Ordinal) != true)
            return Missing("collection-or-model-mismatch");
        if ((query.Samples ?? []).Where(s => s?.Stage is RequestStage or ResponseStage).ToArray()
            is not [var request, var reply] ||
            request.Stage != RequestStage || reply.Stage != ResponseStage || !request.Ok || !reply.Ok ||
            request.At is not { } tx || reply.At is not { } rx || rx < tx || (rx - tx).TotalMilliseconds > 1300 ||
            request.Length != channel.Output || request.Hex?.Length != request.Length * 2 ||
            reply.Length != length || reply.Hex?.Length != length * 2)
            return Missing("invalid-captured-frame");
        try
        {
            if (!AllowsOutput(Convert.FromHexString(request.Hex), profile.ReportId, channel.Output))
                return Missing("invalid-captured-frame");
            var reading = Decode(profile, Convert.FromHexString(reply.Hex), length);
            if (reading is not { Level: >= 0 } || (reading.IsBatteryEstimated ? null : (int?)reading.Level) != query.ObservedPercent ||
                reading.Status.ToString() != query.Status) return Missing("invalid-captured-frame");

            return new(query.Receiver, channel.Interface, query.Protocol, query.Status, profile.Model, reading.Level,
                reading.ChargingKnown ? reading.Charging : null, reading.IsBatteryEstimated ? "captured-estimated" : "captured-redacted");
        }
        catch (FormatException) { return Missing("invalid-captured-frame"); }
    }
}
