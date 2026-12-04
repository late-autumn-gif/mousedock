using System;
using System.Linq;
using static MouseDock.Services.Detection.SonyInzoneH9IiProtocol;

namespace MouseDock.Services.Detection;

internal static partial class BatteryReplay
{
    private static Result ReplaySonyInzoneH9Ii(Query query, Collection[] collections)
    {
        Result Missing(string status) => new(query.Receiver, query.Interface, query.Protocol, status,
            null, null, null, "unavailable");
        if (query.Status != "Online") return Missing(query.Status);

        var matches = collections.Where(c => !c.Excluded && c.Receiver == query.Receiver && IsReceiver(c.Vid, c.Pid) &&
            MatchesCollection(c.InterfaceLabel, c.Page, c.Usage, c.Input, c.Output)).ToArray();
        if (matches.Length != 1 || (query.Interface.HasValue && query.Interface != matches[0].Interface) ||
            matches[0].ReportIds?.StartsWith("IN[02] OUT[02] FEATURE[", StringComparison.Ordinal) != true)
            return Missing("collection-mismatch");

        var frames = (query.Samples ?? []).Where(s => s?.Stage is RequestStage or ResponseStage).ToArray();
        if (frames.Length != 4) return Missing("invalid-captured-frame");

        ushort? previous = null;
        int? level = null;
        for (int i = 0; i < frames.Length; i += 2)
        {
            var sent = frames[i];
            var reply = frames[i + 1];
            if (sent.Stage != RequestStage || reply.Stage != ResponseStage ||
                sent is not { Ok: true, Length: ReportLength, Hex.Length: ReportLength * 2, At: { } start } ||
                reply is not { Ok: true, Length: ReportLength, Hex.Length: ReportLength * 2, At: { } end } ||
                end < start || end - start > TimeSpan.FromMilliseconds(ReplyTimeoutMs) ||
                (i > 0 && start < frames[i - 1].At))
                return Missing("invalid-captured-frame");
            try
            {
                var request = Convert.FromHexString(sent.Hex);
                var response = Convert.FromHexString(reply.Hex);
                if (RequestTransaction(request) is not { } transaction ||
                    (previous.HasValue && transaction != previous.Value + 1))
                    return Missing("invalid-captured-frame");
                level = Decode(response, transaction);
                if (level is not >= 0) return Missing("invalid-captured-frame");
                previous = transaction;
            }
            catch (FormatException) { return Missing("invalid-captured-frame"); }
        }

        return new(query.Receiver, matches[0].Interface, query.Protocol, query.Status,
            Model, level, null, "captured-redacted");
    }
}
