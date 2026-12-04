using System.IO;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Services.Detection;
using static MouseDock.Services.Detection.CompxPairedMouseProtocol;

internal static class CompxPairedMouseRegression
{
    internal static int Run() => RunAtk() + RunMe5();

    private static byte[] Reply(byte command, byte length, params byte[] fields)
    {
        byte[] raw = CompxMouseBattery.CreateCommand(command);
        raw[5] = length;
        fields.CopyTo(raw, 6);
        raw[^1] = CompxMouseBattery.ChecksumFor(raw.AsSpan(0, ReportLength - 1));
        return raw;
    }

    private static int RunAtk()
    {
        int count = 0;
        void Check(bool test, string description)
        {
            if (!test) throw new InvalidOperationException("ATK 111A: " + description);
            count++;
        }
        ReferenceBatteryProtocol.Reading AtkBattery(byte[] raw) => DecodeBattery(Atk, raw);
        var discharge = Convert.FromHexString("0804000000021E000E78000000000000A3");
        var charging = Convert.FromHexString("08040000000232010F0E000000000000F7");
        Check(AtkBattery(discharge) is { Level: 30, ChargingKnown: true, Charging: false } &&
            AtkBattery(charging) is { Level: 50, ChargingKnown: true, Charging: true }, "Windows captures");
        Check(AtkBattery(Reply(BatteryCommand, 2, 0, 1))?.Level == 0 &&
            AtkBattery(Reply(BatteryCommand, 2, 100, 0))?.Level == 100, "0% and 100% are valid battery reports");
        Check(DecodeLink(Reply(LinkCommand, 1, 0)) == false && DecodeLink(Reply(LinkCommand, 1, 1)) == true &&
            DecodeLink(Reply(LinkCommand, 1, 2)) == null, "strict link state");
        Check(AtkBattery(CompxMouseBattery.CreateQuery()) == null && AtkBattery(discharge[..16]) == null &&
            DecodeLink(CompxMouseBattery.CreateCommand(LinkCommand)) == null, "echoes and shortened reports");
        foreach (var (index, value) in new (int, byte)[] { (2, 1), (3, 1), (4, 1), (5, 1), (5, 11), (6, 101), (7, 2) })
        {
            var invalid = (byte[])discharge.Clone();
            invalid[index] = value;
            invalid[^1] = CompxMouseBattery.ChecksumFor(invalid.AsSpan(0, ReportLength - 1));
            Check(AtkBattery(invalid) == null, $"unexpected envelope or data at byte {index}");
        }
        var corrupt = (byte[])discharge.Clone(); corrupt[^1] ^= 1;
        Check(AtkBattery(corrupt) == null, "checksum rejects corruption");
        Check(new byte[] { LinkCommand, BatteryCommand, IdentityCommand }.All(c => IsReadOnlyQuery(CompxMouseBattery.CreateCommand(c))) &&
            !IsReadOnlyQuery(CompxMouseBattery.CreateCommand(5)) && !IsReadOnlyQuery(charging), "native Output allows only the exact read commands");

        byte[] Identity(byte mid, byte radio = 0xAB) => Reply(IdentityCommand, 10, 2, mid, 0, 0, 0, 0, radio, 0xCD, 0xEF, 0x37);
        Check(DecodeIdentity(Atk, Identity(0x42))?.Model == "ATK U2 Ultra" && DecodeIdentity(Atk, Identity(0xFF)) == null,
            "official catalog resolves only recognized paired model identities");
        const ushort vid = 0x373B, pid = 0x111A;
        const string product = "Wireless mouse 8k dongle";
        Check(DeviceRoutes.IsKnown(vid, pid, product) && DeviceRoutes.Find(vid, pid, product) is { Kind: DeviceKind.Other, Reader: AtkReader } &&
            HidDiscovery.TryDeviceKind(vid, pid, 1, 2, out var kind, product) && kind == DeviceKind.Other,
            "HID mouse collection alone cannot publish the receiver as a mouse");
        Check(Find(vid, 0x111B) == null && Find(vid, 0x1278) == null, "no other PID is admitted");

        InstanceScope.BeginScan();
        HidDiscovery.VendorCollectionInfo Channel(string serial, string label = "mi_01&col03", ushort page = 0xFF02)
        {
            string path = $@"\\?\hid#vid_373b&pid_111a&{label}#{serial}";
            InstanceScope.Register(path, [($@"USB\VID_373B&PID_111A\{serial}", "USB")]);
            return new() { Path = path, Vid = vid, Pid = pid, Product = product, UsagePage = page, Usage = 2,
                Input = ReportLength, Output = ReportLength };
        }
        var channel = Channel("A"); var other = Channel("B");
        string instance = InstanceScope.ForPath(channel.Path, "");
        Check(SelectChannel(Atk, instance, [channel, other, Channel("A", "mi_01&col04", 0xFF04)]) == channel &&
            SelectChannel(Atk, instance, [other]) == null, "scope only the physical receiver and its FF02 channel");
        Check(SelectChannel(Atk, instance, [channel, Channel("A", "mi_01&col05")]) == null, "ambiguous matching collections refused");

        var trace = new BatteryReplay.Trace();
        var full = new Link(Reply(LinkCommand, 1, 1, 0xAC), Identity(0x42), charging, Identity(0x42), Reply(LinkCommand, 1, 1));
        var result = Read(Atk, new ExpansionWire(full, ReportLength, ReportLength), trace);
        byte[] commands = [LinkCommand, IdentityCommand, BatteryCommand, IdentityCommand, LinkCommand];
        Check(full.Commands.SequenceEqual(commands) && result is { Model: "ATK U2 Ultra", Level: 50, Charging: true },
            "same identified mouse before and after a live reading");
        var switched = new Link(Reply(LinkCommand, 1, 1), Identity(0x42), discharge, Identity(0x42, 0xAC));
        Check(Read(Atk, new ExpansionWire(switched, ReportLength, ReportLength), new()).Level == -1, "two units of the same model cannot share the transaction");
        var sleeping = new Link(Reply(LinkCommand, 1, 0), charging);
        Check(Read(Atk, new ExpansionWire(sleeping, ReportLength, ReportLength), new()).Level == -1 &&
            sleeping.Commands.SequenceEqual([LinkCommand]), "asleep receiver never queries the battery");
        var lost = new Link(Reply(LinkCommand, 1, 1), Identity(0x42), charging, Identity(0x42), Reply(LinkCommand, 1, 0));
        Check(Read(Atk, new ExpansionWire(lost, ReportLength, ReportLength), new()).Level == -1, "link lost during transaction");
        var unknown = new Link(Reply(LinkCommand, 1, 1), Identity(0xFF));
        bool rejected = false;
        try { Read(Atk, new ExpansionWire(unknown, ReportLength, ReportLength), new()); }
        catch (IOException) { rejected = true; }
        Check(rejected && unknown.Commands.SequenceEqual([LinkCommand, IdentityCommand]) && unknown.Now <= ReplyTimeoutMs + 2,
            "unrecognized model stops before a battery query");

        Dictionary<string, HidDiscovery.Bucket> Buckets() => new()
        {
            [instance] = new() { InstanceId = instance, Vid = vid, Pid = pid, Product = product, Path = channel.Path }
        };
        var buckets = Buckets();
        int calls = 0;
        var simulated = result;
        ReferenceBatteryProtocol.Reading Query(ExtraDeviceRoutes.Route route, ushort vendor, ushort receiver,
            string name, IReadOnlyList<HidDiscovery.VendorCollectionInfo> selected, BatteryReplay.Trace evidence)
        {
            calls++;
            Check(route.Reader == AtkReader && InstanceScope.Current == instance && selected.SequenceEqual([channel]),
                "discovery invokes the scoped reader");
            return simulated;
        }
        HidDiscovery.QueryExtraDevices(buckets, [channel, other], true, null, Query);
        Check(calls == 0 && buckets[instance].ToDevice() == null, "safe mode leaves only receiver diagnostics");
        HidDiscovery.QueryExtraDevices(buckets, [channel, other], false, null, Query);
        var devices = buckets.Values.Select(b => b.ToDevice()).Where(d => d != null).ToArray();
        Check(devices is [{ Name: "ATK U2 Ultra", ConfirmedModel: "ATK U2 Ultra", Kind: DeviceKind.Mouse,
            Level: 50, ReceiverDiscovered: true, PeripheralConfirmed: true }] &&
            devices[0].Id != instance && devices[0].PhysicalKey == devices[0].Id &&
            TryIdentifyChild(devices[0].Id, out string parent, out string model) && parent == instance && model == "ATK U2 Ultra",
            "only the paired mouse appears and the receiver is independently available for diagnostics");
        string firstId = devices[0].Id;
        var aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Check(BatteryReplay.Alias(aliases, firstId) == BatteryReplay.Alias(aliases, instance),
            "the display snapshot and collection diagnostics share one receiver alias");
        var paused = new DevicePreferences(new AppSettings { DisabledRecognitionDeviceIds = [firstId.ToLowerInvariant()] });
        buckets = Buckets();
        int beforePause = calls;
        HidDiscovery.QueryExtraDevices(buckets, [channel], false, paused, Query);
        var management = new AutoDetectSource().UpdateFromDetection(buckets.Values.Select(b => b.ToDevice()).OfType<DetectedDevice>().ToList()).Single();
        paused.Apply(management);
        Check(calls == beforePause && management.Name == "ATK U2 Ultra" && !management.RecognitionEnabled &&
            !management.Selected && !management.PeripheralConfirmed && management.Level == -1,
            "cancel recognition retains the previously identified mouse only for management without sending a query");
        paused.Enable(management);
        Check(paused.CanRead(management.Id), "management can re-enable the paired mouse");
        buckets = Buckets();
        simulated = result with { Identity = DecodeIdentity(Atk, Identity(0x42, 0xAD))!.Identity };
        HidDiscovery.QueryExtraDevices(buckets, [channel], false, null, Query);
        Check(buckets.Values.Select(b => b.ToDevice()).OfType<DetectedDevice>().Single().Id != firstId,
            "same receiver with a different paired radio unit gets a distinct device ID");
        buckets = Buckets();
        simulated = result with { Identity = null, Model = null };
        HidDiscovery.QueryExtraDevices(buckets, [channel], false, null, Query);
        Check(buckets.Values.All(b => b.ToDevice() == null), "valid power alone cannot create a mouse entry");

        var collection = new BatteryReplay.Collection("r1", 1, vid, pid, product, 0xFF02, 2, ReportLength, ReportLength,
            0, false, false, InterfaceLabel: "MI_01/COL_03", ReportIds: "IN[08] OUT[08] FEATURE[]");
        var queryRecord = new BatteryReplay.Query("r1", null, AtkReader, "Charging", null, 99, trace.Snapshot());
        Check(BatteryReplay.Replay(queryRecord, [collection]) is { Percent: 50, Charging: true,
            Model: "ATK U2 Ultra", ValueKind: "captured-redacted" }, "replays sanitized paired model, battery and link");
        Check(trace.Snapshot().Where(s => s.Stage == Atk.ResponseStage).All(s =>
            Convert.FromHexString(s.Hex!).AsSpan(8, 8).IndexOfAnyExcept((byte)0) < 0),
            "radio identifiers, voltage and other unused bytes are masked");
        for (int i = 0; i < queryRecord.Samples.Length; i++)
            Check(BatteryReplay.Replay(queryRecord with { Samples = queryRecord.Samples.Where((_, index) => index != i).ToArray() },
                [collection]).Percent == null, "complete linked and identified transaction required");
        Check(BatteryReplay.Replay(queryRecord, [collection with { Receiver = "r2" }]).Percent == null,
            "cannot borrow another receiver's capture");
        return count;
    }

    private static int RunMe5()
    {
        int count = 0;
        void Check(bool test, string description)
        {
            if (!test) throw new InvalidOperationException("ME5 Pro 8K: " + description);
            count++;
        }
        // Windows 实机的 03/04 帧。10 的完整应答是按公开 CID/MID 和报文布局构造的夹具。
        var online = Convert.FromHexString("0803000000010151484A00000000000065");
        var offline = Convert.FromHexString("0803000000010051484A00000000000066");
        var battery = Convert.FromHexString("0804000000021E000E8800000000000093");
        var next = Convert.FromHexString("0804000000021E000E8D0000000000008E");
        var identity = Reply(IdentityCommand, 10, 0x6B, 0x02, 0, 0, 0, 0, 0xA3, 0x4B, 0x58, 0x42);
        var anotherUnit = Reply(IdentityCommand, 10, 0x6B, 0x02, 0, 0, 0, 0, 0xB3, 0x4B, 0x58, 0x42);
        var anotherModel = Reply(IdentityCommand, 2, 0x02, 0x42);
        Check(DecodeLink(online) == true && DecodeLink(offline) == false, "captured online and offline frames");
        Check(DecodeBattery(Me5, battery) is { Level: 30, ChargingKnown: false } &&
            DecodeBattery(Me5, next) is { Level: 30, ChargingKnown: false }, "both captured percentages");
        Check(DecodeBattery(Me5, Reply(BatteryCommand, 2, 0, 1)) is { Level: 0, ChargingKnown: false } &&
            DecodeBattery(Me5, Reply(BatteryCommand, 2, 100, 1)) is { Level: 100, ChargingKnown: false } &&
            DecodeBattery(Me5, Reply(BatteryCommand, 2, 101, 0)) == null, "percentage boundaries and unknown charging");
        Check(DecodeIdentity(Me5, identity)?.Model == Me5Model && DecodeIdentity(Me5, anotherModel) == null &&
            DecodeIdentity(Atk, identity) == null, "independent allowlists reject the other receiver's paired model");
        Check(DecodeIdentity(Me5, identity[..16]) == null &&
            DecodeBattery(Me5, [.. battery[..16], (byte)(battery[16] ^ 1)]) == null, "length and checksum are required");

        ReferenceBatteryProtocol.Reading ReadMe5(Link link, BatteryReplay.Trace trace) =>
            Read(Me5, new ExpansionWire(link, ReportLength, ReportLength), trace);
        var trace = new BatteryReplay.Trace();
        var linked = new Link(online, identity, battery, identity, online);
        var result = ReadMe5(linked, trace);
        Check(result is { Level: 30, Model: Me5Model, ChargingKnown: false } &&
            linked.Commands.SequenceEqual([LinkCommand, IdentityCommand, BatteryCommand, IdentityCommand, LinkCommand]),
            "matching live identity gates the battery");
        Check(ReadMe5(new Link(offline), null!) is { Level: -1, Model: null } &&
            ReadMe5(new Link(online, identity, battery, identity, offline), null!) is { Level: -1, Model: null },
            "offline and lost link produce no reading");
        Check(ReadMe5(new Link(online, identity, battery, anotherUnit), null!) is { Level: -1, Model: null },
            "changed paired unit rejects the sample");
        var unknown = new Link(online, anotherModel);
        bool timedOut = false;
        try { ReadMe5(unknown, new()); }
        catch (IOException) { timedOut = true; }
        Check(timedOut && unknown.Commands.SequenceEqual([LinkCommand, IdentityCommand]) &&
            unknown.Now <= ReplyTimeoutMs + 2, "wrong model times out at identity before querying battery");

        const string product = "ME5 8k Receiver";
        Check(DeviceRoutes.Find(Me5.Vid, Me5.Pid, product)?.Reader == Me5.Reader &&
            HidDiscovery.TryDeviceKind(Me5.Vid, Me5.Pid, 1, 2, out var kind, product) && kind == DeviceKind.Other,
            "basic mouse collection describes the receiver only");
        Check(Find(0x3554, 0xF5B9) == null && Find(0x3554, 0xFB2D) == null,
            "ME5 1K receiver and cable have separate channels");
        InstanceScope.BeginScan();
        HidDiscovery.VendorCollectionInfo Channel(string serial, string label = "mi_01&col03", ushort page = 0xFF02)
        {
            string path = $@"\\?\hid#vid_3554&pid_f5bc&{label}#{serial}";
            InstanceScope.Register(path, [($@"USB\VID_3554&PID_F5BC\{serial}", "USB")]);
            return new() { Path = path, Vid = Me5.Vid, Pid = Me5.Pid, Product = product, UsagePage = page, Usage = 2,
                Input = ReportLength, Output = ReportLength };
        }
        var channel = Channel("A");
        var other = Channel("B");
        string instance = InstanceScope.ForPath(channel.Path, "");
        Check(SelectChannel(Me5, instance, [channel, other, Channel("A", "mi_01&col04", 0xFF06)]) == channel &&
            SelectChannel(Me5, instance, [other, Channel("A", "mi_02&col03")]) == null, "only this instance and MI_01 FF02");
        Check(SelectChannel(Me5, instance, [channel, Channel("A", "mi_01&col05")]) == null, "ambiguous collection rejected");
        var buckets = new Dictionary<string, HidDiscovery.Bucket>
        {
            [instance] = new() { Path = channel.Path, InstanceId = instance, Vid = Me5.Vid, Pid = Me5.Pid, Product = product }
        };
        int called = 0;
        ReferenceBatteryProtocol.Reading Query(ExtraDeviceRoutes.Route route, ushort vid, ushort pid, string name,
            IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels, BatteryReplay.Trace evidence)
        {
            called++;
            Check(route.Reader == Me5.Reader && InstanceScope.Current == instance && channels.SequenceEqual([channel]),
                "discovery invokes the selected receiver only");
            return result;
        }
        HidDiscovery.QueryExtraDevices(buckets, [channel, other], true, null, Query);
        Check(called == 0 && buckets[instance].ToDevice() == null, "safe mode keeps the receiver out of the device list");
        HidDiscovery.QueryExtraDevices(buckets, [channel, other], false, null, Query);
        var device = buckets.Values.Select(b => b.ToDevice()).OfType<DetectedDevice>().Single();
        Check(device is { Name: Me5Model, ConfirmedModel: Me5Model, Transport: "2.4G", ReceiverDiscovered: true,
            PeripheralConfirmed: true, Level: 30 } && device.Id != instance &&
            TryIdentifyChild(device.Id, out string parent, out string model) && parent == instance && model == Me5Model &&
            !Atk.TryIdentifyChild(device.Id, out _, out _), "mouse identity is separate from the receiver and ATK profiles");
        var aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Check(BatteryReplay.Alias(aliases, device.Id) == BatteryReplay.Alias(aliases, instance),
            "selected mouse diagnostics retain their physical receiver");

        var collection = new BatteryReplay.Collection("r1", 1, Me5.Vid, Me5.Pid, product, 0xFF02, 2, ReportLength,
            ReportLength, 0, false, false, InterfaceLabel: "MI_01/COL_03", ReportIds: "IN[08] OUT[08] FEATURE[]");
        var query = new BatteryReplay.Query("r1", null, Me5.Reader, "Online", null, 99, trace.Snapshot());
        Check(BatteryReplay.Replay(query, [collection]) is { Percent: 30, Charging: null, Model: Me5Model,
            ValueKind: "captured-redacted" }, "diagnostics replay captured level and leave charging unknown");
        Check(trace.Snapshot().Where(s => s.Stage == Me5.ResponseStage).All(s =>
            Convert.FromHexString(s.Hex!).AsSpan(8, 8).IndexOfAnyExcept((byte)0) < 0),
            "captures strip voltage and wireless identifiers");
        Check(BatteryReplay.Replay(query, [collection with { Vid = Atk.Vid, Pid = Atk.Pid }]).Percent == null &&
            BatteryReplay.Replay(query with { Protocol = AtkReader }, [collection]).Percent == null &&
            BatteryReplay.Replay(query with { Status = "Charging" }, [collection]).Percent == null,
            "rejects mismatched receivers and cannot create a verified charging reading");
        return count;
    }

    private sealed class Link(params byte[][] replies) : ReferenceBatteryProtocol.ILink
    {
        private readonly Queue<byte[]> pending = new(replies);
        private byte[]? reply;
        internal readonly List<byte> Commands = new();
        public long Now { get; private set; }
        public byte[]? Read(int timeoutMs)
        {
            if (reply is { } ready) { reply = null; return ready; }
            Now += timeoutMs;
            return null;
        }
        public bool Write(byte[] request, int timeoutMs)
        {
            if (!IsReadOnlyQuery(request)) throw new InvalidOperationException("Unexpected device write");
            Commands.Add(request[1]);
            pending.TryDequeue(out reply);
            return true;
        }
        public bool SetFeature(byte[] request) => throw new InvalidOperationException("Unexpected Feature write");
        public byte[]? GetFeature(byte reportId, int length) => throw new InvalidOperationException("Unexpected Feature read");
        public void Delay(int milliseconds) => Now += milliseconds;
    }
}
