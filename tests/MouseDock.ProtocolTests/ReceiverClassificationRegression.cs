using MouseDock.Models;
using MouseDock.Services.Detection;

internal static class ReceiverClassificationRegression
{
    public static int Run()
    {
        int assertions = 0;
        void Check(bool condition, string message)
        {
            assertions++;
            if (!condition) throw new Exception(message);
        }

        DetectedDevice Classify(string product, int mouseCount, int keyboardCount,
            ushort vid = 0x1234, ushort pid = 0x5678, int controllerCount = 0)
        {
            // Synthetic composite descriptors, not a capture of the reported device.
            var bucket = new HidDiscovery.Bucket { Vid = vid, Pid = pid, Product = product };
            foreach (ushort usage in Enumerable.Repeat((ushort)2, mouseCount)
                .Concat(Enumerable.Repeat((ushort)6, keyboardCount))
                .Concat(Enumerable.Repeat((ushort)5, controllerCount)))
            {
                if (!HidDiscovery.TryDeviceKind(vid, pid, 1, usage, out var kind))
                    throw new Exception("Fixture must contain standard input collections.");
                bucket.Counts[kind] = bucket.Counts.GetValueOrDefault(kind) + 1;
                if (UsageMap.Priority(kind) > UsageMap.Priority(bucket.Kind)) bucket.Kind = kind;
            }
            return bucket.ToDevice();
        }

        foreach (string product in new[] { "8K Receiver", "4K Receiver", "Gaming Mouse 8K Receiver",
                     "Wireless mouse -8K NANO dongle", "8K Keyboard Receiver", "无线鼠标4K接收器" })
        {
            Check(Classify(product, 1, 3) == null && Classify(product, 1, 0) == null &&
                Classify(product, 0, 2) == null, $"{product}: only enumerated as receiver without a confirmed device");
        }
        Check(Classify("Wireless Receiver", 1, 3) is { Kind: DeviceKind.Mouse, Transport: "2.4G", Level: -1 },
            "receiver without a generic 4K or 8K name keeps existing classification");
        foreach (ushort pid in new ushort[] { 0x0005, 0x1001, 0x1002, 0x2001, 0x2002 })
            Check(Classify("VAXEE Wireless Receiver", 1, 3, 0x3057, pid) == null &&
                Classify("VAXEE", 1, 0, 0x3057, pid) == null,
                "A shared VAXEE receiver is not a confirmed mouse, even with a vendor name");
        foreach (string product in new[] { "Keychron Receiver", "F87 Receiver", "87 Pro Receiver" })
            Check(Classify(product, 1, 3).Kind == DeviceKind.Keyboard,
                $"{product}: explicit keyboard identity keeps precedence");
        Check(Classify("Wireless Receiver", 1, 3, 0x391D, 0x2A05).Kind == DeviceKind.Keyboard,
            "Verified Neon75 keyboard identity overrides generic receiver priority");
        foreach (ushort pid in new ushort[] { 0x1C2D, 0x1C37, 0x1C45 })
        {
            var gamma = Classify("EXXGamma75", 1, 1, 0x1CA6, pid);
            Check(gamma.Kind == DeviceKind.Keyboard && gamma.Name == "EXX 伽马 75" && gamma.Level == -1,
                "Gamma 75 displays the keyboard identity with unknown battery");
            Check(!DeviceRoutes.IsKnown(0x1CA6, pid, "EXXGamma75") &&
                DeviceRoutes.Find(0x1CA6, pid, "EXXGamma75 Bootloader") == null,
                "Shared IDs require the full product name and never authorize a vendor query");
        }
        Check(Classify("Wireless Receiver", 1, 3, 0x046D, 0xC52B).Kind == DeviceKind.Keyboard,
            "Known shared Logitech receiver policy is preserved");
        Check(Classify("Gamepad Receiver", 0, 1, controllerCount: 2).Kind == DeviceKind.Controller,
            "Composite controller with auxiliary keyboard keeps existing classification");
        Check(Classify("Gamepad Receiver", 1, 1, controllerCount: 3).Kind == DeviceKind.Controller,
            "Controller collections must not be classified by the mouse-keyboard receiver rule");
        return assertions;
    }
}
