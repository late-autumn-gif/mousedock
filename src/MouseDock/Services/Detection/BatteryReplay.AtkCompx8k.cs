using System;
using System.Linq;
using static MouseDock.Services.Detection.AtkCompx8kProtocol;

namespace MouseDock.Services.Detection;

internal static partial class BatteryReplay
{
    private static Result ReplayAtkCompx8k(Query query, Collection[] collections)
    {
        Result Missing(string status) => new(query.Receiver, query.Interface, query.Protocol, status,
            query.Model, null, null, "unavailable");
        if (query.Status is not ("Online" or "Charging")) return Missing(query.Status);

        var matches = collections.Where(c => !c.Excluded && c.Receiver == query.Receiver && IsCandidate(c.Vid, c.Pid) &&
            MatchesCollection(c.InterfaceLabel, c.Page, c.Usage, c.Input, c.Output, c.Feature)).ToArray();
        if (matches.Length != 1 || (query.Interface.HasValue && query.Interface != matches[0].Interface) ||
            matches[0].ReportIds != "IN[08] OUT[08] FEATURE[]")
            return Missing("collection-mismatch");

        var transcript = (query.Samples ?? []).Where(s => s?.Stage is RequestStage or ResponseStage).ToArray();
        ReadOnlySpan<byte> commands = [LinkCommand, IdentityCommand, BatteryCommand, IdentityCommand, LinkCommand];
        if (transcript.Length != 2 * commands.Length) return Missing("invalid-captured-frame");
        ReferenceBatteryProtocol.Reading battery = null;
        PairedMouse paired = null;
        for (int i = 0; i < commands.Length; i++)
        {
            byte command = commands[i];
            var request = transcript[2 * i];
            var response = transcript[2 * i + 1];
            if (request is not { Stage: RequestStage, Ok: true, Length: ReportLength, At: { } start } ||
                request.Hex != Convert.ToHexString(CompxMouseBattery.CreateCommand(command)) ||
                response is not { Stage: ResponseStage, Ok: true, Length: ReportLength, Hex: { } hex, At: { } end } ||
                hex.Length != ReportLength * 2 || end < start || end - start > TimeSpan.FromMilliseconds(ReplyTimeoutMs) ||
                (i > 0 && start < transcript[2 * i - 1].At))
                return Missing("invalid-captured-frame");

            byte[] raw;
            try { raw = Convert.FromHexString(hex); }
            catch (FormatException) { return Missing("invalid-captured-frame"); }
            if (command == BatteryCommand) battery = DecodeBattery(raw);
            else if (command == IdentityCommand)
            {
                var current = DecodeIdentity(raw);
                if (current == null || (paired != null && paired != current)) return Missing("invalid-captured-frame");
                paired = current;
            }
            else if (DecodeLink(raw) != true) return Missing("invalid-captured-frame");
        }

        return battery != null && paired != null && battery.Status.ToString() == query.Status
            ? new(query.Receiver, matches[0].Interface, query.Protocol, query.Status, paired.Model, battery.Level,
                battery.Charging, "captured-redacted")
            : Missing("invalid-captured-frame");
    }
}
