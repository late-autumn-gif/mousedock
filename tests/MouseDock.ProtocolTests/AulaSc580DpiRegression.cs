using System.IO;
using System.Text;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Services.Detection;

internal static class AulaSc580DpiRegression
{
    internal static int Run()
    {
        int assertions = 0;
        void Check(bool condition, string reason)
        {
            if (!condition) throw new InvalidOperationException("SC580 DPI: " + reason);
            assertions++;
        }

        byte[] reply = [0, 0x13, 0, 1, 25, 0x06, 0x10, 0x20, 0x30, 0x40, 0x80, 0xDC, ..new byte[21]];
        var link = new Link(reply);
        var reading = new ReferenceBatteryProtocol.Reading(65, false, true, ReferenceBatteryProtocol.State.Online,
            "fixture", "狼蛛 SC580", "M137");
        var dpi = AulaSc580Dpi.Read(link, reading);
        Check(dpi is { Index: 0, Count: 6, Writable: false } && dpi.Values.SequenceEqual(new[] { 800, 1600, 2400, 3200, 6400, 12000 }),
            "historical capture prefix and official two-step sensor table");
        Check(link.Writes.SequenceEqual(new byte[] { 0x13, 0x30 }), "only the captured read and paired-model confirmation");
        var last = (byte[])reply.Clone();
        last[5] = 0x56;
        var active = AulaSc580Dpi.Read(new Link(last), reading);
        Check(active is { Index: 5 } && active.Values[active.Index] == 12000, "active index is the high nibble");
        last[5] = 0x66;
        Check(AulaSc580Dpi.Read(new Link(last), reading) == null, "invalid current slot");
        Check(AulaSc580Dpi.Read(new Link(reply[..32]), reading) == null, "truncated report");
        Check(AulaSc580Dpi.Read(new Link(AulaSc580Dpi.Request()), reading) == null, "request echo rejected");
        Check(AulaSc580Dpi.Read(new Link(reply) { Identity = "M230" }, reading) == null, "receiver changes paired model");
        Check(AulaSc580Dpi.Read(new Link(reply) { Online = false }, reading) == null, "offline after read");
        var wrong = new Link(reply);
        Check(AulaSc580Dpi.Read(wrong, reading with { Identity = "M230" }) == null && wrong.Writes.Count == 0,
            "other model on shared receiver receives no DPI query");
        reply[11] = 221;
        Check(AulaSc580Dpi.Read(new Link(reply), reading) == null, "codes above the shared sensor range are unknown");
        var wide = (byte[])reply.Clone();
        wide[5] = 0x56;
        wide[11] = 0xFF;
        Seal(wide);
        var sensor3315 = new Link(wide) { Sensor = 0x15 };
        var identityBefore = sensor3315.Identify();
        var scanned = AulaSc580Dpi.Read(sensor3315, reading, identityBefore);
        Check(scanned is { Index: 5, Writable: false } && scanned.Values[5] == 15500,
            "the card displays the 3315 value only from a verified compact reply and matching live identity");
        Check(AulaSc580Dpi.Read(sensor3315, reading) == null, "3315 scan without an initial identity is rejected");
        sensor3315.Sensor = 0x11;
        Check(AulaSc580Dpi.Read(sensor3315, reading, identityBefore) == null, "sensor change invalidates the scan");
        sensor3315.Sensor = 0x15;
        wide[32]++;
        Check(AulaSc580Dpi.Read(sensor3315, reading, identityBefore) == null, "the 3315 scan rejects a bad DPI checksum");
        wide[11] = 4;
        Seal(wide);
        Check(AulaSc580Dpi.Read(sensor3315, reading, identityBefore) == null, "the 3315 scan never displays a possibly truncated high DPI code");
        return assertions + Editor();
    }

    private static int Editor()
    {
        var profile = DpiProfiles.Native(0x089D, 0x062F)!;
        int assertions = 0;
        void Check(bool condition, string reason)
        {
            if (!condition) throw new InvalidOperationException("SC580 DPI editor: " + reason);
            assertions++;
        }
        bool Rejects(Action action)
        {
            try { action(); return false; }
            catch (Exception e) when (e is InvalidDataException or ArgumentException or IOException or TimeoutException or InvalidOperationException)
            { return true; }
        }

        var service = new DpiService(() => false, () => null);
        var device = new DeviceInfo { Id = "instance-aula", Detail = "089D:062F", Kind = DeviceKind.Mouse,
            Name = "狼蛛 SC580", ConfirmedModel = "前行者 X23", PeripheralConfirmed = true };
        Check(!service.Supports(device), "display name cannot override a different live model");
        device.ConfirmedModel = AulaSc580Dpi.Model;
        Check(service.Supports(device), "confirmed M137 on its supported receiver exposes the editor");
        device.PeripheralConfirmed = false;
        Check(!service.Supports(device), "receiver alone does not expose the editor");
        device.PeripheralConfirmed = true;
        device.Detail = "248A:5B2F";
        Check(!service.Supports(device), "different M137 transport has no DPI editor");

        var ids = new HashSet<byte> { 0 };
        var signature = new DpiSignature(0xFF02, 0, 33, 33, 0, ids, ids, new HashSet<byte>(), new Dictionary<byte, int>());
        var channel = new DpiChannel("instance-aula", "path-a", 0x089D, 0x062F, 2, signature);
        var otherReceiver = channel with { InstanceId = "instance-other", Path = "path-b" };
        Check(DpiConnection.Resolve(channel.InstanceId, profile.Vid, profile.Pid, [channel, otherReceiver]).Main == channel,
            "the same PID on a different receiver does not share the DPI channel");
        Check(Rejects(() => DpiConnection.Resolve(channel.InstanceId, profile.Vid, profile.Pid,
            [channel, channel with { Path = "path-c" }])), "two matching collections in one instance are ambiguous");
        Check(!(signature with { OutputIds = new HashSet<byte> { 1 } }).Main(profile, 2) &&
            !(signature with { Page = 0xFF01 }).Main(profile, 2), "other reports and vendor collections are rejected");

        var link = new EditorLink();
        DpiSnapshot Read() => DpiProtocol.Read(profile, link);
        DpiSnapshot Apply(DpiSnapshot before, int stage, int? value) => DpiProtocol.Apply(profile, link, before, stage, value, () => {});
        var state = Read();
        Check(state.Writable && state.Active == 0 &&
            state.Stages.Select(stage => stage.X).SequenceEqual(new[] { 800, 1600, 2400, 3200, 6400, 12000 }),
            "checksummed compact reply with historical DPI codes");
        state = Apply(state, 2, null);
        Check(state.Active == 2 && link.Changes.Count == 1 &&
            link.Changes[0].SequenceEqual(Convert.FromHexString("000300011B00261000000020000000300000004000000080000000DC0000000022")),
            "switch writes the official 27-byte page and payload checksum, preserving the preset values");
        state = Apply(state, 1, 10100);
        Check(state.Active == 2 && state.Stages[1] == new DpiStage(10100, 10100) && link.Changes[1][11] == 201,
            "editing preserves the selected stage and applies the correct high range code");
        foreach (int value in new[] { 50, 9950, 10000, 10100, 12000 })
            Check(Apply(Read(), 0, value).Stages[0].X == value, "valid DPI range boundary " + value);
        foreach (int value in new[] { 0, 51, 10050, 12050 })
            Check(Rejects(() => Apply(Read(), 0, value)), "invalid DPI value " + value);

        state = Read();
        int changes = link.Changes.Count;
        link.Page[6]--; Seal(link.Page);
        Check(Rejects(() => Apply(state, 1, null)) && link.Changes.Count == changes, "changed presets invalidate the pending write");
        state = Read();
        link.IgnoreChange = true;
        Check(Rejects(() => Apply(state, 3, null)) && link.Changes.Count == changes + 1,
            "write without matching readback fails and is only sent once");
        link = new EditorLink { ChangeFirmwareAfterPage = true };
        Check(Rejects(() => Read()) && link.Changes.Count == 0, "identity changed between before and after the page");
        link = new EditorLink(); link.Details[8] = (byte)'0'; Seal(link.Details);
        Check(Rejects(() => Read()) && link.Commands.All(command => command == 0x30), "another mouse receives Identify only");
        link = new EditorLink(); link.Details[15] = 0; Seal(link.Details);
        Check(Rejects(() => Read()) && link.Commands.All(command => command == 0x30), "offline mouse receives Identify only");
        link = new EditorLink(); link.Details[11] = 0x25; Seal(link.Details);
        state = Read();
        Check(!state.Writable && Rejects(() => Apply(state, 3, null)) && link.Changes.Count == 0,
            "different sensor does not receive a settings page");
        link = new EditorLink(); link.Page[12] = 0xA1; Seal(link.Page);
        Check(Rejects(() => Read()) && link.Changes.Count == 0, "unexpected bytes in the DPI table are not rewritten");
        link = new EditorLink(); link.Page[32]++;
        Check(Rejects(() => Read()) && link.Changes.Count == 0, "wrong checksum");
        link = new EditorLink(); link.Page = link.Page[..32];
        Check(Rejects(() => Read()) && link.Changes.Count == 0, "short DPI frame");
        link = new EditorLink { Silent = true };
        Check(Rejects(() => Read()) && link.Commands.SequenceEqual(new byte[] { 0x30, 0x30 }), "silent receiver has a bounded retry");

        link = new EditorLink();
        link.Details[11] = 0x15;
        link.Page[11] = 0xFE;
        Seal(link.Details);
        Seal(link.Page);
        state = Read();
        Check(state.Writable && state.Minimum == 250 && state.Maximum == 15500 &&
            state.Stages[5] == new DpiStage(15400, 15400), "3315 identifies the supported compact range");
        state = Apply(state, 5, null);
        Check(state.Active == 5 && state.Current.X == 15400 && link.Changes.Count == 1 &&
            link.Changes[0].SequenceEqual(Convert.FromHexString("000300011B00561000000020000000300000004000000080000000FE0000000074")),
            "3315 switching sends the complete official write page and preserves all stage values");
        state = Apply(state, 5, 15500);
        Check(state.Current == new DpiStage(15500, 15500) && link.Changes.Count == 2 &&
            link.Changes[1][27] == 0xFF && link.Changes[1][28] == 0 && link.Changes[1][32] == 0x75,
            "3315 editing at the maximum uses a little-endian slot with full readback");
        foreach (int value in new[] { 250, 10000, 10100, 15500 })
            Check(Apply(Read(), 0, value).Stages[0].X == value, "3315 valid compact DPI boundary " + value);
        changes = link.Changes.Count;
        foreach (int value in new[] { 50, 200, 251, 10050, 15550, 15600, 16000 })
            Check(Rejects(() => Apply(Read(), 0, value)) && link.Changes.Count == changes,
                "3315 rejects ambiguous or off-step values before writing " + value);
        foreach (byte code in new byte[] { 0, 1, 2, 3, 4 })
        {
            link.Page[11] = code;
            Seal(link.Page);
            Check(Rejects(() => Read()) && link.Changes.Count == changes, "3315 rejects ambiguous compact code " + code);
        }
        link.Page[11] = 0xDC;
        link.Page[12] = 1;
        Seal(link.Page);
        Check(Rejects(() => Read()) && link.Changes.Count == changes, "3315 rejects a different table layout");
        link.Page[12] = 0;
        Seal(link.Page);
        state = Read();
        link.Details[11] = 0x11;
        Seal(link.Details);
        Check(Rejects(() => Apply(state, 0, null)) && link.Changes.Count == changes,
            "a receiver switching between 3315 and 3311 is rejected even with identical stage values");
        link.Details[11] = 0x15;
        Seal(link.Details);
        link.IgnoreChange = true;
        Check(Rejects(() => Apply(Read(), 5, 15500)) && link.Changes.Count == changes + 1,
            "3315 never retries a write when the device did not confirm it");
        return assertions;
    }

    private static void Seal(byte[] frame) => frame[32] = unchecked((byte)frame[5..32].Sum(b => b));

    private sealed class EditorLink : IDpiLink
    {
        internal readonly List<byte[]> Changes = [];
        internal readonly List<byte> Commands = [];
        internal readonly byte[] Details = [0, 0x30, 0, 1, 11, .."M137"u8, 1, 0x16, 0x11, 0xAA, 2, 100, 1, ..new byte[17]];
        internal byte[] Page = [0, 0x13, 0, 1, 25, 0x06, 0x10, 0x20, 0x30, 0x40, 0x80, 0xDC, ..new byte[21]];
        internal bool Silent, IgnoreChange, ChangeFirmwareAfterPage;
        private byte[]? pending;

        public EditorLink() { Seal(Details); Seal(Page); }
        public long Now { get; private set; }
        public byte[] Read(int timeoutMs)
        {
            Now += timeoutMs;
            var response = pending;
            pending = null;
            return response!;
        }

        public bool Write(byte[] request, int timeoutMs)
        {
            Commands.Add(request[1]);
            switch (request[1])
            {
                case 0x30:
                    pending = Silent ? null : Details.ToArray();
                    break;
                case 0x13:
                    pending = Page.ToArray();
                    if (ChangeFirmwareAfterPage) { Details[9]++; Seal(Details); }
                    break;
                case 0x03:
                    Changes.Add(request.ToArray());
                    if (!IgnoreChange)
                    {
                        Page[5] = request[6];
                        for (int i = 0; i < (Page[5] & 0x0F); i++) Page[6 + i] = request[7 + 4 * i];
                        Seal(Page);
                    }
                    break;
                default:
                    throw new Exception("Unexpected SC580 DPI command");
            }
            return true;
        }

        public bool SetFeature(byte[] request) => throw new NotSupportedException();
        public byte[] GetFeature(byte reportId, int length) => throw new NotSupportedException();
        public void Delay(int milliseconds) => Now += milliseconds;
    }

    private sealed class Link(byte[] dpi) : ReferenceBatteryProtocol.ILink
    {
        internal readonly List<byte> Writes = new();
        internal string Identity = "M137";
        internal bool Online = true;
        internal byte Sensor;
        private byte[]? next;
        public long Now { get; private set; }

        public byte[]? Read(int timeoutMs)
        {
            Now += next == null ? timeoutMs : 1;
            var reply = next;
            next = null;
            return reply;
        }

        public bool Write(byte[] request, int timeoutMs)
        {
            Writes.Add(request[1]);
            if (request[1] == 0x13) next = dpi;
            else next = Identify();
            return true;
        }

        internal byte[] Identify()
        {
            var response = new byte[33];
            response[1] = 0x30;
            response[3] = 1;
            response[4] = 11;
            Encoding.ASCII.GetBytes(Identity).CopyTo(response, 5);
            response[11] = Sensor;
            response[14] = 65;
            response[15] = Online ? (byte)1 : (byte)0;
            Seal(response);
            return response;
        }

        public bool SetFeature(byte[] request) => throw new NotSupportedException();
        public byte[] GetFeature(byte reportId, int length) => throw new NotSupportedException();
        public void Delay(int milliseconds) => Now += milliseconds;
    }
}
