using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using static MouseDock.Services.Detection.ExpansionFacts;

namespace MouseDock.Services.Detection;

internal static class AtkCompx8kProtocol
{
    internal const string Family = "AtkCompx8k111A";
    internal const string Reader = "ExtraMouse:" + Family;
    internal const string RequestStage = "atk-111a-request";
    internal const string ResponseStage = "atk-111a-response";
    internal const int ReportLength = 17;
    internal const int ReplyTimeoutMs = 800;
    internal const byte LinkCommand = 3;
    internal const byte BatteryCommand = 4;
    internal const byte IdentityCommand = CompxMouseBattery.ReadIdentity;
    private const string ChildMarker = "-atk-111a-";
    internal sealed record PairedMouse(string Model, string Identity);

    internal static bool IsCandidate(ushort vid, ushort pid) => vid == 0x373B && pid == 0x111A;

    internal static string ChildPrefix(string receiver) => receiver + ChildMarker;

    internal static string ChildId(string receiver, string identity) =>
        ChildPrefix(receiver) + identity[..5].Replace(":", "") + "-" +
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..12];

    internal static bool TryIdentifyChild(string child, out string receiver, out string model)
    {
        receiver = model = null;
        int marker = child?.IndexOf(ChildMarker, StringComparison.OrdinalIgnoreCase) ?? -1;
        if (marker <= 0 || !child.StartsWith("instance-", StringComparison.OrdinalIgnoreCase)) return false;
        var suffix = child.AsSpan(marker + ChildMarker.Length);
        if (suffix.Length != 17 || suffix[4] != '-' ||
            !byte.TryParse(suffix[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte cid) ||
            !byte.TryParse(suffix.Slice(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte mid) ||
            !ulong.TryParse(suffix[5..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _) ||
            AtkMouseIdentityCatalog.Find(cid, mid) is not { } knownModel) return false;
        receiver = child[..marker];
        model = knownModel;
        return true;
    }

    internal static bool MatchesCollection(string label, ushort page, ushort usage, int input, int output, int feature) =>
        (label == "MI_01" || label?.StartsWith("MI_01/COL_", StringComparison.Ordinal) == true) &&
        page == 0xFF02 && usage == 2 && input == ReportLength && output == ReportLength && feature == 0;

    private static bool Matches(HidDiscovery.VendorCollectionInfo channel)
    {
        if (channel?.Path == null || !IsCandidate(channel.Vid, channel.Pid)) return false;
        HidInventory.ParsePath(channel.Path, out _, out _, out string label);
        return MatchesCollection(label, channel.UsagePage, channel.Usage, channel.Input, channel.Output, channel.Feature);
    }

    internal static HidDiscovery.VendorCollectionInfo SelectChannel(string instance,
        IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels)
    {
        if (string.IsNullOrEmpty(instance) || channels == null) return null;
        var matches = channels.Where(c => Matches(c) &&
            InstanceScope.MatchesUsbInstance(instance, c.Path, c.Vid, c.Pid)).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    internal static bool IsReadOnlyQuery(byte[] request) => request is { Length: ReportLength } &&
        request[1] is LinkCommand or BatteryCommand or IdentityCommand &&
        request.AsSpan().SequenceEqual(CompxMouseBattery.CreateCommand(request[1]));

    internal static ReferenceBatteryProtocol.Reading ReadDevice(ushort vid, ushort pid, string product,
        IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels, BatteryReplay.Trace trace)
    {
        string instance = InstanceScope.Current;
        if (!IsCandidate(vid, pid) || SelectChannel(instance, channels) is not { } channel)
            return ReferenceBatteryProtocol.Reading.Failed("ATK 111A missing or ambiguous USB battery collection");

        return ReferenceQueryGate.Run(instance + ":" + Family, () =>
        {
            using var link = new VendorProtocol.ExpansionHidLink(new(Family, Matches,
                (_, metadata) => Require(metadata.HasInput(8, ReportLength) && metadata.HasOutput(8, ReportLength),
                    "ATK 111A bidirectional Report 08 descriptor missing"),
                OutputAllowed: IsReadOnlyQuery), channel, trace);
            return Read(new ExpansionWire(link, ReportLength, ReportLength), trace);
        }, 6200);
    }

    private static bool HasEnvelope(byte[] raw, byte command, int minPayload) =>
        raw is { Length: ReportLength } && raw[0] == 8 && raw[1] == command &&
        raw[2] == 0 && raw[3] == 0 && raw[4] == 0 && raw[5] >= minPayload && raw[5] <= 10;

    internal static bool? DecodeLink(byte[] raw) =>
        HasEnvelope(raw, LinkCommand, 1) && raw[6] <= 1 && CompxMouseBattery.HasChecksum(raw) ? raw[6] == 1 : null;

    internal static ReferenceBatteryProtocol.Reading DecodeBattery(byte[] raw) =>
        HasEnvelope(raw, BatteryCommand, 2) && raw[7] <= 1 &&
        CompxMouseBattery.TryRead(raw, out int level, out bool charging) && level <= 100
            ? Value(level, charging, "ATK 111A CompX battery response")
            : null;

    internal static PairedMouse DecodeIdentity(byte[] raw)
    {
        if (!HasEnvelope(raw, IdentityCommand, 2) ||
            !CompxMouseBattery.TryReadIdentity(raw, out byte cid, out byte mid) ||
            AtkMouseIdentityCatalog.Find(cid, mid) is not { } model) return null;
        var radioId = raw.AsSpan(12, 4);
        string instance = raw[5] == 10 && radioId.IndexOfAnyExcept((byte)0) >= 0 &&
            radioId.IndexOfAnyExcept((byte)0xFF) >= 0 ? ":" + Convert.ToHexString(radioId) : "";
        return new(model, $"{cid:X2}:{mid:X2}{instance}");
    }

    internal static ReferenceBatteryProtocol.Reading Read(ExpansionWire wire, BatteryReplay.Trace trace)
    {
        byte[] Exchange(byte command, Func<byte[], bool> matches, int visibleLength)
        {
            wire.Drain();
            var request = CompxMouseBattery.CreateCommand(command);
            wire.Send(request);
            trace?.Add(RequestStage, true, raw: request, keep: true);
            try
            {
                var raw = wire.Wait(matches, ReplyTimeoutMs);
                // 链路回复可能含无线标识。只保留校验头、电量与状态所需字段，并重算脱敏帧校验和。
                var visible = new byte[ReportLength];
                raw.AsSpan(0, visibleLength).CopyTo(visible);
                visible[^1] = CompxMouseBattery.ChecksumFor(visible.AsSpan(0, ReportLength - 1));
                trace?.Add(ResponseStage, true, raw: visible, keep: true);
                return raw;
            }
            catch (IOException)
            {
                trace?.Add("atk-111a-response-deadline", false);
                throw;
            }
        }

        bool IsOnline() => DecodeLink(Exchange(LinkCommand, b => DecodeLink(b).HasValue, 7)) == true;
        var offline = new ReferenceBatteryProtocol.Reading(-1, false, false, ReferenceBatteryProtocol.State.Sleep,
            "ATK 111A wireless link offline");
        if (!IsOnline()) return offline;
        var paired = DecodeIdentity(Exchange(IdentityCommand, b => DecodeIdentity(b) != null, 8));
        var battery = DecodeBattery(Exchange(BatteryCommand, b => DecodeBattery(b) != null, 8));
        var current = DecodeIdentity(Exchange(IdentityCommand, b => DecodeIdentity(b) != null, 8));
        if (current != paired) return ReferenceBatteryProtocol.Reading.Failed("ATK 111A pairing changed during battery read");
        return IsOnline() ? battery with { Model = paired.Model, Identity = paired.Identity } : offline;
    }
}
