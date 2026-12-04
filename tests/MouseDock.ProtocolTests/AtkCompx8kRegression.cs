using System.IO;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Services.Detection;
using static MouseDock.Services.Detection.AtkCompx8kProtocol;

internal static class AtkCompx8kRegression
{
    internal static int Run()
    {
        int count = 0;
        void Check(bool test, string description)
        {
            if (!test) throw new InvalidOperationException("ATK 111A: " + description);
            count++;
        }
        byte[] Reply(byte command, byte length, params byte[] fields)
        {
            byte[] raw = CompxMouseBattery.CreateCommand(command);
            raw[5] = length;
            fields.CopyTo(raw, 6);
            raw[^1] = CompxMouseBattery.ChecksumFor(raw.AsSpan(0, ReportLength - 1));
            return raw;
        }
        var discharge = Convert.FromHexString("0804000000021E000E78000000000000A3");
        var charging = Convert.FromHexString("08040000000232010F0E000000000000F7");
        Check(DecodeBattery(discharge) is { Level: 30, ChargingKnown: true, Charging: false } &&
            DecodeBattery(charging) is { Level: 50, ChargingKnown: true, Charging: true }, "Windows captures");
        Check(DecodeBattery(Reply(BatteryCommand, 2, 0, 1))?.Level == 0 &&
            DecodeBattery(Reply(BatteryCommand, 2, 100, 0))?.Level == 100, "0% and 100% are valid battery reports");
        Check(DecodeLink(Reply(LinkCommand, 1, 0)) == false && DecodeLink(Reply(LinkCommand, 1, 1)) == true &&
            DecodeLink(Reply(LinkCommand, 1, 2)) == null, "strict link state");
        Check(DecodeBattery(CompxMouseBattery.CreateQuery()) == null && DecodeBattery(discharge[..16]) == null &&
            DecodeLink(CompxMouseBattery.CreateCommand(LinkCommand)) == null, "echoes and shortened reports");
        foreach (var (index, value) in new (int, byte)[] { (2, 1), (3, 1), (4, 1), (5, 1), (5, 11), (6, 101), (7, 2) })
        {
            var invalid = (byte[])discharge.Clone();
            invalid[index] = value;
            invalid[^1] = CompxMouseBattery.ChecksumFor(invalid.AsSpan(0, ReportLength - 1));
            Check(DecodeBattery(invalid) == null, $"unexpected envelope or data at byte {index}");
        }
        var corrupt = (byte[])discharge.Clone(); corrupt[^1] ^= 1;
        Check(DecodeBattery(corrupt) == null, "checksum rejects corruption");
        Check(new byte[] { LinkCommand, BatteryCommand, IdentityCommand }.All(c => IsReadOnlyQuery(CompxMouseBattery.CreateCommand(c))) &&
            !IsReadOnlyQuery(CompxMouseBattery.CreateCommand(5)) && !IsReadOnlyQuery(charging), "native Output allows only the exact read commands");

        byte[] Identity(byte mid, byte radio = 0xAB) => Reply(IdentityCommand, 10, 2, mid, 0, 0, 0, 0, radio, 0xCD, 0xEF, 0x37);
        Check(DecodeIdentity(Identity(0x42))?.Model == "ATK U2 Ultra" && DecodeIdentity(Identity(0xFF)) == null,
            "official catalog resolves only recognized paired model identities");
        const ushort vid = 0x373B, pid = 0x111A;
        const string product = "Wireless mouse 8k dongle";
        Check(DeviceRoutes.IsKnown(vid, pid, product) && DeviceRoutes.Find(vid, pid, product) is { Kind: DeviceKind.Other, Reader: Reader } &&
            HidDiscovery.TryDeviceKind(vid, pid, 1, 2, out var kind, product) && kind == DeviceKind.Other,
            "HID mouse collection alone cannot publish the receiver as a mouse");
        Check(!IsCandidate(vid, 0x111B) && !IsCandidate(vid, 0x1278), "no other PID is admitted");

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
        Check(SelectChannel(instance, [channel, other, Channel("A", "mi_01&col04", 0xFF04)]) == channel &&
            SelectChannel(instance, [other]) == null, "scope only the physical receiver and its FF02 channel");
        Check(SelectChannel(instance, [channel, Channel("A", "mi_01&col05")]) == null, "ambiguous matching collections refused");

        var trace = new BatteryReplay.Trace();
        var full = new Link(Reply(LinkCommand, 1, 1, 0xAC), Identity(0x42), charging, Identity(0x42), Reply(LinkCommand, 1, 1));
        var result = Read(new ExpansionWire(full, ReportLength, ReportLength), trace);
        byte[] commands = [LinkCommand, IdentityCommand, BatteryCommand, IdentityCommand, LinkCommand];
        Check(full.Commands.SequenceEqual(commands) && result is { Model: "ATK U2 Ultra", Level: 50, Charging: true },
            "same identified mouse before and after a live reading");
        var switched = new Link(Reply(LinkCommand, 1, 1), Identity(0x42), discharge, Identity(0x42, 0xAC));
        Check(Read(new ExpansionWire(switched, ReportLength, ReportLength), new()).Level == -1, "two units of the same model cannot share the transaction");
        var sleeping = new Link(Reply(LinkCommand, 1, 0), charging);
        Check(Read(new ExpansionWire(sleeping, ReportLength, ReportLength), new()).Level == -1 &&
            sleeping.Commands.SequenceEqual([LinkCommand]), "asleep receiver never queries the battery");
        var lost = new Link(Reply(LinkCommand, 1, 1), Identity(0x42), charging, Identity(0x42), Reply(LinkCommand, 1, 0));
        Check(Read(new ExpansionWire(lost, ReportLength, ReportLength), new()).Level == -1, "link lost during transaction");
        var unknown = new Link(Reply(LinkCommand, 1, 1), Identity(0xFF));
        bool rejected = false;
        try { Read(new ExpansionWire(unknown, ReportLength, ReportLength), new()); }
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
            Check(route.Reader == Reader && InstanceScope.Current == instance && selected.SequenceEqual([channel]),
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
        simulated = result with { Identity = DecodeIdentity(Identity(0x42, 0xAD))!.Identity };
        HidDiscovery.QueryExtraDevices(buckets, [channel], false, null, Query);
        Check(buckets.Values.Select(b => b.ToDevice()).OfType<DetectedDevice>().Single().Id != firstId,
            "same receiver with a different paired radio unit gets a distinct device ID");
        buckets = Buckets();
        simulated = result with { Identity = null, Model = null };
        HidDiscovery.QueryExtraDevices(buckets, [channel], false, null, Query);
        Check(buckets.Values.All(b => b.ToDevice() == null), "valid power alone cannot create a mouse entry");

        var collection = new BatteryReplay.Collection("r1", 1, vid, pid, product, 0xFF02, 2, ReportLength, ReportLength,
            0, false, false, InterfaceLabel: "MI_01/COL_03", ReportIds: "IN[08] OUT[08] FEATURE[]");
        var queryRecord = new BatteryReplay.Query("r1", null, Reader, "Charging", null, 99, trace.Snapshot());
        Check(BatteryReplay.Replay(queryRecord, [collection]) is { Percent: 50, Charging: true,
            Model: "ATK U2 Ultra", ValueKind: "captured-redacted" }, "replays sanitized paired model, battery and link");
        Check(trace.Snapshot().Where(s => s.Stage == ResponseStage).All(s =>
            Convert.FromHexString(s.Hex!).AsSpan(8, 8).IndexOfAnyExcept((byte)0) < 0),
            "radio identifiers, voltage and other unused bytes are masked");
        for (int i = 0; i < queryRecord.Samples.Length; i++)
            Check(BatteryReplay.Replay(queryRecord with { Samples = queryRecord.Samples.Where((_, index) => index != i).ToArray() },
                [collection]).Percent == null, "complete linked and identified transaction required");
        Check(BatteryReplay.Replay(queryRecord, [collection with { Receiver = "r2" }]).Percent == null,
            "cannot borrow another receiver's capture");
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
