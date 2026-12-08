using System;
using System.Linq;
using static MouseDock.Services.Detection.ValkyrieRongyuanProtocol;

namespace MouseDock.Services.Detection;

internal static partial class BatteryReplay
{
    private static Result ReplayValkyrieRongyuan(Query query, Collection[] collections)
    {
        Result Missing(string status) => new(query.Receiver, query.Interface, query.Protocol, status,
            query.Model, null, null, "unavailable");
        if (query.Status != "Online") return Missing(query.Status);

        var channels = collections.Where(c => c.Receiver == query.Receiver && !c.Excluded &&
            Find(c.Vid, c.Pid) != null && MatchesCollection(2, c.Page, c.Usage, c.Feature) &&
            (c.InterfaceLabel == "MI_02" || c.InterfaceLabel?.StartsWith("MI_02/COL_", StringComparison.Ordinal) == true) &&
            c.ReportIds?.EndsWith(" FEATURE[00]", StringComparison.Ordinal) == true).ToArray();
        if (channels.Length != 1 || (query.Interface.HasValue && query.Interface != channels[0].Interface))
            return Missing("collection-mismatch");

        var profile = Find(channels[0].Vid, channels[0].Pid);
        if (profile.Model.Name != query.Model) return Missing("model-mismatch");
        var samples = (query.Samples ?? []).Where(s => s?.Stage is FirstIdentityStage or PowerStage or LastIdentityStage).ToArray();
        if (profile.Wired) return Missing("no-vendor-usb-battery");
        if (samples.Length != 3 || !Matches(samples[0], FirstIdentityStage, 5) ||
            !Matches(samples[1], PowerStage, 9) || !Matches(samples[2], LastIdentityStage, 5) ||
            samples[0].At > samples[1].At || samples[1].At > samples[2].At ||
            samples[2].At - samples[0].At > TimeSpan.FromMilliseconds(3400))
            return Missing("invalid-captured-frame");

        try
        {
            uint? first = DecodeIdentity(Convert.FromHexString(samples[0].Hex));
            uint? last = DecodeIdentity(Convert.FromHexString(samples[2].Hex));
            if (first is not uint id || !profile.Model.Accepts(id) || first != last) return Missing("model-mismatch");
            int? level = DecodePower(Convert.FromHexString(samples[1].Hex));
            return level.HasValue
                ? new(query.Receiver, channels[0].Interface, query.Protocol, query.Status, query.Model,
                    level, null, "captured-redacted")
                : Missing("battery-unavailable");
        }
        catch (FormatException) { return Missing("invalid-captured-frame"); }

        static bool Matches(Sample sample, string stage, int size) =>
            sample.Stage == stage && sample.Ok && sample.Length == size && sample.Hex?.Length == size * 2 && sample.At.HasValue;
    }
}
