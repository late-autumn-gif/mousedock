using MouseDock.Models;
using MouseDock.Services.Detection;

internal static class VxeR1SePlusRegression
{
    internal static int Run()
    {
        int assertions = 0;
        void Check(bool ok, string description)
        {
            if (!ok) throw new InvalidOperationException(description);
            assertions++;
        }

        Check(ExtraDeviceRoutes.Find(0x373B, 0x1085, "ATK 1K Receiver") is
            { Kind: DeviceKind.Mouse, Transport: "2.4G" }, "The 373B:1085 COMPX receiver must enter mouse discovery.");
        Check(ExtraDeviceRoutes.Find(0x3554, 0xF58E, "2.4G Receiver") is
            { Kind: DeviceKind.Mouse, Family: "compx" }, "The existing 3554:F58E COMPX reader remains available.");
        var channel = new HidDiscovery.VendorCollectionInfo
        { Vid = 0x373B, Pid = 0x1085, UsagePage = 0xFF02, Usage = 2, Input = 17, Output = 17 };
        Check(VendorProtocol.MouseExpansionChannel("vxe-r1se-plus", channel) &&
            VendorProtocol.MouseExpansionLayout("vxe-r1se-plus", new(channel, new() { 8 }, new() { 8 }, new(), 0)),
            "The observed COMPX collection uses report 08 in both directions.");
        Check(!VendorProtocol.MouseExpansionLayout("vxe-r1se-plus", new(channel, new() { 8 }, new() { 4 }, new(), 0)),
            "A different output report cannot get the R1 SE+ query.");

        var r1 = Reply("0810000000020220");
        var r1Se = Reply("081000000002021E");
        var first = Reply("08040000000442000F00");
        var second = Reply("08040000000443011000");
        Check(Read(out var commands, r1, first, second, r1) is { Model: "VXE R1 SE+", Level: 67, Charging: true },
            "R1 SE+ displays the current COMPX percentage and charging state.");
        Check(commands.SequenceEqual(new byte[] { 0x10, 0x04, 0x04, 0x10 }),
            "R1 SE+ uses only read-only model and battery queries.");
        Check(Read(out commands, r1Se).Level < 0 && commands.Count == 1,
            "R1 SE does not match the R1 SE+ route.");
        Check(Read(out _, r1, first, second, r1Se).Level < 0, "A pairing change invalidates the mouse percentage.");
        Check(Read(out _, r1, first, new byte[17], r1).Level < 0,
            "A missing second battery reply cannot reuse the earlier percentage.");
        return assertions;
    }

    private static ReferenceBatteryProtocol.Reading Read(out List<byte> commands, params byte[][] replies)
    {
        var sent = new List<byte>();
        var reading = VendorProtocol.ReadVxeR1SePlus((request, accept, _) =>
        {
            int index = sent.Count;
            sent.Add(request[1]);
            return index < replies.Length && accept(replies[index]) ? replies[index] : null!;
        });
        commands = sent;
        return reading;
    }

    private static byte[] Reply(string hex)
    {
        var result = new byte[17];
        Convert.FromHexString(hex).CopyTo(result, 0);
        result[^1] = unchecked((byte)(0x55 - result.Sum(value => value)));
        return result;
    }
}
