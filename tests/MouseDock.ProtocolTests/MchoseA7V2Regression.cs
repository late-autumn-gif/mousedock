using MouseDock.Services.Detection;

internal static class MchoseA7V2Regression
{
    public static int Run()
    {
        int count = 0;
        void Check(bool condition, string message)
        {
            count++;
            if (!condition) throw new Exception(message);
        }

        // Synthetic fixture from the official mouseDeviceReadParser layout, not a device capture.
        byte[] Response(int level = 42, byte charge = 0, ushort model = 0x4021, byte connection = 9)
        {
            var body = new byte[19];
            body[0] = 0x37; body[1] = 0x38;
            body[2] = (byte)model; body[3] = (byte)(model >> 8);
            body[8] = connection; body[9] = (byte)level; body[10] = charge;
            return new byte[] { 0x11, 0xF9 }.Concat(body.Select(b => (byte)(b ^ 0xFF))).ToArray();
        }
        bool Parse(byte[] response, out int level, out bool charging) =>
            VendorProtocol.TryParseMchoseLegacy(response, 0x3837, 0x100B, out level, out charging);

        Check(Parse(Response(), out int value, out bool charge) && value == 42 && !charge,
            "A7 V2 Ultra+ receiver must accept its official 4021 model battery response");
        foreach (int level in new[] { 0, 1, 85, 99, 100 })
            Check(Parse(Response(level), out value, out charge) && value == level && !charge,
                $"A7 V2 preserves exact battery {level} without inferring charge");
        Check(Parse(Response(charge: 1), out value, out charge) && value == 42 && charge,
            "A7 V2 propagates the official charging flag");
        Check(!Parse(Response(101), out _, out _), "A7 V2 rejects out-of-range battery");
        Check(!Parse(Response(255), out _, out _), "A7 V2 rejects unknown battery sentinel");
        Check(!Parse(Response(charge: 2), out _, out _), "A7 V2 rejects unverified charging states");
        Check(!Parse(Response(model: 0x4033), out _, out _), "A7 V2 rejects A7 V3 identity");
        Check(!Parse(Response(model: 0x4022), out _, out _), "A7 V2 rejects another paired model");
        Check(!Parse(Response(connection: 1), out _, out _), "A7 V2 sleeping response is not live battery");
        foreach (byte connection in new byte[] { 0, 2, 8, 10, 15, 255 })
            Check(!Parse(Response(connection: connection), out _, out _),
                $"A7 V2 receiver rejects unverified or offline connection state {connection}");
        Check(Parse(Response(connection: 0x19), out value, out _) && value == 42,
            "Reserved high bits do not change the verified wireless-online state");
        Check(!Parse(new byte[21], out _, out _), "Empty A7 V2 data is not zero battery");
        Check(!Parse(new byte[] { 0x11, 0xF9 }.Concat(Enumerable.Repeat((byte)0xFF, 19)).ToArray(), out _, out _),
            "A7 V2 query echo is not zero battery");
        var wrongVendor = Response(); wrongVendor[2] ^= 1;
        Check(!Parse(wrongVendor, out _, out _), "A7 V2 rejects cross-vendor responses");
        foreach (int length in new[] { 0, 12, 20 })
            Check(!Parse(Response()[..length], out _, out _), $"A7 V2 rejects truncated response {length}");
        var wrongCommand = Response(); wrongCommand[1] = 0xFB;
        Check(!Parse(wrongCommand, out _, out _), "A7 V2 rejects a different feature command");
        Check(!VendorProtocol.TryParseMchoseLegacy(Response(), 0x3837, 0x1015, out _, out _),
            "K87 must never be dispatched to the A7 V2 mouse reader");
        Check(!VendorProtocol.TryParseMchoseModern(new byte[64], 0x3837, 0x100B, out _, out _),
            "A7 V2 must not use the A7 V3 protocol");
        Check(!Parse(Response().Concat(new byte[44]).ToArray(), out _, out _),
            "Collection maximum length must not replace report 11's actual length");
        Check(VendorProtocol.BuildMchoseA7V2Request().SequenceEqual(
            new byte[] { 0x11, 0xF9 }.Concat(Enumerable.Repeat((byte)0xFF, 19))),
            "A7 V2 query must match the official 21-byte read-only device-info request");
        var node = new HidProbe.Node
        {
            Vid = 0x3837, Pid = 0x100B, Product = "MCHOSE A7 V2 Ultra+",
            Caps = new HidProbe.HIDP_CAPS { UsagePage = 0xFF01, Usage = 1,
                InputReportByteLength = 65, OutputReportByteLength = 65, FeatureReportByteLength = 65 }
        };
        Check(VendorProtocol.IsMchoseA7V2Interface(node), "A7 V2 accepts its verified query collection");
        node.Caps.UsagePage = 0xFF0B;
        Check(!VendorProtocol.IsMchoseA7V2Interface(node), "A7 V2 must not query its other vendor collection");
        node.Caps.UsagePage = 0xFF01; node.Caps.Usage = 2;
        Check(!VendorProtocol.IsMchoseA7V2Interface(node), "A7 V2 rejects a different collection usage");
        node.Caps.Usage = 1; node.Caps.FeatureReportByteLength = 64;
        Check(!VendorProtocol.IsMchoseA7V2Interface(node), "A7 V2 rejects the modern report descriptor");
        node.Caps.FeatureReportByteLength = 65; node.Product = "MCHOSE A7 V2 Pro";
        Check(!VendorProtocol.IsMchoseA7V2Interface(node), "Shared receiver PID must not authorize another model");
        node.Product = "MCHOSE A7 V2 Ultra+"; node.Pid = 0x1015;
        Check(!VendorProtocol.IsMchoseA7V2Interface(node), "A7 V2 reader rejects the K87 receiver");

        // 本机 3837:100A + "MCHOSE A7 V2 Pro" 实测：型号 4018，电量 83%，FF01/0001 65/65/65。
        byte[] ProResponse(int level = 83)
        {
            var body = new byte[19];
            body[0] = 0x37; body[1] = 0x38; body[2] = 0x18; body[3] = 0x40;
            body[8] = 9; body[9] = (byte)level; body[10] = 0;
            return new byte[] { 0x11, 0xF9 }.Concat(body.Select(b => (byte)(b ^ 0xFF))).ToArray();
        }
        Check(VendorProtocol.TryParseMchoseLegacy(ProResponse(), 0x3837, 0x100A, out int proLevel, out bool proCharging) &&
            proLevel == 83 && !proCharging,
            "A7 V2 Pro receiver accepts its measured 4018 model response");
        Check(!VendorProtocol.TryParseMchoseLegacy(ProResponse(), 0x3837, 0x100B, out _, out _),
            "A7 V2 Ultra+ must not accept the Pro model identity");
        Check(!VendorProtocol.TryParseMchoseLegacy(Response(), 0x3837, 0x100A, out _, out _),
            "A7 V2 Pro must not accept the Ultra+ model identity");
        Check(VendorProtocol.MchoseA7V2ModelName(0x100A) == "MCHOSE A7 V2 Pro" &&
            VendorProtocol.MchoseA7V2ModelName(0x100B) == "MCHOSE A7 V2 Ultra+",
            "A7 V2 model names follow the receiver PID");
        var proNode = new HidProbe.Node
        {
            Vid = 0x3837, Pid = 0x100A, Product = "MCHOSE A7 V2 Pro",
            Caps = new HidProbe.HIDP_CAPS { UsagePage = 0xFF01, Usage = 1,
                InputReportByteLength = 65, OutputReportByteLength = 65, FeatureReportByteLength = 65 }
        };
        Check(VendorProtocol.IsMchoseA7V2Interface(proNode), "A7 V2 Pro accepts its FF01 query collection");
        proNode.Product = "MCHOSE A7 V2 Ultra+";
        Check(!VendorProtocol.IsMchoseA7V2Interface(proNode), "A7 V2 Pro must not accept the Ultra+ name on its PID");

        // 2026-11-12: USB 3837:4021 FF01/0001, live 11/F9 response while charging.
        var wiredCapture = Convert.FromHexString("11F9C8C7DEBFFAD1FBFCFF9CFE9CFFFFFFFFFFFFFF");
        Check(VendorProtocol.TryParseMchoseLegacy(wiredCapture, 0x3837, 0x4021, out value, out charge) &&
            value == 99 && charge, "Wired A7 V2 Ultra+ accepts its captured 99% charging response");
        var wiredFullCapture = Convert.FromHexString("11F9C8C7DEBFFAD1FBFCFF9BFD9BFFFFFFFFFFFFFF");
        Check(VendorProtocol.TryParseMchoseLegacy(wiredFullCapture, 0x3837, 0x4021, out value, out charge) &&
            value == 100 && !charge, "Wired A7 V2 accepts its captured transition to 100% with status 2");
        Check(!VendorProtocol.TryParseMchoseLegacy(wiredFullCapture, 0x3837, 0x100B, out _, out _),
            "The wired full-battery response does not relax receiver validation");
        foreach (byte flag in new byte[] { 3, 255 })
            Check(!VendorProtocol.TryParseMchoseLegacy(Response(100, flag, connection: 0),
                0x3837, 0x4021, out _, out _), "A real 100% level must not authorize unknown charging states");
        foreach (int percent in new[] { 42, 43, 99, 100 })
            Check(VendorProtocol.TryParseMchoseLegacy(Response(percent, 1, connection: 0),
                    0x3837, 0x4021, out value, out charge) && value == percent && charge,
                $"Wired charging reports {percent}% without retaining the first reading or forcing 100%");
        Check(VendorProtocol.TryParseMchoseLegacy(Response(0, 0, connection: 0),
                0x3837, 0x4021, out value, out charge) && value == 0 && !charge,
            "Wired A7 V2 preserves a real empty battery independently from the charging flag");
        foreach (byte connection in new byte[] { 1, 2, 8, 9, 15 })
            Check(!VendorProtocol.TryParseMchoseLegacy(Response(connection: connection),
                    0x3837, 0x4021, out _, out _), "Wired A7 V2 must not accept receiver/offline connection states");
        Check(!VendorProtocol.TryParseMchoseLegacy(Response(model: 0x4018, connection: 0),
                0x3837, 0x4021, out _, out _), "Wired Ultra+ must not accept a Pro model response");
        Check(!VendorProtocol.TryParseMchoseLegacy(Response(101, 1, connection: 0),
                0x3837, 0x4021, out _, out _), "Wired A7 V2 rejects invalid battery percentages");
        Check(!VendorProtocol.TryParseMchoseLegacy(Response(charge: 2, connection: 0),
                0x3837, 0x4021, out _, out _), "Wired A7 V2 rejects unverified charge flags");
        Check(!Parse(wiredCapture, out _, out _),
            "A receiver must not mistake the wired response for a live wireless reading");
        node.Pid = 0x4021;
        Check(VendorProtocol.IsMchoseA7V2Interface(node), "Wired A7 V2 uses only its verified 65-byte FF01 collection");
        node.Product = "MCHOSE A7 V2 Pro";
        Check(!VendorProtocol.IsMchoseA7V2Interface(node), "Wired Ultra+ rejects another product identity");
        Check(!DeviceRoutes.IsKnown(0x3837, 0x4022, "MCHOSE A7 V2 Ultra+"),
            "Adjacent wired model IDs are not enabled by inference");
        Check(DeviceRoutes.IsKnown(0x3837, 0x4021, "MCHOSE A7 V2 Ultra+"),
            "Wired A7 V2 battery queries are reachable from discovery");
        var route = DeviceRoutes.Find(0x3837, 0x4021, "MCHOSE A7 V2 Ultra+");
        Check(route?.Transport == "有线" && route.Kind == MouseDock.Models.DeviceKind.Mouse,
            "Wired A7 V2 must not be presented as a 2.4G receiver");
        var wiredDevice = new HidDiscovery.Bucket
        {
            Vid = 0x3837, Pid = 0x4021, Product = "MCHOSE A7 V2 Ultra+",
            Kind = MouseDock.Models.DeviceKind.Mouse, Battery = 99, Charging = true
        }.ToDevice();
        Check(wiredDevice != null && wiredDevice.Level == 99 && wiredDevice.Charging &&
            wiredDevice.Transport == "有线" && !wiredDevice.IsStale,
            "Discovery presents the live wired battery and charging flag without replacing the percentage");
        // 公开的 A7 V2 Ultra+ 1600 DPI 配置头。其余档位、异常和 Pro 版本为合成变体。
        var raw = new byte[65];
        raw[0] = 0x12;
        raw[1] = 0x98;
        Convert.FromHexString("00302000400620034006800C001910A401800000")
            .Select(b => (byte)~b).ToArray().CopyTo(raw, 2);
        byte[] Reply(byte[] tx)
        {
            Check(tx.Length == 65 && tx[0] == 0x12 && tx[1] == 0x98 && tx.Skip(2).All(b => b == 255),
                "A7 V2 uses inverted config read");
            return raw.ToArray();
        }
        Check(MchoseDpiProtocol.ReadA7V2(0x100B, Reply).Dpi == 1600, "A7 V2 public config");
        raw[18] = 250;
        raw[3] = 0xCE;
        raw[4] = 0xDC;
        Check(MchoseDpiProtocol.ReadA7V2(0x100A, Reply).Dpi == 3200 &&
            MchoseDpiProtocol.ReadA7V2(0x4021, Reply).Dpi == 800, "A7 Pro wireless and Ultra+ wired indexes");
        int reads = 0;
        Check(MchoseDpiProtocol.ReadA7V2(0x100A, tx => { raw[4] ^= 1; reads++; return Reply(tx); }).Dpi < 0 &&
            reads == 3, "unstable config never promoted");
        raw[18] = 249;
        Check(MchoseDpiProtocol.ReadA7V2(0x100A, Reply).Dpi < 0 &&
            MchoseDpiProtocol.ReadA7V2(0x100B, Reply).Dpi > 0, "A7 Pro rejects 42000 DPI");
        Check(MchoseDpiProtocol.ReadA7V2(0x101D, _ => throw new Exception()).Dpi < 0 &&
            MchoseDpiProtocol.ReadA7V2(0x100B, _ => raw[..64]).Dpi < 0 &&
            MchoseDpiProtocol.ReadA7V2(0x100B, tx => tx).Dpi < 0, "wrong receiver, short and echo");
        for (int pct = 0; pct <= 100; pct++)
            Check(VendorProtocol.TryParseMchoseLegacy(Response(pct, 1, 0x4018), 0x3837, 0x100A,
                out int actual, out bool active) && active && actual == pct, "A7 V2 Pro charging percentage");
        return count;
    }
}
