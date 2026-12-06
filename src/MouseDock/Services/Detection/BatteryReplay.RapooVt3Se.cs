using System;
using System.Linq;
using static MouseDock.Services.Detection.RapooVt3SeProtocol;

namespace MouseDock.Services.Detection;

internal static partial class BatteryReplay
{
    private static Result ReplayRapooVt3Se(Query query, Collection[] collections)
    {
        Result Missing(string status) => new(query.Receiver, query.Interface, query.Protocol, status,
            query.Model, null, null, "unavailable");
        if (query.Status != "Online") return Missing(query.Status);

        var scoped = collections.Where(c => c.Receiver == query.Receiver && !c.Excluded &&
            IsCandidate(c.Vid, c.Pid)).ToArray();
        var inputs = scoped.Where(c => MatchesCollection(c.InterfaceLabel, c.Page, c.Usage, c.Input, input: true)).ToArray();
        var triggers = scoped.Where(c => MatchesCollection(c.InterfaceLabel, c.Page, c.Usage, c.Feature, input: false)).ToArray();
        if (inputs.Length != 1 || triggers.Length != 1 || inputs[0].Interface == triggers[0].Interface ||
            (query.Interface.HasValue && query.Interface != inputs[0].Interface) ||
            !inputs[0].UsbRevision.HasValue || inputs[0].UsbRevision != triggers[0].UsbRevision ||
            inputs[0].ReportIds?.StartsWith("IN[06] ", StringComparison.Ordinal) != true ||
            triggers[0].ReportIds?.EndsWith(" FEATURE[00]", StringComparison.Ordinal) != true)
            return Missing("collection-mismatch");

        var exchanges = (query.Samples ?? []).Where(s => s?.Stage is RequestStage or ResponseStage).ToArray();
        if (exchanges.Length != 4) return Missing("invalid-captured-frame");
        int? level = null;
        for (int i = 0; i < exchanges.Length; i += 2)
        {
            var request = exchanges[i];
            var response = exchanges[i + 1];
            if (!request.Ok || request.Stage != RequestStage || request.Length != FeatureLength ||
                request.Hex != Convert.ToHexString(Request) || !response.Ok || response.Stage != ResponseStage ||
                response.Length != InputLength || response.Hex?.Length != InputLength * 2 ||
                !request.At.HasValue || !response.At.HasValue || response.At < request.At ||
                response.At - request.At > TimeSpan.FromMilliseconds(ResponseTimeoutMs) ||
                (i > 0 && request.At < exchanges[i - 1].At))
                return Missing("invalid-captured-frame");

            try { level = Decode(Convert.FromHexString(response.Hex)); }
            catch (FormatException) { return Missing("invalid-captured-frame"); }
            if (!level.HasValue) return Missing("invalid-captured-frame");
        }
        return new(query.Receiver, inputs[0].Interface, query.Protocol, query.Status, Model,
            level, null, "captured-redacted");
    }
}
