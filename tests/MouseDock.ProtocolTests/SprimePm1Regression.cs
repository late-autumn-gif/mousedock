using MouseDock.Models;
using MouseDock.Services.Detection;
using Reading = MouseDock.Services.Detection.ReferenceBatteryProtocol.Reading;
using State = MouseDock.Services.Detection.ReferenceBatteryProtocol.State;

internal static class SprimePm1Regression
{
    internal static int Run()
    {
        int assertions = 0;
        void Check(bool condition, string description)
        {
            if (!condition) throw new InvalidOperationException(description);
            assertions++;
        }

        const string family = SprimePm1Battery.Family;
        const string receiver = "Wireless Receiver";
        Check(DeviceRoutes.IsKnown(0x1915, 0xAC1C, receiver) &&
            ExtraDeviceRoutes.Find(0x1915, 0xAC1C, receiver) is
                { Family: family, Kind: DeviceKind.Mouse, Transport: "2.4G" },
            "The PM1 receiver enters normal 2.4 GHz mouse discovery.");
        foreach (ushort pid in new ushort[] { 0xAC0B, 0xAC11, 0xAC12, 0xAC13, 0xAD8C, 0xAE1C })
            Check(ExtraDeviceRoutes.Find(0x1915, pid, receiver)?.Family != family,
                "Other PM1 transports, the bootloader, and the Sora receiver stay outside this route.");

        var channel = Channel("test#pm1#A", 0xFFA0, 32);
        var combinedChannel = Channel("test#pm1#combined", 0xFFA0, 704);
        Check(VendorProtocol.MouseExpansionChannel(family, channel) &&
            VendorProtocol.MouseExpansionLayout(family, new(channel, new(), new(), new() { 5 }, 0)),
            "The PM1 Feature 05 collection accepts the 32-byte layout.");
        Check(VendorProtocol.MouseExpansionChannel(family, combinedChannel) &&
            VendorProtocol.MouseExpansionLayout(family, new(combinedChannel, new(), new(), new() { 4, 5 }, 0)),
            "The collection may share its space with the vendor's larger Feature 04 report.");
        Check(!VendorProtocol.MouseExpansionChannel(family, Channel("test#pm1#other", 1, 32)) &&
            !VendorProtocol.MouseExpansionChannel(family, Channel("test#pm1#short", 0xFFA0, 31)) &&
            !VendorProtocol.MouseExpansionLayout(family, new(combinedChannel, new(), new(), new() { 4 }, 0)),
            "The wrong usage, length or report ID cannot send a PM1 query.");

        foreach (int length in new[] { 32, 704 })
        {
            byte[] identity = Reply(length, 0x22, 0x11, 0xAC);
            var link = new Link(identity, Reply(length, 0x15, 67, 1), identity);
            Check(SprimePm1Battery.Read(link, length) is
                { Level: 67, Charging: true, ChargingKnown: true, Status: State.Charging, Model: "Sprime PM1" },
                "A matching paired product and online status report the device's battery and charging state.");
            Check(link.Commands.Count == 3 &&
                link.Commands[0].SequenceEqual(Request(length, 0x22, 0x16)) &&
                link.Commands[1].SequenceEqual(Request(length, 0x15, 0)) &&
                link.Commands[2].SequenceEqual(link.Commands[0]),
                "Discovery sends only the read-only product and battery queries, padded for Windows HID.");
        }

        byte[] product = Reply(32, 0x22, 0x11, 0xAC);
        var otherProduct = new Link(Reply(32, 0x22, 0x11, 0xAE));
        Check(SprimePm1Battery.Read(otherProduct, 32).Level == -1 && otherProduct.Commands.Count == 1,
            "A foreign paired product stops the read before requesting battery.");
        Check(SprimePm1Battery.Read(new Link(product, Reply(32, 0x15, 98, 1, 1), product), 32) is
            { Level: 100, Status: State.Full, Charging: false }, "The explicit full flag wins over active charging.");
        Check(SprimePm1Battery.Read(new Link(product, Reply(32, 0x15, 0, 0), product), 32) is
            { Level: 0, Status: State.Online, Charging: false }, "A confirmed online 0% remains a real reading.");
        Check(SprimePm1Battery.Read(new Link(product, Reply(32, 0x15, 67, 1, 0, 0)), 32) is
            { Level: -1, Status: State.Sleep, ChargingKnown: false }, "Offline status cannot reuse the receiver's old battery.");
        Check(SprimePm1Battery.Read(new Link(product, Reply(32, 0x15, 67), Reply(32, 0x22, 0x12, 0xAC)), 32).Level == -1,
            "A pairing change invalidates the battery result.");
        foreach (byte[] invalid in new[]
        {
            Request(32, 0x15, 0), Reply(31, 0x15, 67), Reply(32, 0x14, 67),
            Reply(32, 0x15, 101), Reply(32, 0x15, 67, 2), Reply(32, 0x15, 67, 0, 2),
            Reply(32, 0x15, 67, 0, 0, 2)
        })
            Check(SprimePm1Battery.Read(new Link(product, invalid, product), 32).Level == -1,
                "Malformed, out-of-range, and echoed replies cannot generate a reading.");

        InstanceScope.BeginScan();
        string instance = InstanceScope.Register(channel.Path, [(@"USB\VID_1915&PID_AC1C\SYNTHETIC_A", "usbccgp")]);
        var sibling = Channel("test#pm1#B", 0xFFA0, 32);
        InstanceScope.Register(sibling.Path, [(@"USB\VID_1915&PID_AC1C\SYNTHETIC_B", "usbccgp")]);
        var bucket = new HidDiscovery.Bucket { Vid = 0x1915, Pid = 0xAC1C, Product = receiver, InstanceId = instance };
        var buckets = new Dictionary<string, HidDiscovery.Bucket> { [instance] = bucket };
        int calls = 0;
        Reading Query(ExtraDeviceRoutes.Route route, ushort vid, ushort pid, string name,
            IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels, BatteryReplay.Trace trace)
        {
            calls++;
            Check(route.Family == family && channels.Count == 1 &&
                InstanceScope.Allows(channel.Path) && !InstanceScope.Allows(sibling.Path),
                "The receiver may read only its own collection.");
            return SprimePm1Battery.Read(new Link(product, Reply(32, 0x15, 67), product), 32, trace);
        }
        HidDiscovery.QueryExtraDevices(buckets, [channel, sibling], false, null, Query);
        var device = bucket.ToDevice();
        Check(calls == 1 && device.Level == 67 && device.ConfirmedModel == "Sprime PM1" &&
            device.Kind == DeviceKind.Mouse && device.Transport == "2.4G", "Normal discovery publishes the PM1 reading.");
        HidDiscovery.QueryExtraDevices(buckets, [channel, sibling], true, null, Query);
        HidDiscovery.QueryExtraDevices(buckets, [sibling], false, null, Query);
        device = bucket.ToDevice();
        Check(calls == 1 && device.Level == -1 && device.Name == "Sprime PM1 接收器" &&
            device.ConfirmedModel == "", "Safe mode and a foreign collection leave only the receiver identified.");
        return assertions;
    }

    private static HidDiscovery.VendorCollectionInfo Channel(string path, ushort page, ushort feature) =>
        new() { Path = path, Vid = 0x1915, Pid = 0xAC1C, UsagePage = page, Usage = 1, Feature = feature };

    private static byte[] Request(int length, byte command, byte selector)
    {
        var bytes = new byte[length];
        new byte[] { 5, command, 0, 0, 1, 0, 0, selector }.CopyTo(bytes, 0);
        return bytes;
    }

    private static byte[] Reply(int length, byte command, byte value, byte flag = 0, byte full = 0, byte online = 1)
    {
        var bytes = new byte[length];
        bytes[0] = 5;
        bytes[1] = command;
        new byte[] { value, flag, full, online }.CopyTo(bytes, 9);
        return bytes;
    }

    private sealed class Link(params byte[][] replies) : ReferenceBatteryProtocol.ILink
    {
        private readonly Queue<byte[]> responses = new(replies);
        internal List<byte[]> Commands { get; } = new();
        public long Now => 0;
        public byte[] Read(int timeoutMs) => throw new NotSupportedException();
        public bool Write(byte[] request, int timeoutMs) => throw new NotSupportedException();
        public bool SetFeature(byte[] request) { Commands.Add(request); return true; }
        public byte[] GetFeature(byte reportId, int length) => responses.TryDequeue(out var response) ? response : null!;
        public void Delay(int milliseconds) { }
    }
}
