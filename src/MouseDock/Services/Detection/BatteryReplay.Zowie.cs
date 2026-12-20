using System;
using System.Linq;

namespace MouseDock.Services.Detection;

internal static partial class BatteryReplay
{
    private static Result ReplayZowie(Query query, Collection[] collections)
    {
        Result Missing() => new(query.Receiver, null, query.Protocol, "unavailable", query.Model, null, null, "unavailable");
        var endpoints = (collections ?? []).Where(c => c != null && !c.Excluded && c.Receiver == query.Receiver &&
            ZowieProtocol.Matches(c.Vid, c.Pid)).ToArray();
        if (string.IsNullOrWhiteSpace(query.Receiver) || endpoints.Length == 0 ||
            collections.Any(c => c != null && !c.Excluded && c.Receiver == query.Receiver &&
                (c.Vid != ZowieProtocol.Vid || c.Pid != endpoints[0].Pid))) return Missing();
        ushort pid = endpoints[0].Pid;
        var input = endpoints.Where(c => ZowieProtocol.Input(pid, c.Page, c.Usage, c.Input, c.Output)).ToArray();
        if (input.Length != 1) return Missing();
        bool standardPair = false;
        if (ZowieProtocol.IsCw(pid))
        {
            if (query.Interface.HasValue && query.Interface != input[0].Interface) return Missing();
            if (input[0].ReportIds?.StartsWith("IN[00] OUT[00] ", StringComparison.Ordinal) != true) return Missing();
        }
        else
        {
            var output = endpoints.Where(c => ZowieProtocol.Output(pid, c.Page, c.Usage, c.Input, c.Output)).ToArray();
            if (output.Length != 1 || output[0].Interface == input[0].Interface ||
                (query.Interface.HasValue && query.Interface != input[0].Interface && query.Interface != output[0].Interface) ||
                input[0].ReportIds?.StartsWith("IN[09] ", StringComparison.Ordinal) != true ||
                output[0].ReportIds?.Contains(" OUT[08] ", StringComparison.Ordinal) != true) return Missing();
            standardPair = input[0] is { Usage: 0, Output: 0 } && output[0] is { Usage: 0, Input: 0 };
        }

        var frames = (query.Samples ?? []).Where(s => s?.Stage?.StartsWith("zowie-", StringComparison.Ordinal) == true).ToArray();
        int pos = 0;
        byte[] Next(byte cmd)
        {
            if (pos + 2 > frames.Length) return null;
            var tx = frames[pos++];
            var rx = frames[pos++];
            var request = ZowieProtocol.Request(pid, cmd);
            if (!tx.Ok || tx.Stage != "zowie-request" || tx.Sequence != cmd || tx.Length != request.Length ||
                tx.Hex != Convert.ToHexString(request) || !rx.Ok || rx.Stage != "zowie-response" ||
                rx.Sequence != cmd || rx.Length != ZowieProtocol.Prefix(pid, cmd) || rx.Hex?.Length != rx.Length * 2 ||
                tx.At is not { } start || rx.At is not { } end || start > end ||
                (pos > 2 && start < frames[pos - 3].At) || end - start > TimeSpan.FromMilliseconds(900) ||
                end - frames[0].At > TimeSpan.FromMilliseconds(2100)) return null;
            var raw = new byte[ZowieProtocol.IsCw(pid) ? 64 : 16];
            try { Convert.FromHexString(rx.Hex).CopyTo(raw, 0); }
            catch (FormatException) { return null; }
            return ZowieProtocol.Valid(pid, cmd, raw) ? raw : null;
        }

        var reading = ZowieProtocol.Decode(pid, Next);
        if (pid == ZowieProtocol.Dw && reading.CachedCentivolts.HasValue && pos < frames.Length)
        {
            if (!standardPair || Next(0x24) is not { } stats ||
                frames[pos - 1].At - frames[pos - 2].At > TimeSpan.FromMilliseconds(80)) return Missing();
            reading = ZowieProtocol.WithRadioEvidence(reading, stats);
        }
        if (reading.Status == ReferenceBatteryProtocol.State.Failed || pos != frames.Length ||
            reading.Status.ToString() != query.Status || reading.Model != query.Model) return Missing();
        if (reading.CachedCentivolts is int cv)
            return new(query.Receiver, null, query.Protocol, query.Status, reading.Model, null, null,
                "receiver-cached-voltage", ZowieProtocol.Band(cv, null),
                ZowieReceivedPackets: reading.ZowieReceivedPackets ? true : null);
        return new(query.Receiver, null, query.Protocol, query.Status, reading.Model, reading.Level < 0 ? null : reading.Level,
            reading.ChargingKnown ? reading.Charging : null, ZowieProtocol.VoltageUsb(pid) ? "usb-voltage" : "captured-redacted",
            Millivolts: reading.Millivolts, ZowieChargeMode: reading.ZowieChargeMode);
    }
}
