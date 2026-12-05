using System;
using System.Linq;
using static MouseDock.Services.Detection.FnaticBoltProtocol;

namespace MouseDock.Services.Detection;

internal static partial class BatteryReplay
{
    private static Result ReplayFnaticBolt(Query query, Collection[] collections)
    {
        Result Missing(string status) => new(query.Receiver, query.Interface, query.Protocol, status,
            null, null, null, "unavailable");
        if (query.Status != "Online") return Missing(query.Status);

        var channels = collections.Where(c => !c.Excluded && c.Receiver == query.Receiver && IsReceiver(c.Vid, c.Pid) &&
            MatchesCollection(c.InterfaceLabel, c.Page, c.Usage, c.Input, c.Output)).Take(2).ToArray();
        if (channels.Length != 1 || (query.Interface.HasValue && query.Interface != channels[0].Interface) ||
            channels[0].ReportIds?.StartsWith("IN[00] OUT[00] FEATURE[", StringComparison.Ordinal) != true)
            return Missing("collection-mismatch");

        var frames = (query.Samples ?? []).Where(s => s?.Stage is RequestStage or ResponseStage).ToArray();
        if (frames.Length != 4) return Missing("invalid-captured-frame");

        int? level = null;
        for (int i = 0; i < frames.Length; i += 2)
        {
            var sent = frames[i];
            var reply = frames[i + 1];
            if (sent.Stage != RequestStage || reply.Stage != ResponseStage ||
                sent is not { Ok: true, Length: ReportLength, At: { } start } || sent.Hex != RequestHex ||
                reply is not { Ok: true, Length: PayloadLength, Hex.Length: PayloadLength * 2, At: { } end } ||
                end < start || end - start > TimeSpan.FromMilliseconds(ReplyTimeoutMs) ||
                (i > 0 && start < frames[i - 1].At))
                return Missing("invalid-captured-frame");
            try { level = Decode(Convert.FromHexString(reply.Hex)); }
            catch (FormatException) { return Missing("invalid-captured-frame"); }
            if (!level.HasValue) return Missing("invalid-captured-frame");
        }

        return new(query.Receiver, channels[0].Interface, query.Protocol, query.Status,
            Model, level, null, "captured-redacted");
    }
}
