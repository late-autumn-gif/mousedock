using System.Buffers.Binary;
using System.IO;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Services.Detection;
using static MouseDock.Services.Detection.ValkyrieRongyuanProtocol;

internal static class ValkyrieRongyuanRegression
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool valid, string message)
        {
            checks++;
            if (!valid) throw new InvalidOperationException("VK HUB: " + message);
        }
        static bool Refuses(Action operation)
        {
            try { operation(); return false; }
            catch (Exception ex) when (ex is InvalidDataException or IOException or InvalidOperationException
                or ArgumentException or TimeoutException) { return true; }
        }

        const ushort vid = 0x374A;
        (string Name, ushort Wired, ushort Receiver, uint MouseId, int Maximum)[] models =
        [
            ("VK M5 Lite",  0xA318, 0xA319, 3090, 24000),
            ("VK M5",       0xA321, 0xA322, 2914, 26000),
            ("VK M5 PRO",   0xA328, 0xA329, 3395, 42000),
            ("VK M5 EVO",   0xA333, 0xA334, 3855, 42000),
            ("VK M5 Super", 0xA336, 0xA337, 3857, 42000),
            ("VK M5 MAX",   0xA339, 0xA340, 4099, 65000),
            ("VK M4",       0xA345, 0xA346, 4155, 42000),
            ("VK M5 Ultra", 0xA351, 0xA352, 4118, 65000),
            ("VK M7 PRO",   0xA354, 0xA355, 3941, 65000)
        ];
        foreach (var model in models)
        foreach (ushort pid in new[] { model.Wired, model.Receiver })
        {
            bool wired = pid == model.Wired;
            var device = Find(vid, pid) ?? throw new InvalidOperationException($"Missing VK HUB route {pid:X4}");
            var route = ExtraDeviceRoutes.Primary(vid, pid, "Gaming Mouse 8K");
            Check(device.Wired == wired && device.Model.Name == model.Name && device.Model.Accepts(model.MouseId) &&
                route?.Reader == Reader && route.MouseIdentityName == model.Name &&
                route.DiscoveredKind == (wired ? DeviceKind.Mouse : DeviceKind.Other), "official product, receiver role and active model");
            var link = new Link(device);
            var first = ReadBattery(device, link);
            Check(first.Model == model.Name && first.MouseTypeConfirmed && first.Level == (wired ? -1 : 67) &&
                !first.ChargingKnown, "unknown charge status and no synthetic USB 100%");
            var dpiProfile = DpiProfiles.Native(vid, pid) ?? throw new InvalidOperationException("Missing DPI route");
            var state = DpiProtocol.Read(dpiProfile, link);
            Check(state is { Active: 0, Current.X: 800, Current.Y: 850, Stages.Count: 3 } &&
                state.Model == model.Name && state.Maximum == model.Maximum, "hardware data is not replaced by default DPI");
            var saved = DpiProtocol.Apply(dpiProfile, link, state, 1, model.Maximum, () => { });
            Check(saved.Active == 0 && saved.Stages[1] == new DpiStage(model.Maximum, model.Maximum) &&
                link.Writes.Count == 1, "editing preserves the active index and confirms the written slot");
        }

        var wiredProfile = Find(vid, 0xA321)!;
        var radio = Find(vid, 0xA322)!;
        foreach (ushort pid in new ushort[] { 0xA320, 0xA323, 0xA330, 0xA338, 0xA343, 0xA350, 0xA356 })
            Check(Find(vid, pid) == null && DpiProfiles.Native(vid, pid) == null, "Bluetooth and uncertified USB IDs stay outside the route");
        Check(Find(0x3151, 0xA322) == null && Find(vid, 0xA329)!.Model.Accepts(3572) &&
            !Find(vid, 0xA329)!.Model.Accepts(3396), "live mouse ID accepts both documented PRO revisions, excludes its dock ID");
        Check(Convert.ToHexString(Frame(IdentityCommand)[..9]) == "008F00000000000070" &&
            Convert.ToHexString(Frame(ReadDpiCommand, 3)[..9]) == "00900300000000006C" &&
            Convert.ToHexString(Frame(SelectCommand, 5)[..9]) == "00F605000000000000", "numbered body and Windows report zero have distinct offsets");
        foreach (byte command in new byte[] { 0x00, 0x0E, 0x8A, 0xF1, 0xF8, 0xFE })
            Check(!AllowedFeature(radio, Frame(command)), "unverified native command prohibited");
        Check(!AllowedFeature(wiredProfile, Frame(StatusCommand)) && !AllowedFeature(radio, Frame(SelectCommand, 10)) &&
            !AllowedFeature(radio, Frame(ReadDpiCommand, 8)), "wrong scope or argument prohibited");

        var captureLink = new Link(radio);
        var trace = new BatteryReplay.Trace();
        Check(ReadBattery(radio, captureLink, trace).Level == 67 &&
            captureLink.Frames.Select(f => f[1]).SequenceEqual(new byte[]
                { 0xF7, 0xF6, 0x8F, 0xF7, 0xFC, 0xF7, 0xF7, 0xF6, 0x8F, 0xF7, 0xFC }),
            "radio uses the documented ready/select/query/response sequence twice around the status");
        var collection = new BatteryReplay.Collection("r1", 1, vid, 0xA322, "Gaming Mouse 8K",
            0xFFFF, 2, 0, 0, 65, false, true, InterfaceLabel: "MI_02/COL_01", ReportIds: "IN[] OUT[] FEATURE[00]");
        var source = new BatteryReplay.Query("r1", null, Reader, "Online", "VK M5", 90, trace.Snapshot());
        Check(BatteryReplay.Replay(source, [collection]) is { Percent: 67, Charging: null, Model: "VK M5" },
            "replay derives the percentage from F7 and preserves unknown charging");
        Check(BatteryReplay.Replay(source, [collection with { Receiver = "r2" }]).Percent == null &&
            BatteryReplay.Replay(source, [collection with { InterfaceLabel = "MI_03" }]).Percent == null &&
            BatteryReplay.Replay(source with { Samples = source.Samples[..^1] }, [collection]).Percent == null,
            "replay rejects unrelated collections and missing final identity");
        Check(captureLink.Frames.All(f => f[1] != WriteDpiCommand), "battery read sends no DPI mutations");
        foreach (byte power in new byte[] { 0, 100, 101, 0xC3, 0xFF })
        {
            var link = new Link(radio) { Percent = power };
            Check(ReadBattery(radio, link) is { ChargingKnown: false } b && b.Level == (power <= 100 ? power : -1),
                "boundary percentages leave unsupported charge bits unknown");
        }
        var offline = new Link(radio) { Offline = true };
        Check(Refuses(() => ReadBattery(radio, offline)) && offline.Frames.Count == 1, "bare receiver cannot identify a mouse");
        var rfBoot = new Link(radio) { RfBoot = true };
        Check(Refuses(() => ReadBattery(radio, rfBoot)) && rfBoot.Frames.Count == 1, "RF update channel rejected");
        var foreign = new Link(radio) { Id = 3090 };
        Check(Refuses(() => ReadBattery(radio, foreign)) && foreign.Frames.Count == 5, "wrong paired mouse cannot provide battery");
        var changed = new Link(Find(vid, 0xA329)!) { SecondIdentity = 3572 };
        Check(Refuses(() => ReadBattery(changed.Device, changed)), "same model name cannot mask changing live identity");
        var busy = new Link(radio) { Busy = true };
        Check(Refuses(() => ReadBattery(radio, busy)) && busy.Now <= 500 && busy.Frames.All(f => f[1] == StatusCommand),
            "busy status times out without configuration commands");

        var standard = new HidDiscovery.Bucket { InstanceId = "first-usb", Vid = vid, Pid = 0xA321,
            ExtraRoute = ExtraDeviceRoutes.Primary(vid, 0xA321, ""), Kind = DeviceKind.Mouse, Product = "VK M5" };
        InstanceScope.BeginScan();
        const string usbPath = @"\\?\hid#vid_374a&pid_a321&mi_00#device";
        standard.InstanceId = InstanceScope.Register(usbPath, [(@"USB\VID_374A&PID_A321\device", "")]);
        var field = new HidDiscovery.StandardBatteryField(0, 0, 2, 8, 0, 100);
        var standardChannel = new HidDiscovery.StandardBatteryChannel(usbPath, vid, 0xA321, 0, 1, 2, field);
        int standardReads = 0;
        HidDiscovery.StandardPower StandardRead(HidDiscovery.StandardBatteryChannel _) { standardReads++; return 48; }
        HidDiscovery.QueryStandardBattery(standard, [standardChannel], false, null, StandardRead);
        Check(standardReads == 0, "unconfirmed wired device cannot use the extra standard fallback");
        standard.ExtraModel = "VK M5";
        HidDiscovery.QueryStandardBattery(standard, [standardChannel], true, null, StandardRead);
        Check(standardReads == 0, "Safe Mode blocks the extra standard fallback");
        HidDiscovery.QueryStandardBattery(standard, [standardChannel], false, null, StandardRead);
        Check(standardReads == 1 && standard.Battery == 48 && standard.StandardBattery, "wired battery can use real descriptor evidence");

        var super = Find(vid, SuperRadio)!;
        var waking = new Link(super) { NoResponseOnce = true, Percent = 0 };
        var measured = ReadBattery(super, waking, scanDpi: true);
        Check(measured is { Level: 0, ChargingKnown: false, DpiValue: 800, Dpi.CurrentY: 850 } &&
            waking.Now < 2800 && waking.Writes.Count == 0, "A337 wake retry, true zero, X/Y scan, no setting writes");
        const string rxPath = @"\\?\hid#vid_374a&pid_a337&mi_02#radio";
        var rxKey = InstanceScope.Register(rxPath, [(@"USB\VID_374A&PID_A337\radio", "")]);
        var rx = new HidDiscovery.Bucket { InstanceId = rxKey, Path = rxPath, Product = "VK M5 Super",
            Vid = vid, Pid = SuperRadio, Kind = DeviceKind.Other };
        var rxChannel = new HidDiscovery.VendorCollectionInfo { Path = rxPath, Vid = vid, Pid = SuperRadio,
            UsagePage = 0xFFFF, Usage = 2, Feature = 65, Product = rx.Product };
        HidDiscovery.QueryExtraDevices(new() { [rxKey] = rx }, [rxChannel], false, null,
            (route, _, _, _, channels, _) => route.Reader == Reader && channels.Single().Path == rxPath
                ? measured : throw new InvalidOperationException("Unexpected VK M5 Super route"));
        Check(rx.ToDevice() is { Kind: DeviceKind.Mouse, ConfirmedModel: "VK M5 Super", PeripheralConfirmed: true,
            Level: 0, Dpi: 800, IsStale: false }, "verified A337 reading reaches normal device projection");
        var noTable = new Link(super) { InvalidDpiBank = true };
        Check(ReadBattery(super, noTable, scanDpi: true) is { Level: 67, DpiValue: -1 } && noTable.Now < 3100,
            "A337 bad bank does not hide verified battery");
        var badId = new Link(super) { Id = 3855 };
        Check(Refuses(() => ReadBattery(super, badId, scanDpi: true)) && badId.Frames.Count == 5,
            "A337 never retries a foreign identity");
        var superTrace = new BatteryReplay.Trace();
        ReadBattery(super, new Link(super) { Percent = 72 }, superTrace);
        var superCollection = collection with { Pid = SuperRadio, InterfaceLabel = "MI_02", Product = "VK M5 Super" };
        Check(BatteryReplay.Replay(source with { Model = "VK M5 Super", Samples = superTrace.Snapshot() }, [superCollection])
            is { Percent: 72, Charging: null }, "A337 exact report topology and simulated F7 evidence");
        Check(ReadBattery(Find(vid, SuperUsb)!, new Link(Find(vid, SuperUsb)!), scanDpi: true)
            is { Level: -1, ChargingKnown: false, DpiValue: 800 }, "A336 USB can report DPI without a fictitious 100%");
        Check(HidDiscovery.CollectStandardBattery(true, vid, SuperUsb) &&
            !HidDiscovery.CollectStandardBattery(true, vid, SuperRadio) &&
            !HidDiscovery.CollectStandardBattery(true, 0x3837, 0x1018), "collect standard evidence only on eligible products");
        var chargeCaps = new HidDiscovery.HIDP_VALUE_CAPS { UsagePage = 0x85, UsageMin = 0x64, ReportId = 4,
            LinkCollection = 2, LogicalMax = 100, ReportCount = 1, BitSize = 8, BitField = 2 };
        var soc = HidDiscovery.FindStandardBatteryField([chargeCaps], 3, true)!.Value;
        chargeCaps.UsageMin = 0x44;
        Check(HidDiscovery.MatchesCharging(chargeCaps, soc) && soc.Decode([4, 58, 1], 58) == 58,
            "same-report standard USB battery and charging signal");
        chargeCaps.ReportId = 5;
        Check(!HidDiscovery.MatchesCharging(chargeCaps, soc) && soc.Decode([5, 58, 1], 58) == -1,
            "reject charge or power from a different report");
        const string superPath = @"\\?\hid#vid_374a&pid_a336&mi_00#device";
        var usbBucket = new HidDiscovery.Bucket { Vid = vid, Pid = SuperUsb, Kind = DeviceKind.Mouse,
            ExtraModel = "VK M5 Super", ExtraRoute = ExtraDeviceRoutes.Primary(vid, SuperUsb, "VK M5 Super"),
            InstanceId = InstanceScope.Register(superPath, [(@"USB\VID_374A&PID_A336\device", "")]) };
        var powerChannel = new HidDiscovery.StandardBatteryChannel(superPath, vid, SuperUsb, 0, 0x85, 1, soc);
        HidDiscovery.QueryStandardBattery(usbBucket, [powerChannel], false, null, _ => new(58, true));
        Check(usbBucket.Battery == 58 && usbBucket.Charging && usbBucket.StandardBattery, "USB charging percentage passes to bucket");

        Check(usbBucket.ToDevice() is { Charging: true, Level: 58, IsStale: false },
            "A336 standard charging flag and percentage reach device projection");
        var dpi = radio.Dpi;
        var fixture = new Link(radio);
        DpiSnapshot Read() => DpiProtocol.Read(dpi, fixture);
        DpiSnapshot Save(DpiSnapshot state, int slot, int? value) =>
            DpiProtocol.Apply(dpi, fixture, state, slot, value, () => { });
        var initial = Read();
        byte[] rgbAndHidden = fixture.Table[40..];
        var switched = Save(initial, 2, null);
        Check(switched.Active == 2 && switched.Stages.SequenceEqual(initial.Stages) &&
            fixture.Table[40..].SequenceEqual(rgbAndHidden) && fixture.Table[22] == 0x11, "switch preserves both axes, hidden slots and RGB");
        int writeCount = fixture.Writes.Count;
        Save(switched, 2, null);
        Check(fixture.Writes.Count == writeCount, "identical DPI state skips a write");
        fixture.Table[41] ^= 1;
        Check(Refuses(() => Save(switched, 1, 1600)) && fixture.Writes.Count == writeCount, "new color invalidates older snapshot");
        initial = Read();
        fixture.DropsWrite = true;
        Check(Refuses(() => Save(initial, 1, 1600)) && fixture.Writes.Count == writeCount + 1, "unconfirmed writes are not repeated");
        fixture = new Link(radio) { InvalidDpiBank = true };
        Check(Refuses(() => Read()) && fixture.Writes.Count == 0, "mismatched response bank prevents settings");
        fixture = new Link(radio); fixture.Table[3] = 0;
        Check(Refuses(() => Read()), "no synthesized default stage count");
        fixture = new Link(radio); Array.Clear(fixture.Table, 40, 9);
        Check(!Read().Writable, "all-black slot table remains read-only");
        var signature = new DpiSignature(0xFFFF, 2, 0, 0, 65,
            new HashSet<byte>(), new HashSet<byte>(), new HashSet<byte> { 0 }, new Dictionary<byte, int>());
        Check(signature.Main(dpi, 2) && !signature.Main(dpi, 1) &&
            !(signature with { Feature = 64 }).Main(dpi, 2) &&
            !(signature with { FeatureIds = new HashSet<byte> { 1 } }).Main(dpi, 2), "exact collection signature");

        var service = new DpiService(() => false, () => new DevicePreferences(new AppSettings()));
        var card = new DeviceInfo { Id = "instance-radio", Name = "VK M5", Detail = "374A:A322", Kind = DeviceKind.Mouse };
        Check(!service.Supports(card), "receiver does not gain DPI from editable display name");
        card.ConfirmedModel = "VK M5"; card.PeripheralConfirmed = true;
        Check(service.Supports(card), "confirmed paired mouse can open DPI");
        return checks;
    }

    private sealed class Link(Profile profile) : IDpiLink
    {
        internal Profile Device => profile;
        internal uint Id = profile.Model.DeviceId, SecondIdentity;
        internal byte Percent = 67;
        internal bool NoResponseOnce, Offline, RfBoot, Busy, InvalidDpiBank, DropsWrite;
        internal readonly List<byte[]> Frames = [], Writes = [];
        internal readonly byte[] Table = BuildTable();
        private byte[]? pending;
        private bool selected;
        private int confirms;
        public long Now { get; private set; }
        public void Delay(int milliseconds) => Now += milliseconds;
        public byte[]? Read(int timeoutMs) => throw new InvalidOperationException("Unexpected Input");
        public bool Write(byte[] request, int timeoutMs) => throw new InvalidOperationException("Unexpected Output");

        private static byte[] BuildTable()
        {
            var table = new byte[64] { 0x90, 1, 0, 3, 0, 0, 0, 0,
                0x20, 0x03, 0xB0, 0x04, 0x80, 0x0C, 0, 0, 0, 0, 0, 0, 0, 0, 0x11, 0,
                0x52, 0x03, 0xE2, 0x04, 0xB2, 0x0C, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
                1, 2, 3, 4, 5, 6, 7, 8, 9, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0xAA, 0, 0, 0, 0, 0 };
            return table;
        }

        public bool SetFeature(byte[] request)
        {
            if (!AllowedFeature(profile, request)) throw new InvalidOperationException("Unexpected Feature command");
            Frames.Add(request.ToArray());
            if (request[1] == SelectCommand) { selected = true; return true; }
            if (request[1] is StatusCommand or ResponseCommand) return true;
            if (!profile.Wired && !selected) throw new InvalidOperationException("Missing mouse channel");
            selected = false;

            switch (request[1])
            {
                case IdentityCommand:
                    if (NoResponseOnce) { NoResponseOnce = false; return true; }
                    pending = new byte[64];
                    IdentityBytes(++confirms >= 2 && SecondIdentity != 0 ? SecondIdentity : Id).CopyTo(pending, 0);
                    pending[5] = 0x09; pending[6] = 0x08;
                    return true;
                case ProfileCommand:
                    pending = new byte[64];
                    pending[0] = ProfileCommand; pending[8] = 1;
                    return true;
                case ReadDpiCommand:
                    pending = Table.ToArray();
                    if (InvalidDpiBank) pending[1] = 2;
                    return true;
                case WriteDpiCommand:
                    Writes.Add(request.ToArray());
                    if (!DropsWrite)
                    {
                        request.AsSpan(2).CopyTo(Table.AsSpan(1));
                        Table[7] = 0;
                    }
                    return true;
                default: throw new InvalidOperationException("Unsupported fixture command");
            }
        }

        public byte[]? GetFeature(byte reportId, int length)
        {
            if (reportId != ReportId || length != FeatureLength) throw new InvalidOperationException("Unexpected Feature get");
            var buffer = new byte[65];
            if (Frames[^1][1] == StatusCommand)
            {
                buffer[1] = pending == null ? (byte)0 : (byte)1;
                buffer[3] = Percent; buffer[5] = Offline ? (byte)1 : (byte)0;
                buffer[6] = Busy ? (byte)0 : (byte)1; buffer[7] = 2;
                buffer[9] = RfBoot ? (byte)1 : (byte)0;
                return buffer;
            }
            if (pending == null) return null;
            pending.CopyTo(buffer, 1);
            pending = null;
            return buffer;
        }
    }
}
