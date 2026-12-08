using System;
using System.Linq;
using static MouseDock.Services.Detection.ValkyrieMouseProtocol;

namespace MouseDock.Services.Detection;

internal static partial class BatteryReplay
{
    private static Result ReplayValkyrieMouse(Query query, Collection[] collections)
    {
        Result Missing(string status) => new(query.Receiver, query.Interface, query.Protocol, status,
            query.Model, null, null, "unavailable");
        if (query.Status is not ("Online" or "Charging")) return Missing(query.Status);

        var channels = collections.Where(c => c.Receiver == query.Receiver && !c.Excluded &&
            Find(c.Vid, c.Pid) != null && MatchesCollection(c.Page, c.Usage, c.Feature) &&
            c.ReportIds?.EndsWith(" FEATURE[03]", StringComparison.Ordinal) == true).ToArray();
        if (channels.Length != 1 || query.Interface.HasValue && query.Interface != channels[0].Interface)
            return Missing("collection-mismatch");

        var profile = Find(channels[0].Vid, channels[0].Pid);
        if (query.Model != profile.Model) return Missing("model-mismatch");
        var samples = (query.Samples ?? []).Where(s => s?.Stage is RequestStage or IdentityStage or BatteryStage).ToArray();
        int exchanges = profile.Wired ? 1 : 3;
        if (samples.Length != exchanges * 2) return Missing("invalid-captured-frame");

        byte[] battery = null;
        for (int n = 0; n < exchanges; n++)
        {
            bool power = profile.Wired || n == 1;
            var request = samples[2 * n];
            var response = samples[2 * n + 1];
            if (!request.Ok || request.Stage != RequestStage || request.Length != FeatureLength ||
                request.Hex != Convert.ToHexString(power ? BatteryRequest() : IdentityRequest()) ||
                response.Stage != (power ? BatteryStage : IdentityStage) ||
                !request.At.HasValue || !response.At.HasValue || response.At < request.At ||
                response.At - request.At > TimeSpan.FromMilliseconds(ReplyBudgetMs) ||
                (n > 0 && request.At < samples[2 * n - 1].At))
                return Missing("invalid-captured-frame");

            if (power && !profile.Wired && !response.Ok && response.Length == 0 && response.Hex == null)
                continue;
            if (!response.Ok || response.Length != ReplyLength || response.Hex?.Length != ReplyLength * 2)
                return Missing("invalid-captured-frame");
            byte[] frame;
            try { frame = Convert.FromHexString(response.Hex); }
            catch (FormatException) { return Missing("invalid-captured-frame"); }
            if (power && DecodeBattery(frame).HasValue) battery = frame;
            else if (power || !IsIdentity(profile, frame)) return Missing("invalid-captured-frame");
        }
        if (battery == null) return Missing("battery-unavailable");
        var reading = ValkyrieMouseProtocol.Reading(profile, battery);
        if (query.Status != reading.Status.ToString()) return Missing("status-mismatch");
        return new(query.Receiver, channels[0].Interface, query.Protocol, query.Status, profile.Model,
            reading.Level, reading.Charging, "captured-redacted");
    }
}
