using System;
using System.Linq;
using static MouseDock.Services.Detection.KeyboardExpansionProtocol;

namespace MouseDock.Services.Detection;

internal static class KeyboardExpansionK87By
{
    internal const string Family = "K87By";
    internal const string Reader = "ExtraKeyboard:" + Family;
    internal const string Model = "MCHOSE K87";
    internal const ushort Revision = 0x3000;
    internal const byte Identify = 0x05, Battery = 0x4A;

    internal static bool MatchesProduct(string product) =>
        KeyboardExpansionProfiles.Name(product) is "MCHOSE 2.4G WIRELESS" or
            "MCHOSE 2.4G WIRELESS-K87" or "2.4G WIRELESS RECEIVER-K87";

    private static bool Matches(HidDiscovery.VendorCollectionInfo c, string collection) =>
        c.Vid == 0x05AC && c.Pid == 0x024F && MatchesProduct(c.Product) &&
        c.Path?.Contains(collection, StringComparison.OrdinalIgnoreCase) == true && c.Usage == 2;

    internal static bool IsChannel(HidDiscovery.VendorCollectionInfo c) =>
        Matches(c, "&mi_01&col01#") && c.UsagePage == 0xFF02 &&
        c.Input == 20 && c.Output == 20 && c.Feature == 0;

    internal static bool IsCompanion(HidDiscovery.VendorCollectionInfo c) =>
        Matches(c, "&mi_01&col06#") && c.UsagePage == 0xFF04 &&
        c.Input == 0 && c.Output == 0 && c.Feature == 8;

    internal static byte[] Request(byte command)
    {
        Require(command is Identify or Battery, "Unknown K87 BY query");
        var request = Packet(20, 0x13, command, 1);
        request[19] = (byte)(0x14 + command);
        return request;
    }

    private static bool IsResponse(byte[] report, byte command) =>
        report is { Length: 20 } && report[0] == 0x13 && (report[1] & 0x7F) == command &&
        report[2] == 1 && report[3] == 0 &&
        (report[19] == 0 || report[19] == Checksum(report));

    private static byte Checksum(byte[] report) => unchecked((byte)report.Take(19).Sum(b => (int)b));

    internal const string CompactModelMatchStage = "k87-by-compact-model-match";
    private static ReadOnlySpan<byte> ModelSignature => [3, 0, 0, 0, 1, 0x35];

    internal static byte[] CompactModelResponse()
    {
        var report = Packet(20, 0x13, Identify, 1);
        ModelSignature.CopyTo(report.AsSpan(4));
        report[19] = Checksum(report);
        return report;
    }

    private static bool IsCompactModelResponse(byte[] report) =>
        report is { Length: 20 } && report[1] == Identify &&
        report.AsSpan(4, ModelSignature.Length).SequenceEqual(ModelSignature) &&
        report[19] == Checksum(report);

    internal static ReferenceBatteryProtocol.Reading Read(KeyboardExpansionWire wire) =>
        Read(command =>
        {
            var request = Request(command);
            wire.Trace?.Add("k87-by-request", true, raw: request, keep: true);
            return wire.Exchange(request, b => IsResponse(b, command), 1500, recordTrace: false);
        }, wire.Trace);

    internal static ReferenceBatteryProtocol.Reading Read(Func<byte, byte[]> exchange, BatteryReplay.Trace trace = null)
    {
        // PID is shared. Confirm M HUB's model code before asking for battery, and again
        // after reading so a keyboard change cannot assign a reading to the wrong model.
        void CheckModel()
        {
            var reply = exchange(Identify);
            bool compact = IsCompactModelResponse(reply);
            Require(IsResponse(reply, Identify) && (compact ||
                (reply[4] == ModelSignature.Length &&
                 reply.AsSpan(5, ModelSignature.Length).SequenceEqual(ModelSignature) &&
                 reply.AsSpan(11, 8).IndexOfAnyExcept((byte)0) < 0)), "K87 BY model was not confirmed");

            // PR #60 的型号响应可能含有额外字段，诊断仅记录型号匹配结果。
            if (compact) trace?.Add(CompactModelMatchStage, true);
            else trace?.Add("k87-by-response", true, raw: reply, keep: true);
        }

        CheckModel();
        ReferenceBatteryProtocol.Reading reading = null;
        for (int i = 0; i < 2; i++)
        {
            var reply = exchange(Battery);
            Require(IsResponse(reply, Battery) && reply[4] == 2 && reply[5] <= 100 &&
                (reply[6] & 0x0F) <= 1 && (reply[6] >> 4) <= 1 &&
                reply.AsSpan(7, 12).IndexOfAnyExcept((byte)0) < 0, "Invalid K87 BY battery response");
            trace?.Add("k87-by-response", true, raw: reply, keep: true);
            reading = Value(reply[5], (reply[6] >> 4) == 1, Model);
        }
        CheckModel();
        return reading;
    }
}
