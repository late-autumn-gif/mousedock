using System.IO;
using MouseDock.Models;
using MouseDock.Services.Detection;

internal static class K87ByRegression
{
    internal static int Run()
    {
        int assertions = 0;
        void Check(bool ok, string description)
        {
            if (!ok) throw new InvalidOperationException(description);
            assertions++;
        }

        const string product = "MCHOSE 2.4G Wireless";
        var route = ExtraDeviceRoutes.Find(0x05AC, 0x024F, product);
        Check(route is { Kind: DeviceKind.Keyboard, Transport: "2.4G" },
            "The reported K87 receiver should enter keyboard discovery.");
        var profile = KeyboardExpansionProfiles.Find(0x05AC, 0x024F, product)
            ?? throw new InvalidOperationException("K87 receiver profile missing.");
        var channel = new HidDiscovery.VendorCollectionInfo
        {
            Vid = 0x05AC, Pid = 0x024F, Product = product,
            Path = "hid#vid_05ac&pid_024f&mi_01&col01#test",
            UsagePage = 0xFF02, Usage = 2, Input = 20, Output = 20
        };
        Check(profile.Matches(channel) && profile.RevisionAllowed(0x3000, product),
            "The reported vendor collection and revision should be approved.");
        Check(!profile.RevisionAllowed(0x3001, product), "Other revisions are not approved by this report.");
        channel.Feature = 8;
        Check(!profile.Matches(channel), "The battery channel must have no Feature report.");
        channel.Feature = 0;
        channel.Path = "hid#vid_05ac&pid_024f&mi_01&col02#test";
        Check(!profile.Matches(channel), "Sibling collections must not acquire the K87 reader.");
        channel.Path = "hid#vid_05ac&pid_024f&mi_01&col01#test";
        bool idsRejected = false;
        try { profile.ValidateIds(channel, new() { 19, 20 }, new() { 19 }, new(), out _, out _, out _); }
        catch (InvalidDataException) { idsRejected = true; }
        Check(idsRejected, "Ambiguous report IDs are rejected.");

        const string identityRequest = "1305010000000000000000000000000000000019";
        const string batteryRequest = "134A01000000000000000000000000000000005E";
        var identity = Reply("13050100030000000135");
        var first = Reply("134A0100024700");
        var second = Reply("134A0100024810");
        var link = new Link(identity, first, second, identity);
        var trace = new BatteryReplay.Trace();
        var result = KeyboardExpansionProfiles.Read(profile, new(link, 20, 20, 0, 19, 19, 0, 0x3000, trace));
        Check(result is { Model: "MCHOSE K87", Level: 72, Charging: true }, "K87 publishes the second live percentage.");
        Check(link.Commands.SequenceEqual(new[] { identityRequest, batteryRequest, batteryRequest, identityRequest }),
            "K87 verifies live model around both battery queries.");
        Check(!trace.Snapshot().Any(s => s.Hex?.StartsWith("1305010003", StringComparison.Ordinal) == true),
            "No raw model-query response is exported.");
        var k99 = Reply("13050100030000000077");
        var foreign = new Link(k99);
        Check(ReadFails(foreign) && foreign.Commands.SequenceEqual(new[] { identityRequest }),
            "K99 on the same USB ID cannot trigger a K87 battery query.");
        Check(ReadFails(new Link(identity, first, second, k99)), "A pairing change invalidates the K87 percentage.");
        identity[^1] ^= 1;
        Check(ReadFails(new Link(identity)), "A corrupt model reply is rejected.");
        return assertions;

        bool ReadFails(Link input)
        {
            try { return KeyboardExpansionProfiles.Read(profile, new(input, 20, 20, 0, 19, 19, 0, 0x3000)).Level < 0; }
            catch (Exception ex) when (ex is IOException or InvalidDataException) { return true; }
        }
    }

    private static byte[] Reply(string hex)
    {
        var result = new byte[20];
        Convert.FromHexString(hex).CopyTo(result, 0);
        result[^1] = unchecked((byte)result.Sum(value => value));
        return result;
    }

    private sealed class Link(params byte[][] responses) : ReferenceBatteryProtocol.ILink
    {
        internal List<string> Commands { get; } = new();
        private byte[]? pending;
        public long Now { get; private set; }
        public byte[]? Read(int timeoutMs)
        {
            Now += timeoutMs;
            var response = pending;
            pending = null;
            return response;
        }
        public bool Write(byte[] request, int timeoutMs)
        {
            int index = Commands.Count;
            Commands.Add(Convert.ToHexString(request));
            pending = index < responses.Length ? responses[index] : null;
            return true;
        }
        public bool SetFeature(byte[] request) => throw new NotSupportedException();
        public byte[] GetFeature(byte reportId, int length) => throw new NotSupportedException();
        public void Delay(int milliseconds) => Now += milliseconds;
    }
}
