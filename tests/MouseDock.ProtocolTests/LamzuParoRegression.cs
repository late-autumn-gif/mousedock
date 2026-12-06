using MouseDock.Models;
using MouseDock.Services.Detection;
using Reading = MouseDock.Services.Detection.ReferenceBatteryProtocol.Reading;
using State = MouseDock.Services.Detection.ReferenceBatteryProtocol.State;

internal static class LamzuParoRegression
{
    internal static int Run()
    {
        int assertions = 0;
        void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
            assertions++;
        }

        const string family = LamzuParoBattery.Family;
        foreach (ushort pid in new ushort[] { 7, 0xD, 0xE })
        {
            var route = ExtraDeviceRoutes.Find(0x37B0, pid, "LAMZU");
            Check(DeviceRoutes.IsKnown(0x37B0, pid, "LAMZU") &&
                route is { Family: family, Kind: DeviceKind.Mouse } && route.Transport == (pid == 7 ? "USB" : "2.4G"),
                "Only supported Paro products get the matching wired or wireless route.");
        }
        foreach (ushort pid in new ushort[] { 1, 2, 3, 4, 8, 9, 0x10 })
            Check(ExtraDeviceRoutes.Find(0x37B0, pid, "LAMZU")?.Family != family,
                "Shared receivers, bootloaders and existing Inca profiles never enter the Paro route.");

        var channel = Channel("test#paro&mi_02#A");
        Check(VendorProtocol.MouseExpansionChannel(family, channel) &&
            VendorProtocol.MouseExpansionLayout(family, new(channel, new(), new(), new() { 0 }, 0)),
            "The Aurora Feature 00 collection admits only the expected report ID.");
        Check(!VendorProtocol.MouseExpansionChannel(family, Channel("test#paro&mi_00#A")) &&
            !VendorProtocol.MouseExpansionChannel(family, Channel("test#paro&mi_02#A", 64)) &&
            !VendorProtocol.MouseExpansionLayout(family, new(channel, new(), new(), new() { 1 }, 0)),
            "Wrong interface, Feature length and report ID cannot run the Paro query.");

        byte[] pairedParo = Reply(0x8B, [2, 1, 0x37, 0xB0, 0, 7]);
        byte[] pairedInca = Reply(0x8B, [2, 1, 0x37, 0xB0, 0, 9]);
        byte[] first = Reply(0x83, [0, 64]);
        byte[] latest = Reply(0x83, [1, 65]);
        Check(Read(0xD, out var commands, pairedParo, first, latest[1..], pairedParo[1..]) is
            { Model: LamzuParoBattery.Model, Level: 65, Status: State.Charging, ChargingKnown: true },
            "Wireless reading returns the second validated sample and accepts either report-ID layout.");
        Check(commands.Count == 4 && commands.All(bytes => bytes.Length == 65 && bytes[0] == 0) &&
            commands[0].SequenceEqual(commands[3]) && commands[1].SequenceEqual(commands[2]) &&
            commands[0].AsSpan(1, 7).SequenceEqual(new byte[] { 0, 0, 1, 6, 0, 0x8B, 2 }) &&
            commands[1].AsSpan(1, 7).SequenceEqual(new byte[] { 0, 0, 2, 2, 0, 0x83, 0 }),
            "Only the stock read-only pairing and battery transactions are sent.");
        Check(Read(7, out commands, latest, first) is { Level: 64, Charging: false, ChargingKnown: true } &&
            commands.Count == 2 && commands.All(bytes => bytes[6] == 0x83),
            "Direct USB does not need a receiver pairing query.");
        Check(Read(0xE, out commands, pairedInca).Level == -1 && commands.Count == 1,
            "An 8K receiver paired to Inca cannot produce a Paro battery.");
        Check(Read(0xE, out _, pairedParo, first, latest, pairedInca).Level == -1,
            "A pairing change invalidates the in-flight battery result.");
        Check(Read(0xE, out _, pairedParo, first, Reply(0x83, [1, 0])) is
            { Level: -1, Status: State.Sleep, ChargingKnown: false }, "Zero from a sleeping wireless link cannot show charging or a fabricated percentage.");
        Check(Read(7, out _, first, Reply(0x83, [0, 0])).Level == -1,
            "An ambiguous response over USB cannot masquerade as a zero-percent reading.");
        foreach (var invalid in new[] { latest[..63], Reply(0x83, [0, 101]), Reply(0x83, [2, 60]),
            Reply(0x83, [0, 42, 1]), Reply(0x85, [1, 65]), new byte[65] })
            Check(Read(0xD, out _, pairedParo, first, invalid, pairedParo).Level == -1,
                "Malformed second sample cannot reuse the first percentage.");

        InstanceScope.BeginScan();
        string instance = InstanceScope.Register(channel.Path, [(@"USB\VID_37B0&PID_000D\SYNTHETIC_A", "usbccgp")]);
        var sibling = Channel("test#paro&mi_02#B");
        InstanceScope.Register(sibling.Path, [(@"USB\VID_37B0&PID_000D\SYNTHETIC_B", "usbccgp")]);
        var bucket = new HidDiscovery.Bucket { Vid = 0x37B0, Pid = 0x000D, Product = "LAMZU PARO 1K Receiver", InstanceId = instance };
        var buckets = new Dictionary<string, HidDiscovery.Bucket> { [instance] = bucket };
        int calls = 0;
        Reading Query(ExtraDeviceRoutes.Route route, ushort vid, ushort pid, string product,
            IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels, BatteryReplay.Trace trace)
        {
            calls++;
            Check(channels.Count == 1 && channels[0].Path == channel.Path && !InstanceScope.Allows(sibling.Path),
                "Wireless queries only read the current physical receiver.");
            return Read(pid, out _, pairedParo, first, latest, pairedParo);
        }

        HidDiscovery.QueryExtraDevices(buckets, [channel, sibling], false, null, Query);
        var device = bucket.ToDevice();
        Check(calls == 1 && device.Level == 65 && device.Kind == DeviceKind.Mouse &&
            device.Name == LamzuParoBattery.Model && device.Transport == "2.4G", "Discovery publishes the qualified Paro reading.");
        HidDiscovery.QueryExtraDevices(buckets, [channel, sibling], true, null, Query);
        HidDiscovery.QueryExtraDevices(buckets, [sibling], false, null, Query);
        Check(calls == 1 && bucket.ToDevice().Level == -1, "Safe mode and a sibling-only channel do not query the device.");
        return assertions;
    }

    private static HidDiscovery.VendorCollectionInfo Channel(string path, ushort feature = 65) =>
        new() { Path = path, Vid = 0x37B0, Pid = 0x000D, UsagePage = 0xFFFF, Usage = 0, Feature = feature };

    private static Reading Read(ushort pid, out List<byte[]> commands, params byte[][] replies)
    {
        var requests = new List<byte[]>();
        var result = LamzuParoBattery.Read(pid, (request, accepts, _, _) =>
        {
            int index = requests.Count;
            requests.Add(request);
            return index < replies.Length && accepts(replies[index]) ? replies[index] : null!;
        });
        commands = requests;
        return result;
    }

    private static byte[] Reply(byte command, byte[] payload)
    {
        var result = new byte[65];
        result[1] = 0xA1;
        result[4] = (byte)payload.Length;
        result[6] = command;
        payload.CopyTo(result, 7);
        return result;
    }
}
