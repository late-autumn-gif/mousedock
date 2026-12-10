using System.IO;
using MouseDock.Models;
using MouseDock.Services.Detection;
using Reading = MouseDock.Services.Detection.ReferenceBatteryProtocol.Reading;
using State = MouseDock.Services.Detection.ReferenceBatteryProtocol.State;

internal static class SteelSeriesHeadsetRegression
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool ok, string why)
        {
            if (!ok) throw new InvalidOperationException(why);
            checks++;
        }

        var fixtures = new (ushort Pid, string Model, byte[] Prefix, int Level, bool Estimated, bool? Charging)[]
        {
            (0x220E, "SteelSeries Arctis 7+", [0xB0, 2, 3, 1], 75, true, true),
            (0x2212, "SteelSeries Arctis 7P+", [0xB0, 2, 3, 1], 75, true, true),
            (0x2216, "SteelSeries Arctis 7X+", [0xB0, 2, 4, 3], 100, true, false),
            (0x2236, "SteelSeries Arctis 7+ Destiny 2 Edition", [0xB0, 2, 2, 3], 50, true, false),
            (0x12E0, "SteelSeries Arctis Nova Pro Wireless", [6, 0xB0, 0, 0, 0, 0, 7, 2, 0, 0, 0, 0, 0, 0, 0, 8], 87, true, false),
            (0x12E5, "SteelSeries Arctis Nova Pro Wireless X", [6, 0xB0, 0, 0, 0, 0, 4, 8, 0, 0, 0, 0, 0, 0, 0, 2], 50, true, true),
            (0x225D, "SteelSeries Arctis Nova Pro Wireless X", [6, 0xB0, 0, 0, 0, 0, 4, 8, 0, 0, 0, 0, 0, 0, 0, 8], 50, true, false),
            (0x2244, "SteelSeries Arctis Nova Elite", [1, 0xB0, 0, 0, 0, 0, 89, 60, 0, 0, 0, 0, 0, 0, 8, 8], 89, false, false),
            (0x2270, "SteelSeries Arctis Nova Elite", [1, 0xB0, 0, 0, 0, 0, 72, 70, 0, 0, 0, 0, 0, 0, 8, 8], 72, false, false),
            (0x229E, "SteelSeries Arctis Nova 7X", [0xB0, 3, 74, 3], 74, false, false),
            (0x22AD, "SteelSeries Arctis Nova 7X", [0xB0, 3, 61, 3], 61, false, false),
            (0x22AB, "SteelSeries Arctis Nova 7 World of Warcraft", [0xB0, 3, 66, 3], 66, false, false),
            (0x2269, "SteelSeries Arctis Nova 3P Wireless", [0xB0, 3, 99, 61, 3], 61, false, false),
            (0x2202, "SteelSeries Arctis Nova 7", [0xB0, 3, 2, 3], 50, true, false),
            (0x22A1, "SteelSeries Arctis Nova 7", [0xB0, 3, 2, 2], 2, false, null),
            (0x2290, "SteelSeries Arctis Nova Pro Omni", [1, 0xB0, 0, 0, 0, 0, 93, 14, 0, 0, 0, 0, 0, 0, 8, 2], 93, false, true),
            (0x230A, "SteelSeries Arctis GameBuds", [0xB0, 0, 0, 3, 3, 81, 67], 67, false, null)
        };

        foreach (var sample in fixtures)
        {
            var profile = Profile(sample.Pid);
            Check(DeviceRoutes.IsKnown(0x1038, sample.Pid, "") &&
                ExtraDeviceRoutes.Find(0x1038, sample.Pid, "") is
                    { Kind: DeviceKind.Headset, Transport: "2.4G", Family: HeadsetExpansionSteelSeries.Family },
                $"The {sample.Pid:X4} receiver enters the 2.4 GHz headset route.");
            byte[] reply = Frame(sample.Prefix);
            var link = new Link(Frame([7, 0xB7, 5]), reply);
            int output = profile.ReportId == 0 ? 65 : 64;
            var trace = new BatteryReplay.Trace();
            var reading = HeadsetExpansionSteelSeries.Read(new ExpansionWire(link, 64, output), profile, trace);
            byte id = profile.ReportId;
            var collection = new BatteryReplay.Collection("arctis", 2, 0x1038, sample.Pid, null, 0xFFC0, 1, output,
                output, 0, false, false, InterfaceLabel: $"MI_{profile.Interface:X2}", ReportIds: $"IN[{id:X2}] OUT[{id:X2}] FEATURE[]");
            var query = new BatteryReplay.Query("arctis", 2, "ExtraHeadset:" + HeadsetExpansionSteelSeries.Family,
                reading.Status.ToString(), sample.Model, sample.Estimated ? null : sample.Level, trace.Snapshot());
            Check(BatteryReplay.Replay(query, [collection]).Percent == sample.Level &&
                BatteryReplay.Replay(query, [collection with { InterfaceLabel = "MI_01" }]).Percent == null,
                "Replay verifies the corresponding interface and carries the decoded battery level.");
            Check(reading.Level == sample.Level && reading.Model == sample.Model &&
                reading.IsBatteryEstimated == sample.Estimated &&
                reading.ChargingKnown == sample.Charging.HasValue && reading.Charging == (sample.Charging == true),
                $"The {sample.Pid:X4} status selects the correct percentage or level and charging fields.");
            Check(link.Writes.Count == 1 &&
                HeadsetExpansionSteelSeries.AllowsOutput(link.Writes[0], profile.ReportId, output),
                "Exactly one zero-padded status report is sent, and other event frames are skipped.");
            Check(HeadsetExpansionSteelSeries.Decode(profile, reply[..12], 64) == null,
                "A short status cannot supply a percentage.");
        }

        foreach (ushort pid in new ushort[] { 0x2213, 0x2271, 0x229F, 0x12E1, 0x12E6, 0x2318 })
            Check(ExtraDeviceRoutes.Find(0x1038, pid, "")?.Family != HeadsetExpansionSteelSeries.Family,
                "Unlisted variants and different base-station layouts stay outside this route.");
        Check(HeadsetExpansionSteelSeries.Find(0x04D9, 0x220E) == null, "The SteelSeries vendor ID is required.");
        Check(Parse(0x220E, [0xB0, 1, 4, 3]) is { Level: -1, Status: State.Sleep } &&
            Parse(0x220E, [0xB0, 0, 0, 0]) is { Level: -1, Status: State.Sleep }, "7+ rejects stored or uninitialised battery values.");
        Check(Parse(0x2202, [0xB0, 2, 3, 3]) is { Level: -1, Status: State.Sleep } &&
            Parse(0x2269, [0xB0, 2, 0, 76, 3]) is { Level: -1, Status: State.Sleep },
            "Nova dongles can retain a level when the radio link drops.");
        Check(Parse(0x2202, [0xB0, 3, 5, 3]) == null && Parse(0x22A1, [0xB0, 3, 105, 3]) == null,
            "Out-of-range levels and percentages are rejected.");
        Check(Parse(0x230A, [0xB0, 0, 0, 2, 3, 1, 87]) is { Level: 87 } &&
            Parse(0x230A, [0xB0, 0, 0, 2, 2, 66, 47]) is { Level: -1, Status: State.Sleep },
            "GameBuds ignore docked buds and publish only a connected bud's battery.");
        Check(Parse(0x230A, [0xB0, 0, 0, 3, 3, 99, 201]) == null, "A malformed online earbud cannot supply a level.");
        Check(Parse(0x2290, [1, 0xB0, 0, 0, 0, 0, 81, 100, 0, 0, 0, 0, 0, 0, 4, 8]) is
            { Level: -1, Status: State.Sleep }, "Omni uses the radio link and ignores a docked spare battery.");
        Check(Parse(0x2202, [0x00, 0xB0]) == null &&
            !HeadsetExpansionSteelSeries.AllowsOutput(Frame([1, 0x38, 1, 5]), 1, 64),
            "Request echoes and configuration writes are excluded.");

        var baseFrame = Frame([6, 0xB0, 0, 0, 0, 0, 6]);
        baseFrame[15] = 1;
        Check(HeadsetExpansionSteelSeries.Decode(Profile(0x12E0), baseFrame, 64) is { Level: -1, Status: State.Sleep },
            "The unlinked base station cannot publish its stored headset level.");
        baseFrame[15] = 8;
        baseFrame[6] = 9;
        Check(HeadsetExpansionSteelSeries.Decode(Profile(0x12E0), baseFrame, 64) == null &&
            !HeadsetExpansionSteelSeries.Matches(Channel(0x12E0, "test&mi_03#base", size: 64), Profile(0x12E0)),
            "A Nova Pro base requires a supported level and its MI_04 control collection.");

        var nova7 = Profile(0x22A1);
        var omni = Profile(0x2290);
        var control = Channel(0x22A1, "test&mi_03#arctis-a");
        var wrongPage = Channel(0x22A1, "test&mi_03#arctis-other-page", 0xFF00);
        var wrongInterface = Channel(0x22A1, "test&mi_01#arctis-wrong-mi");
        var gameHub = Channel(0x2290, "test&mi_03#omni", size: 64);
        var novaDescriptor = Metadata(0, 64);
        var hubDescriptor = Metadata(1, 64);
        HeadsetExpansionSteelSeries.Validate(control, novaDescriptor, nova7);
        HeadsetExpansionSteelSeries.Validate(gameHub, hubDescriptor, omni);
        Check(novaDescriptor.UnnumberedInput && !hubDescriptor.UnnumberedInput,
            "Only unnumbered Windows Input reports have their zero prefix stripped.");
        Check(HeadsetExpansionSteelSeries.Decode(nova7, Frame([0xB0, 3, 70, 3])[..63], 63) is { Level: 70 },
            "A 64-byte Windows unnumbered HID report contains 63 payload bytes after the prefix.");
        Check(!HeadsetExpansionSteelSeries.Matches(wrongPage, nova7) &&
            !HeadsetExpansionSteelSeries.Matches(wrongInterface, nova7) &&
            Rejects(() => HeadsetExpansionSteelSeries.Validate(control, hubDescriptor, nova7)) &&
            Rejects(() => HeadsetExpansionSteelSeries.Validate(gameHub, novaDescriptor, omni)),
            "Auxiliary collections and unproven report IDs cannot be queried.");

        InstanceScope.BeginScan();
        var duplicate = Channel(0x22A1, "test&mi_03#arctis-duplicate");
        var sibling = Channel(0x22A1, "test&mi_03#arctis-b");
        var noParent = Channel(0x22A1, "test&mi_03#arctis-no-parent");
        var parent = new[] { (@"USB\VID_1038&PID_22A1\SYNTHETIC_A", "usbccgp") };
        string instance = InstanceScope.Register(control.Path, parent);
        InstanceScope.Register(duplicate.Path, parent);
        InstanceScope.Register(wrongPage.Path, parent);
        InstanceScope.Register(sibling.Path, [(@"USB\VID_1038&PID_22A1\SYNTHETIC_B", "usbccgp")]);
        string fallback = InstanceScope.Register(noParent.Path, []);
        using (InstanceScope.Enter(instance))
        {
            Check(HeadsetExpansionSteelSeries.ReadNative(0x1038, 0x22A1, "", [control, duplicate], null!).Level == -1 &&
                HeadsetExpansionSteelSeries.ReadNative(0x1038, 0x22A1, "", [wrongPage, sibling], null!).Level == -1,
                "Native reading rejects ambiguous collections and collections owned by another receiver.");
        }
        using (InstanceScope.Enter(fallback))
            Check(HeadsetExpansionSteelSeries.ReadNative(0x1038, 0x22A1, "", [noParent], null!).Level == -1,
                "An unproven USB parent cannot issue a status query.");
        var bucket = new HidDiscovery.Bucket { InstanceId = instance, Vid = 0x1038, Pid = 0x22A1, Product = "Arctis Nova 7" };
        var buckets = new Dictionary<string, HidDiscovery.Bucket> { [instance] = bucket };
        int calls = 0;
        Reading Query(ExtraDeviceRoutes.Route route, ushort vid, ushort pid, string product,
            IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels, BatteryReplay.Trace trace)
        {
            calls++;
            Check(channels.Count == 1 && channels[0].Path == control.Path && !InstanceScope.Allows(sibling.Path),
                "Normal discovery isolates the requested physical receiver.");
            return Parse(pid, [0xB0, 3, 73, 3])!;
        }
        HidDiscovery.QueryExtraDevices(buckets, [control, sibling], false, null, Query);
        Check(bucket.ToDevice() is { Kind: DeviceKind.Headset, Level: 73, Transport: "2.4G", Name: "SteelSeries Arctis Nova 7" },
            "Normal discovery publishes the headset result.");
        HidDiscovery.QueryExtraDevices(buckets, [control, sibling], true, null, Query);
        Check(calls == 1 && bucket.ToDevice().Level == -1, "Safe mode skips vendor status queries.");
        return checks;
    }

    private static HeadsetExpansionSteelSeries.Profile Profile(ushort pid) => HeadsetExpansionSteelSeries.Find(0x1038, pid)!.Value;
    private static Reading? Parse(ushort pid, byte[] prefix) => HeadsetExpansionSteelSeries.Decode(Profile(pid), Frame(prefix), 64);

    private static byte[] Frame(byte[] prefix)
    {
        var report = new byte[64];
        prefix.CopyTo(report, 0);
        return report;
    }

    private static HidDiscovery.VendorCollectionInfo Channel(ushort pid, string path, ushort page = 0xFFC0, ushort size = 65) =>
        new() { Path = path, Vid = 0x1038, Pid = pid, UsagePage = page, Usage = 1, Input = size, Output = size };

    private static ExpansionHidMetadata Metadata(byte id, int length) => new()
    {
        InputSizes = new() { [id] = length }, OutputSizes = new() { [id] = length }
    };

    private static bool Rejects(Action action)
    {
        try { action(); return false; }
        catch (InvalidDataException) { return true; }
    }

    private sealed class Link(params byte[][] replies) : ReferenceBatteryProtocol.ILink
    {
        private readonly Queue<byte[]> frames = new(replies);
        internal List<byte[]> Writes { get; } = new();
        public long Now { get; private set; }
        public byte[] Read(int timeoutMs) { Now += timeoutMs; return Writes.Count > 0 && frames.TryDequeue(out var raw) ? raw : null!; }
        public bool Write(byte[] request, int timeoutMs) { Writes.Add(request); return true; }
        public bool SetFeature(byte[] request) => throw new NotSupportedException();
        public byte[] GetFeature(byte reportId, int length) => throw new NotSupportedException();
        public void Delay(int milliseconds) => throw new NotSupportedException();
    }
}
