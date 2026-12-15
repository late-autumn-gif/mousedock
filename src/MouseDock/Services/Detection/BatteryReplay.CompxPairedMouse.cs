using System;
using System.Linq;
using static MouseDock.Services.Detection.CompxPairedMouseProtocol;

namespace MouseDock.Services.Detection;

internal static partial class BatteryReplay
{
    private static Result ReplayCompxPairedMouse(Query query, Collection[] collections, Profile profile)
    {
        Result Missing(string status) => new(query.Receiver, query.Interface, query.Protocol, status,
            query.Model, null, null, "unavailable");
        if (query.Status is not ("Online" or "Charging")) return Missing(query.Status);

        var matches = collections.Where(c => !c.Excluded && c.Receiver == query.Receiver && c.Vid == profile.Vid && c.Pid == profile.Pid &&
            MatchesCollection(profile, c.InterfaceLabel, c.Page, c.Usage, c.Input, c.Output, c.Feature)).ToArray();
        string reportIds = matches.Length == 1 ? matches[0].ReportIds : null;
        if (matches.Length != 1 || (query.Interface.HasValue && query.Interface != matches[0].Interface) ||
            (profile == R11 ? reportIds?.StartsWith("IN[08] OUT[08] FEATURE[", StringComparison.Ordinal) != true
                : reportIds != "IN[08] OUT[08] FEATURE[]"))
            return Missing("collection-mismatch");

        var transcript = (query.Samples ?? []).Where(s => s != null &&
            (s.Stage == profile.RequestStage || s.Stage == profile.ResponseStage)).ToArray();
        ReadOnlySpan<byte> commands = [LinkCommand, profile.PairingCommand, BatteryCommand, profile.PairingCommand, LinkCommand];
        if (transcript.Length != 2 * commands.Length) return Missing("invalid-captured-frame");
        ReferenceBatteryProtocol.Reading battery = null;
        PairedMouse paired = null;
        for (int i = 0; i < commands.Length; i++)
        {
            byte command = commands[i];
            var request = transcript[2 * i];
            var response = transcript[2 * i + 1];
            if (request is not { Ok: true, Length: ReportLength, At: { } start } ||
                request.Stage != profile.RequestStage ||
                request.Hex != Convert.ToHexString(Request(profile, command)) ||
                response is not { Ok: true, Length: ReportLength, Hex: { } hex, At: { } end } ||
                response.Stage != profile.ResponseStage ||
                hex.Length != ReportLength * 2 || end < start || end - start > TimeSpan.FromMilliseconds(ReplyTimeoutMs) ||
                (i > 0 && start < transcript[2 * i - 1].At))
                return Missing("invalid-captured-frame");

            byte[] raw;
            try { raw = Convert.FromHexString(hex); }
            catch (FormatException) { return Missing("invalid-captured-frame"); }
            if (command == BatteryCommand) battery = DecodeBattery(profile, raw);
            else if (command == profile.PairingCommand)
            {
                var current = DecodeIdentity(profile, raw);
                if (current == null || (paired != null && paired != current)) return Missing("invalid-captured-frame");
                paired = current;
            }
            else if (DecodeLink(raw) != true) return Missing("invalid-captured-frame");
        }

        bool chargeRetained = profile.Family != "VxeMadR8k" ||
            query.Samples.Any(s => s is { Stage: "mad-1040-charge-retained", Ok: true });
        return battery != null && paired != null && battery.Status.ToString() == query.Status
            ? new(query.Receiver, matches[0].Interface, query.Protocol, query.Status, paired.Model, battery.Level,
                chargeRetained && battery.ChargingKnown ? battery.Charging : null, "captured-redacted")
            : Missing("invalid-captured-frame");
    }
}
