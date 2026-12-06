using System.IO;
using MouseDock.Services.Detection;

internal static class KeychronDpiRegression
{
    internal static int Run()
    {
        var profile = DpiProfiles.Native(0x3434, 0xD048)!;
        int checks = 0;
        void Check(bool ok, string message)
        {
            checks++;
            if (!ok) throw new Exception("Keychron M5 DPI: " + message);
        }

        var signature = new DpiSignature(0xFF0A, 1, 64, 64, 0,
            new HashSet<byte> { 0xB4, 0xB6 }, new HashSet<byte> { 0xB3, 0xB5 },
            new HashSet<byte>(), new Dictionary<byte, int>());
        Check(DpiProfiles.Native(0x3434, 0xD028) == null && DpiProfiles.Native(0x3434, 0xD049) == null,
            "receiver and other mouse are excluded");
        Check(signature.Main(profile, 4) && (signature with { Page = 0xFFC1 }).Main(profile, 4) &&
            !(signature with { Page = 0xFF00 }).Main(profile, 4) && !signature.Main(profile, 3) &&
            !(signature with { Output = 63 }).Main(profile, 4) &&
            !(signature with { InputIds = new HashSet<byte> { 0xB4 } }).Main(profile, 4),
            "exact USB vendor interface and reports");

        var link = new Link();
        DpiSnapshot Read() => DpiProtocol.Read(profile, link);
        var state = Read();
        Check(state.Current == new DpiStage(1600, 1600) && state.CurrentOnly && !state.Writable &&
            link.Commands.SequenceEqual(new byte[] { 2, 6 }), "shared axis decoded from InputScout sample prefix");
        try
        {
            DpiProtocol.Apply(profile, link, state, 0, 800, () => { });
            Check(false, "read-only state rejects writes");
        }
        catch (InvalidOperationException) { Check(link.Commands.Count == 2, "no write commands"); }

        link = new();
        link.Identity[14] = 1;
        Check(Read().Current == new DpiStage(50, 30000) &&
            link.Commands.SequenceEqual(new byte[] { 2, 6, 0x49 }), "separate X/Y with v6 capability and boundary values");
        link.Identity[2] = 5;
        link.Identity[14] = 0;
        link.Basic[61] = 1;
        Check(Read().Current == new DpiStage(50, 30000), "legacy separate axis capability");

        void Reject(Action mutate, string message, Type exception)
        {
            link = new();
            mutate();
            try { Read(); }
            catch (Exception error) when (error.GetType() == exception) { Check(true, message); return; }
            Check(false, message);
        }
        Reject(() => link.Identity[6]++, "wrong model in the identity reply", typeof(InvalidDataException));
        Reject(() => link.Identity[10] = 1, "wrong connection mode", typeof(InvalidDataException));
        Reject(() => link.Basic[3] = 5, "invalid active stage", typeof(InvalidDataException));
        Reject(() => link.Basic[10] = link.Basic[11] = 0, "out-of-range DPI", typeof(InvalidDataException));
        Reject(() => link.Basic = link.Basic[..63], "undersized input", typeof(TimeoutException));
        Reject(() => link.Basic[1]++, "unrelated reply", typeof(TimeoutException));
        Reject(() => link.Identity[0] = 0xB4, "wrong report ID", typeof(TimeoutException));
        Reject(() => link.Silent = true, "timeout", typeof(TimeoutException));
        Reject(() => { link.Identity[14] = 1; link.Separate[2] = 0x21; },
            "invalid independent axis stage", typeof(InvalidDataException));
        return checks;
    }

    private sealed class Link : IDpiLink
    {
        internal byte[] Identity = new byte[21], Basic = new byte[64], Separate = new byte[64];
        internal readonly List<byte> Commands = [];
        internal bool Silent;
        private byte[]? pending;
        internal Link()
        {
            Convert.FromHexString("B6020600343448D0000000").CopyTo(Identity, 0);
            // InputScout test prefix, padded to simulate Windows. Other packets are synthetic.
            Convert.FromHexString("B40600020202900120034006800C88131505040A91").CopyTo(Basic, 0);
            Convert.FromHexString("B449100000023200").CopyTo(Separate, 0);
            Separate[24] = 0x30;
            Separate[25] = 0x75;
        }
        public long Now { get; private set; }
        public byte[] Read(int timeoutMs)
        {
            Now += timeoutMs;
            var frame = pending;
            pending = null;
            return frame!;
        }
        public bool Write(byte[] packet, int timeoutMs)
        {
            if (packet.Length != (packet[0] == 0xB5 ? 21 : 64) || packet.Skip(2).Any(b => b != 0))
                throw new Exception("unexpected request content");
            var response = (packet[0], packet[1]) switch
            {
                (0xB5, 2) => Identity,
                (0xB3, 6) => Basic,
                (0xB3, 0x49) => Separate,
                _ => throw new Exception("unexpected command")
            };
            Commands.Add(packet[1]);
            pending = Silent ? null : response.ToArray();
            return true;
        }
        public bool SetFeature(byte[] packet) => throw new NotSupportedException();
        public byte[] GetFeature(byte id, int length) => throw new NotSupportedException();
        public void Delay(int milliseconds) => Now += milliseconds;
    }
}
