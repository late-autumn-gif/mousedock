using System.Buffers.Binary;
using System.IO;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Services.Detection;
using static MouseDock.Services.Detection.ValkyrieMouseProtocol;

internal static class ValkyrieMouseRegression
{
    // Public VK M2 PRO v111 Windows capture, myfinder-device-battery #1440.
    private static readonly byte[] capturedIdentity = Convert.FromHexString("0350000B014701090000000003000000");
    private static readonly byte[] capturedBattery = Convert.FromHexString("0350000B0201E4210702307504A55A00");

    internal static int Run()
    {
        int checks = 0;
        void Check(bool ok, string message)
        {
            checks++;
            if (!ok) throw new Exception("Valkyrie legacy: " + message);
        }
        bool Reject(Action operation)
        {
            try { operation(); return false; }
            catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or
                IOException or ArgumentException or TimeoutException) { return true; }
        }

        (string Model, ushort Wired, ushort[] Wireless, ulong Uuid)[] cases =
        [
            ("VK M1 PRO", 0xA301, [0xA302], 0x090000000009),
            ("VK M2", 0xA304, [0xA305], 0x09000000000D),
            ("VK M2 PRO", 0xA307, [0xA308], 0x090000000003),
            ("VK M3", 0xA312, [0xA313], 0x09000000001E),
            ("VK M3 PRO", 0xA315, [0xA316], 0x090000000022),
            ("VK M5 PRO", 0xA324, [0xA325, 0xA327], 0x09000000005D)
        ];
        foreach (var row in cases)
        foreach (ushort pid in row.Wireless.Prepend(row.Wired))
        {
            bool wired = pid == row.Wired;
            var profile = Find(Vid, pid) ?? throw new Exception("Missing Valkyrie PID");
            Check(profile.Model == row.Model && profile.Uuid == row.Uuid && profile.Wired == wired,
                "exact stock model and transport");
            var route = ExtraDeviceRoutes.Primary(Vid, pid, "Gaming Mouse 8K");
            Check(route?.Reader == Reader && route.Transport == (wired ? "USB" : "2.4G") &&
                route.DiscoveredKind == (wired ? DeviceKind.Mouse : DeviceKind.Other), "wired mouse vs unverified receiver");
            var native = DpiProfiles.Native(Vid, pid)!;
            Check(native == profile.Dpi && native.WriteApproved && native.Model == row.Model, "exact DPI lookup");
            var simulated = new Link(profile);
            Check(ReadBattery(profile, simulated) is { Level: 100, Charging: true } && simulated.Sent.Count == (wired ? 1 : 3),
                "per-transport battery exchange");
            var state = DpiProtocol.Read(native, simulated);
            Check(state is { Active: 0, Writable: true } && state.Current.X == 400, "per-transport DPI read");
        }
        foreach (ushort pid in new ushort[] { 0xA306, 0xA314, 0xA263 })
            Check(Find(Vid, pid) == null && DpiProfiles.Native(Vid, pid) == null, "adjacent PID outside the route");
        Check(ValkyrieRongyuanProtocol.Find(Vid, 0xA329) != null && Find(Vid, 0xA329) == null && Find(0x372E, 0xA308) == null,
            "separate generation and wrong VID");
        Check(Convert.ToHexString(BatteryRequest()[..7]) == "03225000024F81" &&
            Convert.ToHexString(IdentityRequest()[..7]) == "03985000014700" &&
            Convert.ToHexString(PageRequest(0)[..7]) == "03E950000A4F40", "fixed official request headers");

        var m2 = Find(Vid, 0xA308)!;
        Check(IsIdentity(m2, capturedIdentity) && !IsIdentity(Find(Vid, 0xA305)!, capturedIdentity),
            "captured model UUID gates generic receivers");
        Check(DecodeBattery(capturedBattery) == 100 && DecodeBattery(capturedBattery.Concat(new byte[48]).ToArray()) == 100,
            "logical 16-byte response and 64-byte Windows buffer");
        foreach (string invalid in new[] { "", "030002000F", "035002000F", "0350000B02017F", "0350000A0201E4000000000000000000" })
            Check(DecodeBattery(Convert.FromHexString(invalid)) == null, "truncated, busy, idle and wrong payload length");
        foreach (byte value in new byte[] { 0, 1, 100, 101, 0x80, 0xE4, 0xE5 })
        {
            var sample = capturedBattery.ToArray();
            sample[6] = value;
            var pct = DecodeBattery(sample);
            Check(pct == (value == 0 || (value & 127) > 100 ? (int?)null : value & 127), "percent boundary");
        }
        var capture = new BatteryReplay.Trace();
        Check(ReadBattery(m2, new Link(m2), capture) is { Level: 100, Charging: true, ChargingKnown: true, Model: "VK M2 PRO" },
            "public charging frame");
        var discharge = new Link(m2); discharge.Battery[6] = 0x64;
        Check(ReadBattery(m2, discharge) is { Level: 100, Charging: false, ChargingKnown: true }, "public discharging frame");
        var m1 = Find(Vid, 0xA302)!;
        var m1Link = new Link(m1);
        m1Link.Battery[6] = 0xB9;
        Check(ReadBattery(m1, m1Link) is { Level: 57, Charging: true, ChargingKnown: true, Model: "VK M1 PRO" },
            "charge bit does not obscure a non-full charging percentage");
        var m1Trace = new BatteryReplay.Trace();
        m1Link.Battery[6] = 57;
        var m1Reading = ReadBattery(m1, m1Link, m1Trace);
        var scan = new BatteryReplay.Scan();
        const string m1Path = @"\\?\hid#vid_374a&pid_a302&mi_02#fixture";
        scan.AddCollection("m1", m1Path, Vid, m1.Pid, m1.Model, 0xFF00, 1, 0, 0, 64,
            false, reportIds: "IN[] OUT[] FEATURE[03]");
        scan.AddQuery("m1", m1Path, Reader, m1Reading.Status.ToString(), m1Reading.Model, m1Reading.Level, m1Trace);
        scan.Detected.Add(new() { Id = "m1", Name = m1.Model, ConfirmedModel = m1.Model, Transport = "2.4G", Level = 57 });
        Check(scan.Finish(null).Observations.Single() is { Percent: 57, Charging: false },
            "diagnostic snapshot distinguishes verified not-charging from an unknown charging state");
        var wrong = new Link(m2); wrong.Identity[12] = 0x0D;
        Check(Reject(() => ReadBattery(m2, wrong)) && wrong.Sent.Count == 1, "wrong model receives no battery query");
        var offline = new Link(m2) { DropAfterBattery = true };
        Check(Reject(() => ReadBattery(m2, offline)) && offline.Sent.Count == 3, "loss of link invalidates fresh battery");
        var silent = new Link(m2) { Silent = true };
        Check(Reject(() => ReadBattery(m2, silent)) && silent.GetCalls == 3 && silent.Now <= ReplyBudgetMs, "bounded timeout");
        var noBattery = new Link(m2); noBattery.Battery[6] = 0;
        var noPowerTrace = new BatteryReplay.Trace();
        var identityOnly = ReadBattery(m2, noBattery, noPowerTrace);
        Check(identityOnly is { Level: -1, ChargingKnown: false, MouseTypeConfirmed: true, Model: "VK M2 PRO" },
            "online exact identity survives an unavailable battery value");
        var retry = new Link(m2) { StaleFirstReply = true };
        Check(ReadBattery(m2, retry).Level == 100 && retry.Sent.Count == 3 && retry.GetCalls == 6, "stale unrelated replies are polled past without resending");

        var catalog = new BatteryReplay.Collection("r1", 1, Vid, m2.Pid, "Gaming Mouse 8K", 0xFF00, 1,
            0, 0, FeatureLength, false, true, ReportIds: "IN[] OUT[] FEATURE[03]");
        var query = new BatteryReplay.Query("r1", null, Reader, "Charging", m2.Model, 25, capture.Snapshot());
        Check(BatteryReplay.Replay(query, [catalog]) is { Percent: 100, Charging: true, Model: "VK M2 PRO" },
            "replay uses captured percent and charge independently of cached percent");
        Check(BatteryReplay.Replay(query with { Status = "Online", Samples = noPowerTrace.Snapshot() }, [catalog]) is
            { Percent: null, Charging: null, Status: "battery-unavailable" }, "identity-only replay preserves unknown battery");
        Check(query.Samples.Single(s => s.Stage == BatteryStage).Hex == "0350000B0201E4000000000000000000",
            "replay redacts unused payload");
        Check(BatteryReplay.Replay(query, [catalog with { Receiver = "r2" }]).Percent == null &&
            BatteryReplay.Replay(query, [catalog, catalog with { Interface = 2 }]).Percent == null &&
            BatteryReplay.Replay(query, [catalog with { ReportIds = "IN[] OUT[] FEATURE[04]" }]).Percent == null &&
            BatteryReplay.Replay(query with { Status = "Online" }, [catalog]).Percent == null &&
            BatteryReplay.Replay(query with { Model = "VK M2" }, [catalog]).Percent == null &&
            BatteryReplay.Replay(query with { Samples = query.Samples[..^1] }, [catalog]).Percent == null, "incomplete or mismatched replay evidence rejected");

        InstanceScope.BeginScan();
        const string path = @"\\?\hid#vid_374a&pid_a308&mi_02&col01#first";
        const string other = @"\\?\hid#vid_374a&pid_a308&mi_02&col01#second";
        var instance = InstanceScope.Register(path, [(@"USB\VID_374A&PID_A308\first", "")]);
        InstanceScope.Register(other, [(@"USB\VID_374A&PID_A308\second", "")]);
        HidDiscovery.VendorCollectionInfo Channel(string key) => new()
            { Path = key, Product = "Gaming Mouse 8K", Vid = Vid, Pid = m2.Pid, UsagePage = 0xFF00, Usage = 1, Feature = FeatureLength };
        var bucket = new HidDiscovery.Bucket { InstanceId = instance, Path = path, Vid = Vid, Pid = m2.Pid,
            Product = "Gaming Mouse 8K", Kind = DeviceKind.Other };
        var buckets = new Dictionary<string, HidDiscovery.Bucket> { [instance] = bucket };
        int calls = 0;
        ReferenceBatteryProtocol.Reading Simulate(ExtraDeviceRoutes.Route route, ushort vid, ushort pid, string product,
            IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels, BatteryReplay.Trace trace)
        {
            Check(route.Reader == Reader && channels.Single().Path == path && InstanceScope.Current == instance,
                "normal discovery isolates same-PID receivers");
            return ++calls switch
            {
                1 => ReferenceBatteryProtocol.Reading.Failed("offline"),
                2 => identityOnly,
                _ => ReadBattery(m2, new Link(m2), trace)
            };
        }
        HidDiscovery.QueryExtraDevices(buckets, [Channel(path), Channel(other)], true, null, Simulate);
        Check(calls == 0 && bucket.ToDevice() == null, "safe mode issues no commands and hides bare receiver");
        HidDiscovery.QueryExtraDevices(buckets, [Channel(path), Channel(other)], false, null, Simulate);
        Check(calls == 1 && bucket.ToDevice() == null, "bare receiver is never rendered as a mouse");
        HidDiscovery.QueryExtraDevices(buckets, [Channel(path), Channel(other)], false, null, Simulate);
        Check(calls == 2 && bucket.ToDevice() is { Name: "VK M2 PRO", Level: -1, PeripheralConfirmed: true },
            "identity-only online mouse appears with unknown battery");
        HidDiscovery.QueryExtraDevices(buckets, [Channel(path), Channel(other)], false, null, Simulate);
        Check(calls == 3 && bucket.ToDevice() is { Name: "VK M2 PRO", ConfirmedModel: "VK M2 PRO",
            Kind: DeviceKind.Mouse, Level: 100, Charging: true, PeripheralConfirmed: true }, "confirmed model and charging reach the panel");

        var service = new DpiService(() => false, () => new DevicePreferences(new AppSettings()));
        var device = new DeviceInfo { Detail = "374A:A308", Id = instance, Kind = DeviceKind.Mouse, Name = m2.Model };
        Check(!service.Supports(device), "a user-provided name cannot enable writes");
        device.PeripheralConfirmed = true;
        device.ConfirmedModel = "VK M2";
        Check(!service.Supports(device), "another model cannot enable writes");
        device.ConfirmedModel = m2.Model;
        Check(service.Supports(device), "exact live model enables the existing DPI window");
        device.IsStale = true;
        Check(!service.Supports(device), "stale detection does not enable DPI");

        var signature = new DpiSignature(0xFF00, 1, 0, 0, FeatureLength, new HashSet<byte>(), new HashSet<byte>(),
            new HashSet<byte> { 3 }, new Dictionary<byte, int>());
        var control = new DpiChannel(instance, path, Vid, m2.Pid, 2, signature);
        Check(DpiConnection.Resolve(instance, Vid, m2.Pid, [control, control with { InstanceId = "foreign", Path = other }])
            is { Output: null, Feature: var feature } && feature == control, "unique same-instance Feature-only connection");
        Check(Reject(() => DpiConnection.Resolve(instance, Vid, m2.Pid, [control, control with { Path = other }])) &&
            Reject(() => DpiConnection.Resolve(instance, Vid, m2.Pid, [control with { Signature = signature with { FeatureIds = new HashSet<byte> { 3, 4 } } }])),
            "ambiguous collection or descriptor forbids native settings");

        var wiredDevice = new DeviceInfo { Detail = "374A:A307", Id = instance, Kind = DeviceKind.Mouse, Name = "VK M2 PRO" };
        Check(service.Supports(wiredDevice), "wired DPI can run with unknown battery, using the bound USB collection");

        var link = new Link(m2);
        var dp = m2.Dpi;
        DpiSnapshot Read() => DpiProtocol.Read(dp, link);
        DpiSnapshot Save(DpiSnapshot before, int stage, int? dpi) => DpiProtocol.Apply(dp, link, before, stage, dpi, () => { });
        var dpiState = Read();
        Check(dpiState.Stages.Select(s => s.X).SequenceEqual([400, 800, 3200]) && dpiState.Maximum == 42000,
            "config pages decode mode, active index and values");
        dpiState = Save(dpiState, 1, 1600);
        Check(dpiState is { Active: 1, Current.X: 1600 } &&
            Convert.ToHexString(link.Edits.Single()[..13]) == "03215006503A00231F00445566" &&
            dpiState.Stages.Select(s => s.X).SequenceEqual([400, 1600, 3200]), "one exact write edits and activates the selected slot, preserving RGB");
        Check(Save(dpiState, 2, null) is { Active: 2, Current.X: 3200 } && link.Edits.Count == 2, "switch preserves DPI");
        foreach (int value in new[] { 50, 26000, 30000, 30050, 42000 })
            Check(Save(Read(), 0, value).Current.X == value, "DPI write and full readback " + value);
        int edits = link.Edits.Count;
        Check(Save(Read(), 0, 42000).Current.X == 42000 && link.Edits.Count == edits, "identical config skips mutation");
        foreach (int value in new[] { 0, 51, 30001, 42050 })
            Check(Reject(() => Save(Read(), 0, value)) && link.Edits.Count == edits, "invalid DPI rejected before writes");

        dpiState = Read();
        link.Data[30] ^= 1;
        Check(Reject(() => Save(dpiState, 0, 800)) && link.Edits.Count == edits, "concurrent RGB edit prevents stale DPI write");
        link.IgnoreEdit = true;
        Check(Reject(() => Save(Read(), 0, 800)) && link.Edits.Count == edits + 1, "unconfirmed write does not retry");
        link.BadPage = 1;
        Check(Reject(() => Read()) && link.Edits.Count == edits + 1, "mismatched page echo rejects settings");
        link = new Link(m2);
        link.Data[2] = 0x88;
        Check(Read() is { Active: 7, Stages.Count: 8 }, "all eight official slots are decoded");
        link.Data[2] = 0x93;
        Check(Reject(() => Read()), "invalid active index");
        link.Data[2] = 0x13;
        BinaryPrimitives.WriteUInt16LittleEndian(link.Data.AsSpan(11), 600);
        Check(Reject(() => Read()), "ambiguous high sensor code rejected");
        link = new Link(m2); link.Data[0] = 1;
        Check(Read().Maximum == 26000 && Reject(() => Save(Read(), 0, 30000)), "sensor state limits the DPI range");
        var unauthorized = BatteryRequest();
        Check(!ValkyrieMouseDpi.AllowedFeature(unauthorized) && !ValkyrieMouseDpi.AllowedFeature(PageRequest(6)),
            "native DPI transport rejects battery and unlisted commands");
        unauthorized = ValkyrieMouseDpi.BuildWrite(Read());
        unauthorized[13] = 1; Sign(unauthorized);
        Check(!ValkyrieMouseDpi.AllowedFeature(unauthorized), "native DPI transport rejects unapproved data");

        return checks;
    }

    private sealed class Link : IDpiLink
    {
        internal readonly byte[] Data = new byte[60];
        internal readonly byte[] Battery = capturedBattery.ToArray(), Identity = capturedIdentity.ToArray();
        internal readonly List<byte[]> Sent = [], Edits = [];
        internal bool DropAfterBattery, Silent, StaleFirstReply, IgnoreEdit;
        internal int BadPage = -1, GetCalls;
        private int reads;
        public long Now { get; private set; }

        internal Link(Profile profile)
        {
            for (int i = 0; i < 6; i++) Identity[12 - i] = (byte)(profile.Uuid >> (8 * i));
            Data[0] = 2; Data[2] = 0x13;
            Data[11] = 7; Data[13] = 15; Data[15] = 63;
            new byte[] { 0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88, 0x99 }.CopyTo(Data, 27);
        }

        public byte[]? Read(int timeoutMs) => throw new InvalidOperationException("Unexpected Input");
        public bool Write(byte[] request, int timeoutMs) => throw new InvalidOperationException("Unexpected Output");

        public bool SetFeature(byte[] request)
        {
            reads = 0;
            Sent.Add(request.ToArray());
            if (request[5] != 0x3A) return true;
            Edits.Add(request.ToArray());
            if (!IgnoreEdit)
            {
                int index = (request[7] >> 4) - 1;
                Data[2] = request[7];
                request.AsSpan(8, 2).CopyTo(Data.AsSpan(11 + index * 2));
                request.AsSpan(10, 3).CopyTo(Data.AsSpan(27 + index * 3));
            }
            return true;
        }

        public byte[]? GetFeature(byte reportId, int length)
        {
            if (reportId != 3 || length != 64) throw new InvalidOperationException("Unexpected Feature");
            GetCalls++;
            if (Silent) return null;
            byte[] command = Sent[^1];
            if (StaleFirstReply && reads++ == 0) return [0x03, 0, 2, 0, 0x0F];
            if (command[5] == 0x47)
            {
                if (!DropAfterBattery || !Sent.Any(p => p[4] == 2)) return Identity.ToArray();
                var offline = Identity.ToArray(); offline[6] = 0; return offline;
            }
            if (command[4] == 2) return Battery.ToArray();
            int page = command[6] - 0x40;
            var response = new byte[16] { 3, 0x50, 0, 0x0B, command[4], command[6], 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
            if (page == BadPage) response[5]++;
            Data.AsSpan(page * 10, 10).CopyTo(response.AsSpan(6));
            return response;
        }

        public void Delay(int milliseconds) => Now += milliseconds;
    }
}
