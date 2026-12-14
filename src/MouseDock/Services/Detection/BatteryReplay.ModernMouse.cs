using System;
using System.Linq;

namespace MouseDock.Services.Detection;

internal static partial class BatteryReplay
{
    private static Result ReplayModernMouse(Query query, Collection[] collections)
    {
        Result Missing(string reason) => new(query.Receiver, query.Interface, query.Protocol, reason,
            query.Model, null, null, "unavailable");
        if (query.Status is not ("Online" or "Charging" or "Full")) return Missing(query.Status);
        var channels = (collections ?? []).Where(c => c != null && c.Receiver == query.Receiver && !c.Excluded &&
            string.Equals(c.Product?.Trim(), query.Model?.Trim(), StringComparison.OrdinalIgnoreCase) &&
            VendorProtocol.IsScopedModernChannel(c.Vid, c.Pid, c.Product, c.Page, c.Usage, c.Input, c.Output, c.Feature)).ToArray();
        if (channels.Length != 1 || channels[0].Interface != query.Interface ||
            channels[0].ReportIds?.StartsWith("IN[4D] OUT[4D] FEATURE[", StringComparison.Ordinal) != true)
            return Missing("collection-mismatch");

        var channel = channels[0];
        var profile = VendorProtocol.ModernMouseProfiles[channel.Product.Trim()];
        byte link = channel.Pid == profile.Wired ? (byte)1 : (byte)2;
        var frames = (query.Samples ?? []).Where(s => s?.Stage is "battery-request" or "battery-response").ToArray();
        if (frames.Length != 4) return Missing("incomplete-transaction");
        var request = Convert.ToHexString(VendorProtocol.BuildMchoseModernRequest());
        int level = -1;
        var status = ReferenceBatteryProtocol.State.Invalid;
        for (int i = 0; i < frames.Length; i += 2)
        {
            if (frames[i] is not { Stage: "battery-request", Ok: true, Length: 64, At: { } start } ||
                frames[i].Hex != request ||
                frames[i+1] is not { Stage: "battery-response", Ok: true, Length: 64, Hex: { Length: 128 } hex, At: { } end } ||
                start > end || end - start > TimeSpan.FromSeconds(1) || (i > 0 && start < frames[i-1].At) ||
                end - frames[0].At > TimeSpan.FromSeconds(3))
                return Missing("invalid-captured-frame");
            try
            {
                if (!VendorProtocol.TryModernScopedFrame(Convert.FromHexString(hex), channel.Product, out level,
                    out status, profile.RequireLink ? link : null)) return Missing("invalid-captured-frame");
            }
            catch (FormatException) { return Missing("invalid-captured-frame"); }
        }
        return status.ToString() == query.Status
            ? new(query.Receiver, query.Interface, query.Protocol, query.Status, channel.Product, level,
                status == ReferenceBatteryProtocol.State.Charging, "captured-redacted")
            : Missing("invalid-captured-frame");
    }
}
