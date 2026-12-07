using System.IO;
using MouseDock.Models;
using MouseDock.Services.Detection;
using HidChannel = MouseDock.Services.Detection.HidDiscovery.VendorCollectionInfo;
using Reading = MouseDock.Services.Detection.ReferenceBatteryProtocol.Reading;
using State = MouseDock.Services.Detection.ReferenceBatteryProtocol.State;

internal static class CorsairHeadsetRegression
{
    private const ushort Vendor = 0x1B1C;
    private const ushort VoidPro = 0x0A14;
    private const ushort Hs70 = 0x0A38;

    internal static int Run()
    {
        int checks = 0;
        void Check(bool passes, string message)
        {
            if (!passes) throw new InvalidOperationException(message);
            checks++;
        }

        const string family = HeadsetExpansionCorsair.Family;
        foreach (var (pid, model) in new (ushort, string)[]
        {
            (0x0A2B, "Corsair VOID RGB Wireless"),
            (VoidPro, "Corsair VOID PRO RGB Wireless"),
            (0x0A51, "Corsair VOID RGB ELITE Wireless"),
            (0x0A55, "Corsair VOID RGB ELITE Wireless"),
            (Hs70, "Corsair HS70 Wireless"),
            (0x0A4F, "Corsair HS70 PRO Wireless")
        })
        {
            Check(DeviceRoutes.IsKnown(Vendor, pid, "USB Headset") &&
                ExtraDeviceRoutes.Primary(Vendor, pid, "USB Headset") is
                    { Family: family, Kind: DeviceKind.Headset, Transport: "2.4G", Query: not null },
                $"Missing Corsair discovery route for {pid:X4}.");
            Check(HeadsetExpansionCorsair.Find(Vendor, pid)?.Model == model, "Model follows the known receiver PID.");
        }
        foreach (ushort pid in new ushort[] { 0x0A17, 0x0A52, 0x0A75, 0x0A97, 0x2A08, 0x1B4C })
            Check(ExtraDeviceRoutes.Primary(Vendor, pid, "Corsair HS70 Wireless")?.Family != family,
                "A similar name cannot enable a wired, ambiguous or unrelated HID device.");
        Check(HeadsetExpansionCorsair.Find(0x1038, VoidPro) == null, "PID alone does not select a Corsair route.");

        var voidProfile = HeadsetExpansionCorsair.Find(Vendor, VoidPro)!;
        var hsProfile = HeadsetExpansionCorsair.Find(Vendor, Hs70)!;
        byte[] charging = [0x64, 0, 0x80 | 57, 0xB1, 5];
        var transport = new Link([0x64, 0, 90, 0xB1, 1], [0x66, 0, 1, 2, 3], charging);
        var reading = HeadsetExpansionCorsair.Read(new(transport, 5, 20), voidProfile);
        Check(reading is { Level: 57, Charging: true, ChargingKnown: true, Status: State.Charging } &&
            reading.Model == voidProfile.Model, "Ignore queued and unrelated input and mask the microphone flag.");
        Check(transport.Commands is [var command] && command.Length == 20 &&
            command[0] == 0xC9 && command[1] == 0x64 && command.Skip(2).All(value => value == 0) &&
            HeadsetExpansionCorsair.AllowsOutput(command, 20), "Send one zero-padded Windows battery report.");
        Check(!HeadsetExpansionCorsair.AllowsOutput([0xC9, 0x66], 2) &&
            !HeadsetExpansionCorsair.AllowsOutput([0xC9, 0x64, 1], 3), "Do not send other queries or payloads.");

        Check(HeadsetExpansionCorsair.Decode(voidProfile, [0x64, 0, 96, 0xB1, 4]) is
            { Level: 96, Charging: false, ChargingKnown: true, Status: State.Full },
            "VOID full is an explicit status and does not force the percentage to 100.");
        Check(HeadsetExpansionCorsair.Decode(hsProfile, [0x64, 0, 96, 0xB1, 4]) is
            { Level: 96, Charging: false, ChargingKnown: false, Status: State.Online },
            "HS70 code 04 supplies a percentage without a confirmed charge state.");
        Check(HeadsetExpansionCorsair.Decode(voidProfile, [0x64, 0, 0, 0xB1, 2, 0, 0]) is
            { Level: 0, Charging: false, ChargingKnown: true, Status: State.Online },
            "An online, low battery at zero survives valid HID padding.");
        Check(HeadsetExpansionCorsair.Decode(voidProfile, [0x64, 0, 81, 0xB1, 0]) is { Level: -1, Status: State.Sleep } &&
            HeadsetExpansionCorsair.Decode(hsProfile, [0x64, 0, 81, 0x33, 1]) is { Level: -1, Status: State.Sleep },
            "Disconnected reports cannot publish an old percentage.");
        foreach (byte[] malformed in new byte[][]
        {
            [0x64, 0, 50, 0xB1], [0x65, 0, 50, 0xB1, 1], [0x64, 0x80, 50, 0xB1, 1],
            [0x64, 0, 101, 0xB1, 1], [0x64, 0, 50, 0x80, 1], [0x64, 0, 50, 0xB1, 6],
            [0x64, 0, 50, 0xB1, 1, 0xFF]
        })
            Check(HeadsetExpansionCorsair.Decode(voidProfile, malformed) == null, "Invalid input cannot publish a level.");

        HeadsetExpansionCorsair.ValidateReports(new() { InputIds = [0x64, 0x66], OutputIds = [0xC8, 0xC9] });
        try
        {
            HeadsetExpansionCorsair.ValidateReports(new() { InputIds = [0, 0x64], OutputIds = [0xC8] });
            throw new InvalidOperationException("An unnumbered collection passed descriptor validation.");
        }
        catch (InvalidDataException) { checks++; }

        InstanceScope.BeginScan();
        var receiver = Channel("own");
        var foreign = Channel("foreign");
        var ambiguous = Channel("other-collection");
        var wrongInterface = Channel("audio-interface", "00");
        var wrongUsage = Channel("other-usage", page: 0xFF00);
        var bluetooth = Channel("bluetooth");
        const string ownParent = @"USB\VID_1B1C&PID_0A14\SYNTHETIC_A";
        string instance = InstanceScope.Register(receiver.Path, [(ownParent, "usbccgp")]);
        InstanceScope.Register(ambiguous.Path, [(ownParent, "usbccgp")]);
        InstanceScope.Register(wrongInterface.Path, [(ownParent, "usbccgp")]);
        InstanceScope.Register(wrongUsage.Path, [(ownParent, "usbccgp")]);
        InstanceScope.Register(foreign.Path, [(@"USB\VID_1B1C&PID_0A14\SYNTHETIC_B", "usbccgp")]);
        InstanceScope.Register(bluetooth.Path, [(@"BTHENUM\SYNTHETIC", "BthEnum"), (ownParent, "usbccgp")]);
        Check(HeadsetExpansionCorsair.SelectChannel(instance, Vendor, VoidPro,
            [receiver, foreign, wrongInterface, wrongUsage, bluetooth]) == receiver,
            "Select the status collection of the exact physical USB receiver.");
        Check(HeadsetExpansionCorsair.SelectChannel(instance, Vendor, VoidPro, [receiver, ambiguous]) == null &&
            HeadsetExpansionCorsair.SelectChannel(instance, Vendor, VoidPro, [foreign, bluetooth]) == null,
            "Ambiguous interfaces and other devices cannot trigger a read.");

        var bucket = new HidDiscovery.Bucket { Vid = Vendor, Pid = VoidPro, InstanceId = instance, Product = "USB Headset" };
        var buckets = new Dictionary<string, HidDiscovery.Bucket> { [instance] = bucket };
        int queries = 0;
        Reading Query(ExtraDeviceRoutes.Route route, ushort vid, ushort pid, string product,
            IReadOnlyList<HidChannel> channels, BatteryReplay.Trace trace)
        {
            queries++;
            Check(route.Family == family && channels.Count == 1 &&
                HeadsetExpansionCorsair.SelectChannel(InstanceScope.Current, vid, pid, channels) == receiver,
                "Normal discovery scopes the known receiver before querying it.");
            return HeadsetExpansionCorsair.Decode(voidProfile, charging)!;
        }
        HidDiscovery.QueryExtraDevices(buckets, [receiver, foreign], false, null, Query);
        Check(bucket.ToDevice() is { Level: 57, Charging: true, Kind: DeviceKind.Headset, Transport: "2.4G" } device &&
            device.ConfirmedModel == voidProfile.Model, "Publish the named headset and battery through normal discovery.");
        HidDiscovery.QueryExtraDevices(buckets, [receiver, foreign], true, null, Query);
        Check(queries == 1 && bucket.ToDevice().Level == -1, "Safe mode sends no queries and clears the reading.");
        return checks;
    }

    private static HidChannel Channel(string instance, string mi = "03", ushort page = 0xFFC5) => new()
    {
        Path = $@"\\?\hid#vid_1b1c&pid_0a14&mi_{mi}#synthetic-{instance}",
        Vid = Vendor, Pid = VoidPro, UsagePage = page, Usage = 1, Input = 5, Output = 20
    };

    private sealed class Link(byte[] queued, params byte[][] replies) : ReferenceBatteryProtocol.ILink
    {
        private readonly Queue<byte[]> input = new([queued]);
        internal List<byte[]> Commands { get; } = new();
        public long Now { get; private set; }
        public byte[] Read(int timeoutMs)
        {
            Now += timeoutMs;
            return input.TryDequeue(out var data) ? data : null!;
        }
        public bool Write(byte[] request, int timeoutMs)
        {
            Commands.Add(request);
            foreach (var reply in replies) input.Enqueue(reply);
            return true;
        }
        public bool SetFeature(byte[] request) => throw new NotSupportedException();
        public byte[] GetFeature(byte reportId, int length) => throw new NotSupportedException();
        public void Delay(int milliseconds) => Now += milliseconds;
    }
}
