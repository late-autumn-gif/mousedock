using System.IO;
using MouseDock.Models;
using MouseDock.Services.Detection;
using static MouseDock.Services.Detection.KeyboardExpansionNotifications;

internal static class RapooV700Regression
{
    internal static int Run()
    {
        int count = 0;
        void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException("V700DIY-75: " + name);
            count++;
        }

        bool Reject(Action action)
        {
            try { action(); return false; }
            catch (Exception ex) when (ex is InvalidDataException or IOException) { return true; }
        }

        const ushort vid = 0x24AE, pid = 0x1907;
        byte[] Frame(byte state, byte level)
        {
            byte[] raw = [0xBD, 1, 0, 0x6E, 0x64, 0x64, 0, state, level, 0xA7];
            Array.Resize(ref raw, RapooV700Length);
            return raw;
        }

        Check(DecodeRapooV700(Frame(1, 0x46)) is { Level: 70, Charging: false, ChargingKnown: true },
            "published discharge frame");
        Check(DecodeRapooV700(Frame(2, 0x48)) is { Level: 72, Charging: true, IsBatteryEstimated: false },
            "published charging frame");
        Check(DecodeRapooV700(Frame(1, 1)).Level == 1 && DecodeRapooV700(Frame(2, 100)).Level == 100,
            "valid percentage boundaries");
        foreach (byte[] invalid in new[] { Frame(0, 55), Frame(3, 55), Frame(1, 0), Frame(1, 101), Frame(2, 255),
                     Frame(2, 80)[..9], Frame(2, 80)[..10], Frame(2, 80)[..23], new byte[25] })
            Check(Reject(() => DecodeRapooV700(invalid)), "unknown status, out-of-range value or wrong length");
        var wrongId = Frame(1, 70);
        wrongId[0] = 0x07;
        Check(Reject(() => DecodeRapooV700(wrongId)), "rejects other Rapoo report IDs");
        var wrongSubtype = Frame(1, 70);
        wrongSubtype[1] = 2;
        Check(Reject(() => DecodeRapooV700(wrongSubtype)), "rejects an unrelated BD subtype");

        Check(DeviceRoutes.Find(vid, pid, RapooV700Product) is { Kind: DeviceKind.Keyboard, Transport: "2.4G",
            Reader: RapooV700Reader } && DeviceRoutes.IsKnown(vid, pid, RapooV700Product), "normal keyboard routing");
        Check(KeyboardExpansionProfiles.Find(vid, pid, "Other Wireless Device") == null &&
            KeyboardExpansionProfiles.Find(vid, 0x1908, RapooV700Product) == null, "does not widen VID/PID or product");
        Check(KeyboardExpansionProfiles.Find(vid, 0x1924, RapooV700Product)?.Family == "RapooEvent" &&
            DecodeRapoo(Frame(1, 0)[..9]).Level == 0, "legacy 1924 layout and zero handling still work");

        InstanceScope.BeginScan();
        HidDiscovery.VendorCollectionInfo Channel(string receiver, byte mi = 2, ushort length = RapooV700Length, int col = 1,
            ushort parentPid = pid)
        {
            string path = $@"\\?\hid#vid_24ae&pid_1907&mi_{mi:X2}&col{col:00}#{receiver}";
            InstanceScope.Register(path, [($@"USB\VID_24AE&PID_{parentPid:X4}\{receiver}", "USB")]);
            return new() { Vid = vid, Pid = pid, Path = path, Product = RapooV700Product, UsagePage = 0xFF00,
                Usage = 2, Input = length };
        }

        var primary = Channel("A");
        var other = Channel("B");
        var numbered = KeyboardExpansionProfiles.Find(vid, pid, RapooV700Product)!;
        Check(numbered.Matches(primary) && !numbered.Matches(Channel("A", mi: 3)) &&
            !numbered.Matches(Channel("A", length: 10, col: 2)), "MI_02 and proven report capacities only");
        var unnumbered = Channel("A", length: 25, col: 3);
        void Validate(HidDiscovery.VendorCollectionInfo channel, byte report) =>
            numbered.ValidateIds(channel, [report], [], [], out _, out _, out _);
        Validate(primary, 0xBD);
        Validate(unnumbered, 0);
        Check(Reject(() => Validate(primary, 0)) && Reject(() => Validate(unnumbered, 0xBD)) &&
            Reject(() => Validate(primary, 0x07)), "descriptor confirms Windows wire length and report ID together");

        string instance = InstanceScope.ForPath(primary.Path, "");
        var wrongParent = Channel("A", col: 4, parentPid: 0x1908);
        using (InstanceScope.Enter(instance))
        {
            foreach (var collections in new[] { new[] { other }, new[] { wrongParent }, new[] { primary, unnumbered } })
                Check(VendorProtocol.ReadExtraKeyboard(vid, pid, RapooV700Product, collections, new()).Diagnostic ==
                    "Missing or ambiguous keyboard collection", "native route rejects unrelated or ambiguous USB instances");
        }

        var trace = new BatteryReplay.Trace();
        var wire = new Input(5000, wrongId, Frame(2, 74));
        var reading = KeyboardExpansionProfiles.Read(numbered, new(wire, 24, 0, 0, 0xBD, 0, 0, trace: trace));
        Check(reading is { Level: 74, Charging: true, Model: RapooV700Model } &&
            wire.Now >= 5000 && wire.Now <= RapooV700TimeoutMs, "one passive report after a realistic five-second gap");
        Check(trace.Snapshot().Last().Hex == "BD010000000000024A" + new string('0', 30),
            "only the known header, power state and level survive export");
        var silent = new Input(RapooV700TimeoutMs + 1, Frame(2, 74));
        Check(Reject(() => ReadRapooV700(new(silent, 24, 0, 0, 0xBD, 0, 0))) &&
            silent.Now == RapooV700TimeoutMs, "silent or late device remains unknown after one bounded window");

        var bucket = new HidDiscovery.Bucket { InstanceId = instance, Path = primary.Path, Vid = vid, Pid = pid,
            Product = RapooV700Product };
        var buckets = new Dictionary<string, HidDiscovery.Bucket> { [instance] = bucket };
        int calls = 0;
        ReferenceBatteryProtocol.Reading Query(ExtraDeviceRoutes.Route route, ushort vendor, ushort product,
            string name, IReadOnlyList<HidDiscovery.VendorCollectionInfo> selected, BatteryReplay.Trace evidence)
        {
            calls++;
            Check(route.Reader == RapooV700Reader && selected.SequenceEqual([primary]) &&
                InstanceScope.Current == instance, "discovery sends only the selected USB instance");
            return reading;
        }
        HidDiscovery.QueryExtraDevices(buckets, [primary, other], true, null, Query);
        Check(calls == 0 && bucket.ToDevice().Level == -1, "safe mode skips a passive device too");
        HidDiscovery.QueryExtraDevices(buckets, [primary, other], false, null, Query);
        Check(calls == 1 && bucket.ToDevice() is { Level: 74, Kind: DeviceKind.Keyboard, Name: RapooV700Model,
            Charging: true, Transport: "2.4G" }, "charge state reaches the normal device model");

        var channel = new BatteryReplay.Collection("r1", 1, vid, pid, RapooV700Product, 0xFF00, 2, 24, 0, 0,
            false, true, InterfaceLabel: "MI_02/COL_01", ReportIds: "IN[BD] OUT[] FEATURE[]");
        var query = new BatteryReplay.Query("r1", null, RapooV700Reader, "Charging", RapooV700Model, 100, trace.Snapshot());
        Check(BatteryReplay.Replay(query, [channel]) is { Percent: 74, Charging: true, ValueKind: "captured-redacted" },
            "report replay ignores the supplied observation and derives reading");
        Check(BatteryReplay.Replay(query, [channel with { Input = 25, ReportIds = "IN[00] OUT[] FEATURE[]" }]).Percent == 74,
            "report replay handles the Windows unnumbered prefix after normalization");
        Check(BatteryReplay.Replay(query, [channel with { InterfaceLabel = "MI_03/COL_01" }]).Percent == null &&
            BatteryReplay.Replay(query, [channel with { Receiver = "r2" }]).Percent == null &&
            BatteryReplay.Replay(query, [channel, channel with { Interface = 2 }]).Percent == null,
            "replay enforces a unique receiver collection");
        Check(BatteryReplay.Replay(query with { Status = "Online" }, [channel]).Percent == null, "replay rejects inconsistent status");
        Check(BatteryReplay.Replay(query with { Samples = query.Samples[1..] }, [channel]).Percent == null,
            "frame without matching listen evidence remains unavailable");
        var expired = query.Samples[1] with { At = query.Samples[0].At!.Value.AddMilliseconds(RapooV700TimeoutMs + 1) };
        Check(BatteryReplay.Replay(query with { Samples = [query.Samples[0], expired] }, [channel]).Percent == null,
            "late exported report remains unavailable");
        return count;
    }

    private sealed class Input(int readyAt, params byte[][] frames) : ReferenceBatteryProtocol.ILink
    {
        private readonly Queue<byte[]> queue = new(frames);
        public long Now { get; private set; }
        public byte[]? Read(int timeoutMs)
        {
            if (Now >= readyAt && queue.TryDequeue(out var report)) return report;
            Now += timeoutMs;
            return null;
        }
        public bool Write(byte[] request, int timeoutMs) => throw new InvalidOperationException("Unexpected output");
        public bool SetFeature(byte[] request) => throw new InvalidOperationException("Unexpected Feature write");
        public byte[]? GetFeature(byte reportId, int length) => throw new InvalidOperationException("Unexpected Feature read");
        public void Delay(int milliseconds) => Now += milliseconds;
    }
}
