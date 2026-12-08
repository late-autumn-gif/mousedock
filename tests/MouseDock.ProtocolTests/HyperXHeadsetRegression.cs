using System.IO;
using MouseDock.Models;
using MouseDock.Services.Detection;

internal static class HyperXHeadsetRegression
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException("HyperX headset: " + name);
            checks++;
        }
        bool Reject(Action action)
        {
            try { action(); return false; }
            catch (Exception ex) when (ex is IOException or InvalidDataException) { return true; }
        }

        var profiles = new (ushort Pid, string Name, string Family, string Interface, ushort Page, ushort Usage,
            ushort In, ushort Out, string Reports)[]
        {
            (0x05B7, "Cloud III Wireless", "Cloud3", "MI_03/COL_01", 0xFF13, 1, 62, 62, "IN[66] OUT[66] FEATURE[]"),
            (0x06BE, "Cloud III S Wireless", "Cloud3S", "MI_03/COL_05", 0x01C0, 1, 64, 64, "IN[0C,0D] OUT[0C,0D] FEATURE[]"),
            (0x0696, "Cloud II Wireless", "Cloud2", "MI_00/COL_03", 0xFF90, 0x0303, 20, 52, "IN[06] OUT[06] FEATURE[]"),
            (0x0995, "Cloud II Core Wireless", "Cloud3", "MI_03/COL_02", 0xFF13, 1, 62, 62, "IN[66] OUT[66] FEATURE[]"),
            (0x098D, "Cloud Alpha Wireless", "Alpha", "MI_03/COL_01", 0xFF43, 0x0202, 31, 31, "IN[21] OUT[21] FEATURE[]"),
            (0x08BE, "Cloud Alpha 2 Wireless", "Alpha2", "MI_02/COL_01", 0xFF13, 0xFF00, 64, 64, "IN[51,53] OUT[50,52] FEATURE[]"),
            (0x0D93, "Cloud Stinger 2 Wireless", "Stinger2", "MI_03/COL_03", 0xFF90, 0x0303, 20, 52, "IN[06] OUT[06] FEATURE[]"),
            (0x03C6, "Cloud Stinger 3 Wireless (PlayStation)", "Stinger3", "MI_03/COL_05", 0x01C0, 1, 64, 64, "IN[0C,0D] OUT[0C] FEATURE[]"),
            (0x0FAE, "Cloud MIX 2", "Mix2", "MI_03/COL_06", 0x01C0, 1, 64, 64, "IN[0C,0D] OUT[0C] FEATURE[]"),
            (0x0CC1, "Cloud Flight 2 (Xbox)", "Flight2", "MI_03/COL_04", 0xFF90, 0xFF00, 64, 64, "IN[51,53] OUT[50,52] FEATURE[]")
        };
        foreach (var p in profiles)
        {
            string model = "HyperX " + p.Name;
            var route = ExtraDeviceRoutes.Find(0x03F0, p.Pid, "USB receiver");
            Check(DeviceRoutes.IsKnown(0x03F0, p.Pid, "USB receiver") &&
                route is { Kind: DeviceKind.Headset, DiscoveredKind: DeviceKind.Other, Transport: "2.4G" } &&
                route.Family == p.Family && route.LiveSampleName == model, p.Name + " routes with a model-specific name");
            var trace = new BatteryReplay.Trace();
            var link = new Link(request =>
            {
                Check(HeadsetExpansionHyperX.AllowsOutput(p.Family, request), p.Name + " sends verified GET reports");
                byte[] response = request[0] switch
                {
                    0x66 when request[1] == 0x89 => Frame(p.In, 0x66, 0x89, 0x0F, 0xA0, 91),
                    0x66 => Frame(p.In, 0x66, 0x8A, 1),
                    0x06 when request[3] == 2 => Frame(p.In, 0x06, 0xFF, 0xBB, 2, 0, 0x0F, 0xA0, 91),
                    0x06 => Frame(p.In, 0x06, 0xFF, 0xBB, request[3], 1),
                    0x21 => Frame(p.In, 0x21, 0xBB, request[2], request[2] == 3 ? (byte)0 :
                        request[2] == 0x0C ? (byte)1 : (byte)91),
                    0x52 => Frame(p.In, 0x53, 1, 1),
                    // Alpha 2 capture: 91%, charge byte 01, voltage bytes EA 10.
                    0x50 => Frame(p.In, 0x51, 2, 91, 1, 0x1C, 0, 0xEA, 0x10),
                    0x0C => Frame(p.In, 0x0C, 2, 3, 1, 0, request[5], request[5] == 6 ? (byte)91 :
                        p.Family == "Stinger3" ? (byte)2 : (byte)1),
                    _ => throw new InvalidOperationException("Unexpected test command")
                };
                response[^1] = 0xA5;
                return p.Family == "Stinger3" && request[5] == 6
                    ? [Frame(p.In, 0x0D, 2, 3, 0, 0x0A, 1), response] : [response];
            });
            var reading = HeadsetExpansionHyperX.Read(new(link, p.In, p.Out, trace: trace), p.Family);
            bool charging = p.Family != "Mix2";
            Check(reading.Level == 91 && reading.Charging == charging && reading.ChargingKnown == charging, p.Name + " reads power");
            Check(trace.Snapshot().Where(s => s.Stage == "expansion-input").All(s => !s.Hex!.EndsWith("A5")),
                p.Name + " clears private HID padding");

            var collection = new BatteryReplay.Collection("r1", 1, 0x03F0, p.Pid, "USB receiver", p.Page, p.Usage,
                p.In, p.Out, 0, false, false, InterfaceLabel: p.Interface, ReportIds: p.Reports);
            var query = new BatteryReplay.Query("r1", null, route!.Reader, reading.Status.ToString(), model, 91, trace.Snapshot());
            Check(BatteryReplay.Replay(query, [collection]) is { Percent: 91, ValueKind: "captured-redacted" } replay &&
                replay.Model == model && replay.Charging == (charging ? true : null), p.Name + " replays redacted transaction");
            Check(BatteryReplay.Replay(query, [collection with { Receiver = "r2" }]).Percent == null &&
                BatteryReplay.Replay(query, [collection with { ReportIds = "IN[01] OUT[02] FEATURE[]" }]).Percent == null &&
                BatteryReplay.Replay(query, [collection, collection with { Interface = 2 }]).Percent == null &&
                BatteryReplay.Replay(query with { Samples = query.Samples.Take(2).ToArray() }, [collection]).Percent == null,
                p.Name + " rejects wrong receiver, reports, duplicate collection, and truncated transaction");
        }

        Check(ExtraDeviceRoutes.Find(0x03F0, 0x0ABE, "Cloud Alpha 2 audio only") == null &&
            ExtraDeviceRoutes.Find(0x03F0, 0x01BF, "HyperX shared receiver") == null &&
            ExtraDeviceRoutes.Find(0x03F0, 0x0AC1, "Cloud Flight 2") == null &&
            ExtraDeviceRoutes.Find(0x0999, 0x06BE, "HyperX Cloud III S Wireless") == null,
            "do not route audio-only, shared, unconfirmed, or deceptively named hardware");
        Check(!HeadsetExpansionHyperX.AllowsOutput("Cloud3S", Frame(64, 0x0C, 2, 3, 0, 0, 0x4A)) &&
            !HeadsetExpansionHyperX.AllowsOutput("Stinger3", Frame(64, 0x0C, 2, 3, 1, 0, 0x48)) &&
            !HeadsetExpansionHyperX.AllowsOutput("Alpha2", Frame(64, 0x50, 2, 1)),
            "reject setting writes, borrowed selectors, and nonzero request padding");

        var offline = new Link(_ => [Frame(64, 0x53, 1, 0)]);
        Check(Reject(() => HeadsetExpansionHyperX.Read(new(offline, 64, 64), "Alpha2")) &&
            offline.Writes == 1, "unlinked base station stops before reading battery");
        var slot = new Link(_ => [Frame(64, 0x53, 0x41, 1)]);
        Check(Reject(() => HeadsetExpansionHyperX.Read(new(slot, 64, 64), "Flight2")) && slot.Writes == 1,
            "shared receiver slot reply cannot stand in for a dedicated receiver link");
        var stinger = new Link(request => request[5] == 2 ? [Frame(64, 0x0C, 2, 3, 1, 0, 2, 2)] :
            [Frame(64, 0x0D, 2, 3, 0, 0x0C, 0), Frame(64, 0x0C, 2, 3, 1, 0, 6, 99)]);
        Check(Reject(() => HeadsetExpansionHyperX.Read(new(stinger, 64, 64), "Stinger3")),
            "disconnect discards the pending percentage");
        var silent = new Link(_ => []);
        Check(Reject(() => HeadsetExpansionHyperX.Read(new(silent, 64, 64), "Cloud3S")) &&
            silent.Writes == 1 && silent.Now is >= 1200 and <= 1250, "silent receiver returns by its deadline");

        Check(HeadsetExpansionHyperX.DecodeAlpha2(Frame(64, 0x51, 2, 0, 0, 0x1C, 0, 0xEA, 0x10)) is
            { Level: 0, Charging: false, ChargingKnown: true }, "zero percent and voltage flags do not imply charging");
        Check(HeadsetExpansionHyperX.DecodeAlpha2(Frame(64, 0x51, 2, 100, 2)) is
            { Level: 100, Status: ReferenceBatteryProtocol.State.Full, Charging: false, ChargingKnown: true },
            "100 percent with full state");
        Check(HeadsetExpansionHyperX.DecodeAlpha2(Frame(64, 0x51, 2, 60, 0xFF)) is
            { Level: 60, ChargingKnown: false }, "unknown charging keeps valid battery");
        Check(Reject(() => HeadsetExpansionHyperX.DecodeAlpha2(Frame(64, 0x51, 2, 101, 1))) &&
            Reject(() => HeadsetExpansionHyperX.DecodeAlpha2(Frame(64, 0x51, 2, 0xFF, 1))) &&
            Reject(() => HeadsetExpansionHyperX.DecodeAlpha2(Frame(63, 0x51, 2, 60, 1))),
            "reject out-of-range and short battery data");
        CheckIsolation(Check);
        return checks;
    }

    private static void CheckIsolation(Action<bool, string> check)
    {
        InstanceScope.BeginScan();
        var channels = new List<HidDiscovery.VendorCollectionInfo>();
        var buckets = new Dictionary<string, HidDiscovery.Bucket>();
        foreach (string suffix in new[] { "one", "two" })
        {
            string path = $@"\\?\hid#vid_03f0&pid_03c6&mi_03&col05#{suffix}";
            string id = InstanceScope.Register(path, [($@"USB\VID_03F0&PID_03C6\{suffix}", "usbccgp")]);
            channels.Add(new() { Vid = 0x03F0, Pid = 0x03C6, Input = 64, Output = 64,
                UsagePage = 0x01C0, Usage = 1, Path = path, Product = "USB receiver" });
            buckets.Add(id, new() { Vid = 0x03F0, Pid = 0x03C6, Path = path, InstanceId = id, Product = "USB receiver" });
        }
        string first = buckets.Keys.First();
        string model = HeadsetExpansionHyperX.Find(0x03F0, 0x03C6).Model;
        int calls = 0;
        ReferenceBatteryProtocol.Reading Query(ExtraDeviceRoutes.Route route, ushort vid, ushort pid, string product,
            IReadOnlyList<HidDiscovery.VendorCollectionInfo> selected, BatteryReplay.Trace trace)
        {
            calls++;
            check(selected.Count == 1 && InstanceScope.MatchesUsbInstance(InstanceScope.Current, selected[0].Path, vid, pid),
                "query uses only the active instance");
            return InstanceScope.Current == first ? ExpansionFacts.Value(91, true) with { Model = model }
                : ReferenceBatteryProtocol.Reading.Failed("receiver only");
        }
        HidDiscovery.QueryExtraDevices(buckets, channels, true, null, Query);
        check(calls == 0 && buckets.Values.All(b => b.ToDevice() == null), "safe mode skips all HID reads");
        HidDiscovery.QueryExtraDevices(buckets, channels, false, null, Query);
        check(calls == 2 && buckets[first].ToDevice() is { Kind: DeviceKind.Headset, Level: 91, Charging: true,
            PeripheralConfirmed: true } device && device.Name == model &&
            buckets.Values.Count(b => b.ToDevice() != null) == 1, "only the connected headset creates a named card");

        string bluetoothPath = @"\\?\hid#vid_03f0&pid_03c6&mi_03&col05#bluetooth";
        string bluetooth = InstanceScope.Register(bluetoothPath, [(@"BTHENUM\DEV_fixture", "BthEnum"),
            (@"USB\VID_03F0&PID_03C6\one", "usbccgp")]);
        var channel = channels[0];
        channel.Path = bluetoothPath;
        using (InstanceScope.Enter(bluetooth))
            check(VendorProtocol.ReadExtraHeadset(0x03F0, 0x03C6, "USB receiver", [channel], null).Diagnostic
                .Contains("collection snapshot"), "matching Bluetooth path may not send a dongle command");
        InstanceScope.BeginScan();
    }

    private static byte[] Frame(int size, params byte[] prefix)
    {
        var result = new byte[size];
        prefix.CopyTo(result, 0);
        return result;
    }

    private sealed class Link(Func<byte[], byte[][]> respond) : ReferenceBatteryProtocol.ILink
    {
        private readonly Queue<byte[]> pending = new();
        internal int Writes { get; private set; }
        public long Now { get; private set; }
        public byte[]? Read(int timeoutMs)
        {
            Now += pending.Count == 0 ? timeoutMs : 1;
            return pending.TryDequeue(out var data) ? data : null;
        }
        public bool Write(byte[] packet, int timeoutMs)
        {
            Writes++;
            foreach (var reply in respond(packet)) pending.Enqueue(reply);
            return true;
        }
        public bool SetFeature(byte[] packet) => throw new InvalidOperationException("Unexpected Feature");
        public byte[]? GetFeature(byte id, int length) => throw new InvalidOperationException("Unexpected Feature");
        public void Delay(int milliseconds) => Now += milliseconds;
    }
}
