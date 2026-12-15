using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using static MouseDock.Services.Detection.ExpansionFacts;

namespace MouseDock.Services.Detection;

internal static class CompxPairedMouseProtocol
{
    private const string AtkFamily = "AtkCompx8k111A";
    internal const string AtkReader = "ExtraMouse:" + AtkFamily;
    internal const string Me5Model = "Dark Project ME5 Pro";
    internal const string R11Model = "Attack Shark R11 Ultra";
    private const byte R11IdentityCommand = 1;
    // Control HUB 的只读身份握手。该固定挑战值已在 R11 Ultra 的公开实现中实测。
    private static readonly byte[] R11IdentityRequest = Packet(ReportLength, 8, R11IdentityCommand,
        0, 0, 0, 8, 0x92, 0xAA, 0x58, 0x79, 0, 0, 0, 0, 0, 0, 0x37);
    internal const int ReportLength = 17;
    internal const int ReplyTimeoutMs = 800;
    internal const byte LinkCommand = 3;
    internal const byte BatteryCommand = 4;
    internal const byte IdentityCommand = CompxMouseBattery.ReadIdentity;
    internal sealed record PairedMouse(string Model, string Identity);

    internal sealed record Profile(ushort Vid, ushort Pid, string Family, string TracePrefix,
        Func<byte, byte, string> FindModel, bool ChargingConfirmed)
    {
        internal byte PairingCommand => this == R11 ? R11IdentityCommand : IdentityCommand;
        internal string Reader { get; } = "ExtraMouse:" + Family;
        internal string RequestStage { get; } = TracePrefix + "-request";
        internal string ResponseStage { get; } = TracePrefix + "-response";
        private string ChildMarker { get; } = "-" + TracePrefix + "-";

        internal string ChildPrefix(string receiver) => receiver + ChildMarker;

        internal string ChildId(string receiver, string identity) =>
            ChildPrefix(receiver) + identity[..5].Replace(":", "") + "-" +
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..12];

        internal bool TryIdentifyChild(string child, out string receiver, out string model)
        {
            receiver = model = null;
            string separator = ChildMarker;
            int marker = child?.IndexOf(separator, StringComparison.OrdinalIgnoreCase) ?? -1;
            if (marker <= 0 || !child.StartsWith("instance-", StringComparison.OrdinalIgnoreCase)) return false;
            var suffix = child.AsSpan(marker + separator.Length);
            if (suffix.Length != 17 || suffix[4] != '-' ||
                !byte.TryParse(suffix[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte cid) ||
                !byte.TryParse(suffix.Slice(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte mid) ||
                !ulong.TryParse(suffix[5..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _) ||
                FindModel(cid, mid) is not { } knownModel) return false;
            receiver = child[..marker];
            model = knownModel;
            return true;
        }
    }

    internal static readonly Profile Atk = new(0x373B, 0x111A, AtkFamily, "atk-111a",
        AtkMouseIdentityCatalog.Find, ChargingConfirmed: true);
    internal static readonly Profile Me5 = new(0x3554, 0xF5BC, "DarkProjectMe5Pro8k", "me5-f5bc",
        (cid, mid) => (cid, mid) == (0x6B, 0x02) ? Me5Model : null, ChargingConfirmed: false);
    internal static readonly Profile R11 = new(0x3554, 0xFB44, "AttackSharkR11Ultra", "r11-fb44",
        (cid, mid) => (cid, mid) == (0x7C, 0x03) ? R11Model : null, ChargingConfirmed: false);
    // 两款接收器也能搭配 Major、Plus 等型号，只有标准 MAD R 的 CID/MID 为 02/31。
    private static string MadRModel(byte cid, byte mid) => (cid, mid) == (2, 49) ? "VXE MAD R" : null;
    private static readonly Profile[] Profiles =
    [
        Atk, Me5, R11,
        new(0x373B, 0x104D, "VxeMadR1k", "mad-104d", MadRModel, ChargingConfirmed: false),
        new(0x373B, 0x1040, "VxeMadR8k", "mad-1040", MadRModel, ChargingConfirmed: true)
    ];

    internal static Profile Find(ushort vid, ushort pid)
    {
        foreach (var profile in Profiles)
            if (profile.Vid == vid && profile.Pid == pid) return profile;
        return null;
    }
    internal static Profile FindReader(string reader) => Array.Find(Profiles, profile => profile.Reader == reader);
    internal static bool TryIdentifyChild(string child, out string receiver, out string model)
    {
        foreach (var profile in Profiles)
            if (profile.TryIdentifyChild(child, out receiver, out model)) return true;
        receiver = model = null;
        return false;
    }

    internal static bool MatchesCollection(Profile profile, string label, ushort page, ushort usage,
        int input, int output, int feature) =>
        page == 0xFF02 && usage == 2 && input == ReportLength && output == ReportLength &&
        (profile == R11 ? label?.StartsWith("MI_", StringComparison.Ordinal) == true
            : feature == 0 && (label == "MI_01" || label?.StartsWith("MI_01/COL_", StringComparison.Ordinal) == true));

    private static bool Matches(Profile profile, HidDiscovery.VendorCollectionInfo channel)
    {
        if (channel?.Path == null || channel.Vid != profile.Vid || channel.Pid != profile.Pid) return false;
        HidInventory.ParsePath(channel.Path, out _, out _, out string label);
        return MatchesCollection(profile, label, channel.UsagePage, channel.Usage, channel.Input, channel.Output, channel.Feature);
    }

    internal static HidDiscovery.VendorCollectionInfo SelectChannel(Profile profile, string instance,
        IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels)
    {
        if (string.IsNullOrEmpty(instance) || channels == null) return null;
        var matches = channels.Where(c => Matches(profile, c) &&
            InstanceScope.MatchesUsbInstance(instance, c.Path, c.Vid, c.Pid)).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    internal static byte[] Request(Profile profile, byte command) =>
        profile == R11 && command == R11IdentityCommand ? (byte[])R11IdentityRequest.Clone() :
            CompxMouseBattery.CreateCommand(command);

    internal static bool IsReadOnlyQuery(Profile profile, byte[] request) => request is { Length: ReportLength } &&
        (request[1] is LinkCommand or BatteryCommand || request[1] == profile.PairingCommand) &&
        request.AsSpan().SequenceEqual(Request(profile, request[1]));

    internal static ReferenceBatteryProtocol.Reading ReadDevice(ushort vid, ushort pid, string product,
        IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels, BatteryReplay.Trace trace)
    {
        string instance = InstanceScope.Current;
        if (Find(vid, pid) is not { } profile || SelectChannel(profile, instance, channels) is not { } channel)
            return ReferenceBatteryProtocol.Reading.Failed("CompX missing or ambiguous USB battery collection");

        return ReferenceQueryGate.Run(instance + ":" + profile.Family, () =>
        {
            using var link = new VendorProtocol.ExpansionHidLink(new(profile.Family, c => Matches(profile, c),
                (_, metadata) => Require(metadata.HasInput(8, ReportLength) && metadata.HasOutput(8, ReportLength),
                    "CompX bidirectional Report 08 descriptor missing"),
                OutputAllowed: request => IsReadOnlyQuery(profile, request)), channel, trace);
            return Read(profile, new ExpansionWire(link, ReportLength, ReportLength), trace);
        }, 6200);
    }

    private static bool HasEnvelope(byte[] raw, byte command, int minPayload) =>
        raw is { Length: ReportLength } && raw[0] == 8 && raw[1] == command &&
        raw[2] == 0 && raw[3] == 0 && raw[4] == 0 && raw[5] >= minPayload && raw[5] <= 10;

    internal static bool? DecodeLink(byte[] raw) =>
        HasEnvelope(raw, LinkCommand, 1) && raw[6] <= 1 && CompxMouseBattery.HasChecksum(raw) ? raw[6] == 1 : null;

    internal static ReferenceBatteryProtocol.Reading DecodeBattery(Profile profile, byte[] raw)
    {
        if (!HasEnvelope(raw, BatteryCommand, 2) || raw[7] > 1 ||
            !CompxMouseBattery.TryRead(raw, out int level, out bool charging))
            return null;

        // R11 的扩展应答在字节 10 标记另一电量字段。保留该标记，避免误用旧布局的读数。
        if (profile == R11 && raw[10] == 1)
        {
            if (raw[5] < 6) return null;
            level = raw[11];
        }
        return level <= 100 ? Value(level, profile.ChargingConfirmed ? charging : null, "CompX battery response") with
        {
            Millivolts = profile.Family is "VxeMadR8k" or "VxeMadR1k" ? CompxMouseBattery.MadRMillivolts(raw) : null
        } : null;
    }

    internal static PairedMouse DecodeIdentity(Profile profile, byte[] raw)
    {
        if (profile == R11)
        {
            if (!HasEnvelope(raw, R11IdentityCommand, 7) || !CompxMouseBattery.HasChecksum(raw) ||
                raw[12] != 5 || profile.FindModel(raw[10], raw[11]) is not { } r11)
                return null;
            // 握手只证明机型和无线模式。设备实例仍按物理接收器隔离。
            return new(r11, $"{raw[10]:X2}:{raw[11]:X2}");
        }
        if (!HasEnvelope(raw, IdentityCommand, 2) ||
            !CompxMouseBattery.TryReadIdentity(raw, out byte cid, out byte mid) ||
            profile.FindModel(cid, mid) is not { } model) return null;
        var radioId = raw.AsSpan(12, 4);
        string instance = raw[5] == 10 && radioId.IndexOfAnyExcept((byte)0) >= 0 &&
            radioId.IndexOfAnyExcept((byte)0xFF) >= 0 ? ":" + Convert.ToHexString(radioId) : "";
        return new(model, $"{cid:X2}:{mid:X2}{instance}");
    }

    internal static ReferenceBatteryProtocol.Reading Read(Profile profile, ExpansionWire wire, BatteryReplay.Trace trace)
    {
        byte[] Exchange(byte command, Func<byte[], bool> matches, int visibleLength)
        {
            wire.Drain();
            var request = Request(profile, command);
            wire.Send(request);
            trace?.Add(profile.RequestStage, true, raw: request, keep: true);
            try
            {
                var raw = wire.Wait(matches, ReplyTimeoutMs);
                // 链路回复可能含无线标识。只保留校验头、电量与状态所需字段，并重算脱敏帧校验和。
                var visible = new byte[ReportLength];
                if (profile.Family is "VxeMadR8k" or "VxeMadR1k" && command == BatteryCommand)
                {
                    // 老报告把充电位清零，不能回放成未充电。新版明确记录该位已经保留。
                    if (profile.ChargingConfirmed) trace?.Add("mad-1040-charge-retained", true);
                    if (CompxMouseBattery.MadRMillivolts(raw).HasValue) visibleLength = 10;
                }
                raw.AsSpan(0, visibleLength).CopyTo(visible);
                if (profile == R11 && (command == R11IdentityCommand || command == BatteryCommand))
                {
                    // 仅保留 R11 的型号及无线模式，或扩展布局的百分比。
                    if (command == R11IdentityCommand) raw.AsSpan(10, 3).CopyTo(visible.AsSpan(10));
                    else if (raw[10] == 1) raw.AsSpan(10, 2).CopyTo(visible.AsSpan(10));
                }
                visible[^1] = CompxMouseBattery.ChecksumFor(visible.AsSpan(0, ReportLength - 1));
                trace?.Add(profile.ResponseStage, true, raw: visible, keep: true);
                return raw;
            }
            catch (IOException)
            {
                trace?.Add(profile.ResponseStage + "-deadline", false);
                throw;
            }
        }

        bool IsOnline() => DecodeLink(Exchange(LinkCommand, b => DecodeLink(b).HasValue, 7)) == true;
        var offline = new ReferenceBatteryProtocol.Reading(-1, false, false, ReferenceBatteryProtocol.State.Sleep,
            "CompX wireless link offline");
        if (!IsOnline()) return offline;
        PairedMouse Identify() => DecodeIdentity(profile, Exchange(profile.PairingCommand,
            b => DecodeIdentity(profile, b) != null, profile == R11 ? 6 : 8));
        var paired = Identify();
        var battery = DecodeBattery(profile, Exchange(BatteryCommand, b => DecodeBattery(profile, b) != null,
            profile.ChargingConfirmed ? 8 : 7));
        var current = Identify();
        if (current != paired) return ReferenceBatteryProtocol.Reading.Failed("CompX pairing changed during battery read");
        return IsOnline() ? battery with { Model = paired.Model, Identity = paired.Identity } : offline;
    }
}
