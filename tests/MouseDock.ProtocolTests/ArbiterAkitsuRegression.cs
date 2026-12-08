using System.Buffers.Binary;
using System.IO;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Services.Detection;
using static MouseDock.Services.Detection.ArbiterAkitsuProtocol;

internal static class ArbiterAkitsuRegression
{
    internal static int Run()
    {
        int count = 0;
        void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException("Akitsu: " + name);
            count++;
        }
        bool Reject(Action action)
        {
            try { action(); return false; }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or TimeoutException or ArgumentException)
            { return true; }
        }

        var cases = new (ushort Pid, ushort MousePid, int Max)[]
        {
            (0x0009, 0x0009, 26000), (0x000A, 0x0009, 26000),
            (0x0038, 0x0038, 30000), (0x0039, 0x0038, 30000),
            (0x0066, 0x0066, 30000), (0x0067, 0x0066, 30000)
        };
        foreach (var (pid, mouse, max) in cases)
        {
            var p = Find(Vid, pid);
            var route = ExtraDeviceRoutes.Find(Vid, pid, "Vancer Akitsu Mouse");
            Check(p.MousePid == mouse && p.Maximum == max && route is { Kind: DeviceKind.Mouse, DiscoveredKind: DeviceKind.Other } &&
                route.Reader == Reader && route.MouseIdentityName == p.Model && route.Transport == (p.Wired ? "USB" : "2.4G") &&
                DeviceRoutes.IsKnown(Vid, pid, "Vancer Akitsu Mouse") && DpiProfiles.Native(Vid, pid) == p.Dpi,
                $"{pid:X4} routes by exact model and transport");
            var trace = new BatteryReplay.Trace();
            var link = new Link(p);
            var result = ReadBattery(p, link, trace);
            Check(result is { Level: 84, MouseTypeConfirmed: true, ChargingKnown: true, Charging: false } &&
                result.Model == p.Model && link.Commands.Select(r => r[6]).SequenceEqual(new byte[] { Firmware, Battery, Firmware }),
                $"{pid:X4} confirms mouse identity before and after battery");
            var collection = new BatteryReplay.Collection("r1", 1, Vid, pid, "Vancer Akitsu Mouse", 0xFFFF, 0, 0, 0, 65,
                false, false, ReportIds: "IN[] OUT[] FEATURE[00]");
            var samples = trace.Snapshot();
            var query = new BatteryReplay.Query("r1", null, Reader, result.Status.ToString(), p.Model, 84, samples);
            Check(BatteryReplay.Replay(query, [collection]) is { Percent: 84, Charging: false, ValueKind: "captured-redacted" } replay &&
                replay.Model == p.Model && samples.All(s => s.Hex?.Contains("EE") != true),
                $"{pid:X4} captures only safe fields and replays");
            Check(BatteryReplay.Replay(query, [collection with { Receiver = "r2" }]).Percent == null &&
                BatteryReplay.Replay(query, [collection with { ReportIds = "IN[] OUT[] FEATURE[02]" }]).Percent == null &&
                BatteryReplay.Replay(query, [collection, collection with { Interface = 2 }]).Percent == null &&
                BatteryReplay.Replay(query with { Samples = samples[..^1] }, [collection]).Percent == null,
                $"{pid:X4} rejects wrong interface, receiver, and incomplete evidence");

            var dpi = DpiProtocol.Read(p.Dpi, link);
            Check(dpi is { Active: 0, Writable: true, Step: 50 } && dpi.Current.X == 2400 && dpi.Maximum == max &&
                dpi.Stages.Count == 2 && dpi.Stages[1] == new DpiStage(800, 800), $"{pid:X4} reads two real DPI values");
            var edited = DpiProtocol.Apply(p.Dpi, link, dpi, 0, max, () => { });
            Check(edited.Current == new DpiStage(max, max) && edited.Stages[1] == dpi.Stages[1] &&
                link.Commands.Any(r => r[5] == 1 && r[6] == 1 && r[4] == 26), $"{pid:X4} official table write and full read-back");
            var switched = DpiProtocol.Apply(p.Dpi, link, edited, 1, null, () => { });
            Check(switched.Active == 1 && switched.Stages.SequenceEqual(edited.Stages) &&
                link.Commands.Any(r => r[5] == 1 && r[6] == 2 && r[8] == 2), $"{pid:X4} verifies the active-stage change");
            Check(Reject(() => DpiProtocol.Apply(p.Dpi, link, switched, 1, max + 50, () => { })),
                $"{pid:X4} rejects an out-of-range edit");
        }

        byte[] capturedIdentity = Frame(0xA1, 0, 2, 6, 0, Firmware, 0, 0, 7, 2, 0, 0x66);
        byte[] capturedPower = Frame(0xA1, 0, 2, 2, 0, Battery, 0, 0x64);
        var medium = Find(Vid, 0x0067);
        Check(ConfirmsProfile(medium, capturedIdentity[1..]) &&
            DecodeBattery(medium, capturedPower) is { Level: 100, ChargingKnown: true, Charging: false },
            "public Medium receiver capture including the WebHID unprefixed form");
        Check(!ConfirmsProfile(Find(Vid, 0x0039), capturedIdentity) &&
            Find(Vid, 0xB009) == null && Find(Vid, 0x0065) == null && Find(0xFFFF, 0x0067) == null,
            "reject a different paired mouse, firmware update identities and shared-vendor devices");
        Check(DecodeBattery(medium, Frame(0xA1, 0, 2, 2, 0, Battery, 0, 0)) is { Level: -1 } &&
            DecodeBattery(Find(Vid, 0x0066), Frame(0xA1, 0, 2, 2, 0, Battery, 1, 0)) is { Level: 0, Charging: true } &&
            DecodeBattery(medium, Frame(0xA1, 0, 2, 2, 0, Battery, 2, 20)) is { Level: 20, ChargingKnown: false },
            "receiver zero, valid cable zero, and unknown charge codes");
        Check(DecodeBattery(medium, Frame(0xA0, 0, 2, 2, 0, Battery, 0, 77)) == null &&
            DecodeBattery(medium, Frame(0xA1, 0, 0, 2, 0, Battery, 0, 77)) == null &&
            DecodeBattery(medium, Frame(0xA1, 0, 2, 2, 0, Battery, 0, 101)) == null &&
            DecodeBattery(medium, capturedPower[..12]) == null, "reject asleep, receiver-side, overflow and short replies");

        var timeout = new Link(medium) { Silent = true };
        Check(Reject(() => ReadBattery(medium, timeout, null)) && timeout.Now <= ReplyBudgetMs && timeout.Commands.Count == 1,
            "missing firmware response times out before battery query");
        var wrong = new Link(medium) { MousePid = 0x0038 };
        Check(Reject(() => ReadBattery(medium, wrong, null)) && wrong.Commands.Count == 1, "wrong mouse stops before battery");
        var swap = new Link(medium) { ReplaceAfterBattery = true };
        Check(Reject(() => ReadBattery(medium, swap, null)) && swap.Commands.Count == 3, "identity change discards earlier battery");
        var stale = new Link(medium);
        var before = DpiProtocol.Read(medium.Dpi, stale);
        stale.MousePid = 0x0038;
        Check(Reject(() => DpiProtocol.Apply(medium.Dpi, stale, before, 0, 2450, () => { })) &&
            stale.Commands.All(r => r[6] >= 0x80), "wrong paired mouse never receives a DPI write");
        var ignored = new Link(medium) { IgnoreWrites = true };
        var beforeIgnored = DpiProtocol.Read(medium.Dpi, ignored);
        Check(Reject(() => DpiProtocol.Apply(medium.Dpi, ignored, beforeIgnored, 0, 2450, () => { })) &&
            ignored.Commands.Count(r => r[6] == 1) == 1, "failed read-back rejects an unconfirmed write without retrying");
        Check(!AllowsDpiFeature(medium, Request(1, 0x13, 2, 1, 1)) &&
            !AllowsDpiFeature(medium, Request(0, 0x05, 1, 2)), "DPI transport rejects unrelated configuration commands");

        CheckIsolation(Check);
        return count;
    }

    private static void CheckIsolation(Action<bool, string> check)
    {
        var profile = Find(Vid, 0x0067);
        InstanceScope.BeginScan();
        var channels = new List<HidDiscovery.VendorCollectionInfo>();
        var buckets = new Dictionary<string, HidDiscovery.Bucket>();
        foreach (string suffix in new[] { "one", "two" })
        {
            string path = $@"\\?\hid#vid_373e&pid_0067&mi_02&col02#{suffix}";
            string instance = InstanceScope.Register(path, [($@"USB\VID_373E&PID_0067\{suffix}", "usbccgp")]);
            channels.Add(new() { Vid = Vid, Pid = 0x0067, UsagePage = 0xFFFF, Feature = 65, Path = path,
                Product = "Vancer Akitsu Mouse" });
            buckets.Add(instance, new() { Vid = Vid, Pid = 0x0067, InstanceId = instance, Path = path, Product = "Vancer Akitsu Mouse" });
        }
        string first = buckets.Keys.First();
        check(SelectChannel(0x0067, first, channels) == channels[0] &&
            SelectChannel(0x0067, first, [channels[0], channels[0]]) == null &&
            SelectChannel(0x0067, first, [channels[1]]) == null, "same-model receivers are isolated");
        int calls = 0;
        ReferenceBatteryProtocol.Reading Query(ExtraDeviceRoutes.Route route, ushort vid, ushort pid, string name,
            IReadOnlyList<HidDiscovery.VendorCollectionInfo> selected, BatteryReplay.Trace evidence)
        {
            calls++;
            check(SelectChannel(pid, InstanceScope.Current, selected) != null, "normal discovery uses only this receiver");
            return InstanceScope.Current == first ? ReadBattery(profile, new Link(profile), evidence)
                : ReferenceBatteryProtocol.Reading.Failed("no online mouse");
        }
        HidDiscovery.QueryExtraDevices(buckets, channels, true, null, Query);
        check(calls == 0 && buckets.Values.All(b => b.ToDevice() == null), "safe mode never queries Akitsu");
        HidDiscovery.QueryExtraDevices(buckets, channels, false, null, Query);
        check(calls == 2 && buckets[first].ToDevice() is { Level: 84, Kind: DeviceKind.Mouse, PeripheralConfirmed: true,
            ConfirmedModel: "Arbiter Studio Akitsu Medium 3950" } && buckets.Values.Count(b => b.ToDevice() != null) == 1,
            "only confirmed mouse becomes a live MouseDock device");
        var dpi = new DpiService(() => false, () => null!);
        var device = new DeviceInfo { Id = first, Kind = DeviceKind.Mouse, Detail = "373E:0067", Name = "自定义名称",
            PeripheralConfirmed = true, ConfirmedModel = profile.Model };
        check(dpi.Supports(device), "normal DPI entry accepts a confirmed model with a custom display name");
        device.PeripheralConfirmed = false;
        check(!dpi.Supports(device), "normal DPI entry refuses the bare receiver");
        InstanceScope.BeginScan();
    }

    private static byte[] Frame(params byte[] payload)
    {
        var frame = new byte[ReportLength];
        payload.CopyTo(frame, 1);
        return frame;
    }

    private sealed class Link(Profile profile) : IDpiLink
    {
        internal readonly List<byte[]> Commands = [];
        internal ushort MousePid = profile.MousePid;
        internal bool Silent, ReplaceAfterBattery, IgnoreWrites;
        private byte[]? response;
        private byte stage = 1;
        private byte[] table = [1, 2, 0x09, 0x60, 0x09, 0x60, 0x03, 0x20, 0x03, 0x20];

        public long Now { get; private set; }
        public bool SetFeature(byte[] packet)
        {
            Commands.Add((byte[])packet.Clone());
            if (!packet.SequenceEqual(BatteryRequest()) && !AllowsDpiFeature(profile, packet))
                throw new InvalidOperationException("Unexpected Akitsu command");
            byte page = packet[5], command = packet[6];
            byte[] body;
            if ((page, command) == (1, 1))
            {
                if (!IgnoreWrites) table = packet.AsSpan(7, 2 + 4 * packet[8]).ToArray();
                body = [1, 0];
            }
            else if ((page, command) == (1, 2))
            {
                if (!IgnoreWrites) stage = packet[8];
                body = [1, stage];
            }
            else if ((page, command) == (0, Firmware))
                body = [0, 0, 7, 2, (byte)(MousePid >> 8), (byte)MousePid];
            else if ((page, command) == (0, Battery))
            {
                body = [0, 84];
                if (ReplaceAfterBattery) MousePid = 0x0038;
            }
            else if ((page, command) == (0, ActiveProfile)) body = [1];
            else if ((page, command) == (1, 0x82)) body = [1, stage];
            else body = table;

            response = Frame([0xA1, 0, 2, (byte)body.Length, page, command, .. body]);
            response[^1] = 0xEE;
            return true;
        }
        public byte[]? GetFeature(byte id, int length) => !Silent && id == 0 && length == ReportLength ? response : null;
        public void Delay(int ms) => Now += ms;
        public bool Write(byte[] request, int timeoutMs) => throw new InvalidOperationException("Unexpected Output call");
        public byte[]? Read(int timeoutMs) => throw new InvalidOperationException("Unexpected Input call");
    }
}
