using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static MouseDock.Services.Detection.ExpansionFacts;

namespace MouseDock.Services.Detection;

internal static class ValkyrieRongyuanProtocol
{
    internal const string Family = "ValkyrieRongyuan";
    internal const string Reader = "ExtraMouse:" + Family;
    internal const int FeatureLength = 65;
    internal const ushort SuperUsb = 0xA336, SuperRadio = 0xA337;
    internal const byte ReportId = 0;
    internal const byte IdentityCommand = 0x8F;
    internal const byte ProfileCommand = 0x9F;
    internal const byte ReadDpiCommand = 0x90;
    internal const byte WriteDpiCommand = 0x10;
    internal const byte StatusCommand = 0xF7;
    internal const byte SelectCommand = 0xF6;
    internal const byte ResponseCommand = 0xFC;
    internal const string FirstIdentityStage = "vk-ry-first-id";
    internal const string PowerStage = "vk-ry-mouse-status";
    internal const string LastIdentityStage = "vk-ry-last-id";

    internal sealed record Model(string Name, ushort Usb, ushort Receiver, uint DeviceId, int Maximum,
        int Step = 50, uint AlternateDeviceId = 0)
    {
        internal bool Accepts(uint id) => id == DeviceId || AlternateDeviceId != 0 && id == AlternateDeviceId;
    }

    internal sealed record Profile(Model Model, bool Wired)
    {
        internal DpiProfile Dpi => new(ValkyrieMouseProtocol.Vid, Wired ? Model.Usb : Model.Receiver,
            0xFFFF, 2, Model.Name, DpiFamily.ValkyrieRongyuan, Wired);
    }

    // VK HUB index.8358f9f9.js: each wired product and mouse ID comes from VKMS;
    // each receiver is also explicitly listed as a 2.4G collection under the same VID.
    private static readonly Model[] models =
    [
        new("VK M5 Lite",  0xA318, 0xA319, 3090, 24000),
        new("VK M5",       0xA321, 0xA322, 2914, 26000),
        new("VK M5 PRO",   0xA328, 0xA329, 3395, 42000, AlternateDeviceId: 3572),
        new("VK M5 EVO",   0xA333, 0xA334, 3855, 42000),
        new("VK M5 Super", SuperUsb, SuperRadio, 3857, 42000),
        new("VK M5 MAX",   0xA339, 0xA340, 4099, 65000, Step: 1),
        new("VK M4",       0xA345, 0xA346, 4155, 42000),
        new("VK M5 Ultra", 0xA351, 0xA352, 4118, 65000),
        new("VK M7 PRO",   0xA354, 0xA355, 3941, 65000)
    ];

    internal static Profile Find(ushort vid, ushort pid) =>
        vid == ValkyrieMouseProtocol.Vid && Array.Find(models, m => pid == m.Usb || pid == m.Receiver) is { } model
            ? new(model, pid == model.Usb) : null;

    internal static bool MatchesCollection(int mi, ushort page, ushort usage, int feature) =>
        mi == 2 && page == 0xFFFF && usage == 2 && feature == FeatureLength;

    private static bool MatchesCollection(HidDiscovery.VendorCollectionInfo channel) =>
        channel != null && Mi(channel, 2) && MatchesCollection(2, channel.UsagePage, channel.Usage, channel.Feature);

    internal static ReferenceBatteryProtocol.Reading ReadDevice(ushort vid, ushort pid, string product,
        IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels, BatteryReplay.Trace trace)
    {
        var profile = Find(vid, pid);
        string instance = InstanceScope.Current;
        if (profile == null || string.IsNullOrWhiteSpace(instance))
            return ReferenceBatteryProtocol.Reading.Failed("VK HUB physical USB identity unavailable");

        var candidates = (channels ?? []).Where(c => MatchesCollection(c) && c.Vid == vid && c.Pid == pid &&
            InstanceScope.MatchesUsbInstance(instance, c.Path, vid, pid)).Take(2).ToArray();
        if (candidates.Length != 1)
            return ReferenceBatteryProtocol.Reading.Failed("VK HUB missing or ambiguous USB collection");

        bool scanDpi = BatteryReplay.Current == null && profile.Model.Usb == SuperUsb;
        return ReferenceQueryGate.Run(instance + ":" + Family, () =>
        {
            using var link = new VendorProtocol.ExpansionHidLink(new(Family, MatchesCollection,
                (_, metadata) => Require(metadata.FeatureIds.SetEquals([ReportId]), "VK HUB unnumbered Feature descriptor unavailable"),
                FeatureOnly: true), candidates[0], trace);
            return ReadBattery(profile, link, trace, scanDpi);
        }, 3400);
    }

    internal static ReferenceBatteryProtocol.Reading ReadBattery(Profile profile, ReferenceBatteryProtocol.ILink link,
        BatteryReplay.Trace trace = null, bool scanDpi = false)
    {
        long started = link.Now;
        uint first = Confirm(profile, link, retryWake: true);
        Trace(trace, FirstIdentityStage, IdentityBytes(first));
        // 官网有线连接的 100% 来自界面初始值。F7 的电量只属于在线接收器后的鼠标。
        int level = -1;
        if (!profile.Wired)
        {
            byte[] status = Status(link);
            Trace(trace, PowerStage, StatusEvidence(status));
            level = DecodePower(status) ?? -1;
            uint final = Confirm(profile, link);
            if (final != first) throw new InvalidDataException("VK HUB mouse identity changed");
            Trace(trace, LastIdentityStage, IdentityBytes(final));
        }
        var result = Value(level, diagnostic: level >= 0
            ? "VK HUB F7 device-reported battery; charging unavailable"
            : "VK HUB mouse confirmed; battery unavailable")
            with { Model = profile.Model.Name, MouseTypeConfirmed = true };
        // 只在常规扫描的剩余预算内读档位。保留已确认的电量，设置操作仍需重新读表。
        if (!scanDpi || profile.Model.Usb != SuperUsb || link.Now - started > 1500) return result;
        try
        {
            var dpi = ValkyrieRongyuanDpi.ReadConfirmed(profile, link, first, started + 2800);
            return result with { DpiValue = dpi.Current.X, Dpi = dpi.CardState };
        }
        catch (Exception error) when (error is InvalidDataException or IOException or TimeoutException)
        {
            return result with { Diagnostic = result.Diagnostic + " · DPI unavailable" };
        }
    }

    private static void Trace(BatteryReplay.Trace trace, string stage, byte[] evidence) =>
        trace?.Add(stage, true, raw: evidence, keep: true);

    internal static byte[] IdentityBytes(uint id)
    {
        var result = new byte[5];
        result[0] = IdentityCommand;
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(1), id);
        return result;
    }

    internal static uint? DecodeIdentity(byte[] data) =>
        data != null && (data.Length is 5 or 64) && data[0] == IdentityCommand
            ? BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(1)) : null;

    private static byte[] StatusEvidence(byte[] status) =>
        [status[0], 0, status[2], 0, status[4], status[5], status[6], 0, status[8]];

    private static bool OnlineStatus(byte[] status) =>
        status != null && status.Length is 9 or 64 && status[0] <= 1 && status[4] == 0 &&
        status[5] <= 1 && status[6] is 2 or 3 && status[8] == 0;

    internal static int? DecodePower(byte[] status) => OnlineStatus(status) && status[2] <= 100 ? status[2] : null;

    private static byte[] Status(ReferenceBatteryProtocol.ILink link)
    {
        Send(link, Frame(StatusCommand));
        link.Delay(20);
        var status = GetBody(link);
        if (!OnlineStatus(status)) throw new IOException("VK HUB receiver has no online mouse status");
        return status;
    }

    private static void AwaitStatus(ReferenceBatteryProtocol.ILink link, int flag, long deadline)
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            if (link.Now >= deadline) throw new TimeoutException("VK HUB scan deadline");
            if (Status(link)[flag] == 1) return;
            link.Delay(70);
        }
        throw new TimeoutException("VK HUB receiver response timed out");
    }

    private static void SelectMouse(ReferenceBatteryProtocol.ILink link, long deadline = long.MaxValue)
    {
        AwaitStatus(link, 5, deadline);
        Send(link, Frame(SelectCommand, 5));
        link.Delay(15);
    }

    internal static uint Confirm(Profile profile, ReferenceBatteryProtocol.ILink link, bool retryWake = false)
    {
        // 原厂 ___whoAmI 在接收器刚唤醒、没有匹配回复时重新发起身份请求。
        // 只在首轮预算充足时补查一次，明确离线、错误型号和异常报文不重试。
        long start = link.Now;
        byte[] response;
        try { response = Query(profile, link, IdentityCommand); }
        catch (TimeoutException) when (retryWake && !profile.Wired && profile.Model.Receiver == SuperRadio && link.Now - start < 600)
        {
            link.Delay(500);
            response = Query(profile, link, IdentityCommand);
        }
        uint id = DecodeIdentity(response) ?? 0;
        if (!profile.Model.Accepts(id)) throw new InvalidDataException("VK HUB mouse model does not match this USB product");
        return id;
    }

    internal static byte[] Query(Profile profile, ReferenceBatteryProtocol.ILink link, byte command, byte argument = 0,
        long deadline = long.MaxValue)
    {
        if (link.Now >= deadline) throw new TimeoutException("VK HUB scan deadline");
        if (!profile.Wired) SelectMouse(link, deadline);
        byte[] request = Frame(command, argument);
        Send(link, request);
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (link.Now >= deadline) throw new TimeoutException("VK HUB scan deadline");
            link.Delay(profile.Wired ? 30 : 80);
            if (!profile.Wired)
            {
                if (link.Now >= deadline) throw new TimeoutException("VK HUB scan deadline");
                AwaitStatus(link, 0, deadline);
                Send(link, Frame(ResponseCommand));
                link.Delay(20);
            }
            var body = GetBody(link);
            if (body != null && body[0] == command && !body.AsSpan().SequenceEqual(request.AsSpan(1)) &&
                (command != ReadDpiCommand || body[1] == argument))
                return body;
        }
        throw new TimeoutException("VK HUB mouse did not return a matching Feature response");
    }

    internal static void PrepareWrite(Profile profile, ReferenceBatteryProtocol.ILink link)
    {
        if (!profile.Wired) SelectMouse(link);
    }

    private static void Send(ReferenceBatteryProtocol.ILink link, byte[] frame)
    {
        if (!link.SetFeature(frame)) throw new IOException("VK HUB Feature request was not sent");
    }

    private static byte[] GetBody(ReferenceBatteryProtocol.ILink link)
    {
        var report = link.GetFeature(ReportId, FeatureLength);
        return report is { Length: FeatureLength } && report[0] == ReportId ? report[1..] : null;
    }

    internal static byte[] Frame(byte command, byte argument = 0)
    {
        var frame = Packet(FeatureLength, ReportId, command, argument);
        if (command is not (StatusCommand or SelectCommand or ResponseCommand)) Sign(frame);
        return frame;
    }

    internal static void Sign(byte[] frame) => frame[8] = Checksum(frame);

    private static byte Checksum(byte[] frame)
    {
        int sum = 0;
        foreach (byte b in frame.AsSpan(1, 7)) sum += b;
        return unchecked((byte)(255 - sum));
    }

    internal static bool AllowedFeature(Profile profile, byte[] frame)
    {
        if (profile == null || frame is not { Length: FeatureLength } || frame[0] != ReportId) return false;
        byte cmd = frame[1];
        if (cmd is StatusCommand or SelectCommand or ResponseCommand)
            return !profile.Wired && frame.AsSpan().SequenceEqual(Frame(cmd, cmd == SelectCommand ? (byte)5 : (byte)0));
        if (cmd is IdentityCommand or ProfileCommand)
            return frame.AsSpan().SequenceEqual(Frame(cmd));
        if (cmd == ReadDpiCommand)
            return frame[2] < 8 && frame.AsSpan().SequenceEqual(Frame(cmd, frame[2]));

        return cmd == WriteDpiCommand && frame[8] == Checksum(frame) &&
            ValkyrieRongyuanDpi.IsWriteFrame(profile, frame);
    }
}
