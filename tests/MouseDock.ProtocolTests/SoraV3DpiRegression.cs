using System.IO;
using MouseDock.Services.Detection;

internal static class SoraV3DpiRegression
{
    internal static int Run()
    {
        var wired = DpiProfiles.Native(0x093A, 0xE010)!;
        var receiver = DpiProfiles.Native(0x093A, 0xEB02)!;
        int checks = 0;
        void Check(bool valid, string message)
        {
            if (!valid) throw new InvalidOperationException("Sora V3 DPI: " + message);
            checks++;
        }

        var signature = new DpiSignature(0xFF02, 1, 0, 0, 16, new HashSet<byte>(), new HashSet<byte>(),
            new HashSet<byte> { 6 }, new Dictionary<byte, int>());
        Check(signature.Main(receiver, 1) && !(signature with { Feature = 17 }).Main(receiver, 1) &&
            !(signature with { FeatureIds = new HashSet<byte> { 3, 6 } }).Main(receiver, 1) &&
            DpiProfiles.Native(0x093A, 0xEB01) == null, "exact report and known product route");
        var link = new Link();
        var state = DpiProtocol.Read(receiver, link);
        Check(state.Active == 1 && state.Stages.Select(s => s.X).SequenceEqual(new[] { 1, 1600, 3200, 45000 }) &&
            !state.Writable, "read the complete active profile with range boundaries");
        Check(link.Commands.Take(2).SequenceEqual(new byte[] { 0x13, 0xA7 }) &&
            link.Commands.TakeLast(2).SequenceEqual(new byte[] { 0x13, 0xA7 }),
            "receiver identity and online state bracket the read");
        link = new Link();
        Check(DpiProtocol.Read(wired, link).Current.X == 1600 && !link.Commands.Contains(0xA7), "USB direct path");
        Check(DpiProtocol.Read(wired, new Link { Active = 0 }).Active == 0, "stage zero is valid");
        try
        {
            DpiProtocol.Apply(wired, link, state, 1, 3200, () => { });
            Check(false, "writes remain disabled");
        }
        catch (InvalidDataException) { Check(true, "a receiver snapshot cannot target USB"); }
        try
        {
            DpiProtocol.Apply(receiver, link, state, 1, 3200, () => { });
            Check(false, "the settings are readonly");
        }
        catch (InvalidOperationException) { Check(true, "a readonly snapshot cannot write"); }

        void Reject(Link mock, Type exception, string reason)
        {
            try { DpiProtocol.Read(receiver, mock); }
            catch (Exception error) when (error.GetType() == exception) { Check(true, reason); return; }
            Check(false, reason);
        }
        var foreign = new Link { PairedPid = 0xE020 };
        Reject(foreign, typeof(InvalidDataException), "another paired mouse is rejected");
        Check(foreign.Commands.Count == 2, "no DPI requests go to a different mouse");
        Reject(new Link { Offline = true }, typeof(InvalidDataException), "offline receiver");
        Reject(new Link { PairChanged = true }, typeof(InvalidDataException), "paired model changes after reading");
        Reject(new Link { ProfileChanged = true }, typeof(InvalidDataException), "profile changes after reading");
        Reject(new Link { Active = 4 }, typeof(InvalidDataException), "invalid active stage");
        Reject(new Link { Count = 0 }, typeof(InvalidDataException), "unknown stage count");
        Reject(new Link { Fraction = true }, typeof(InvalidDataException), "fractional readings are not rounded");
        Reject(new Link { Short = true }, typeof(TimeoutException), "short response");
        Reject(new Link { Echo = true }, typeof(TimeoutException), "request echo is rejected");
        Reject(new Link { WrongReport = true }, typeof(TimeoutException), "wrong report ID");
        return checks;
    }

    private sealed class Link : IDpiLink
    {
        internal readonly List<byte> Commands = [];
        internal byte Active = 1, Count = 4;
        internal ushort PairedPid = 0xE010;
        internal bool Offline, PairChanged, ProfileChanged, Fraction, Short, Echo, WrongReport;
        private int identityReads, profileReads;
        private byte[]? response;
        public long Now { get; private set; }
        public bool SetFeature(byte[] request)
        {
            if (!SoraV3Dpi.IsQuery(request) || request[4] != 1 ||
                (request[1] is 0x04 or 0x1C or 0x1E) != (request[7] == 2) ||
                request[6] != (request[1] == 4 ? 1 : 0))
                throw new InvalidOperationException("Unexpected NinjaForce request");
            byte command = request[1];
            Commands.Add(command);
            var frame = new byte[16];
            request.AsSpan(0, 8).CopyTo(frame);
            frame[6] = 1;
            switch (command)
            {
                case 0x13: frame[8] = Offline ? (byte)0 : (byte)1; break;
                case 0xA7:
                    ushort pid = PairChanged && identityReads++ > 0 ? (ushort)0xE020 : PairedPid;
                    frame[8] = (byte)pid;
                    frame[9] = (byte)(pid >> 8);
                    break;
                case 0x10: frame[8] = ProfileChanged && profileReads++ > 0 ? (byte)3 : (byte)2; break;
                case 0x1C: frame[8] = Active; break;
                case 0x1E: frame[8] = Count; break;
                case 0x04:
                    int value = new[] { 1, 1600, 3200, 45000 }[request[8]];
                    frame[8] = (byte)value;
                    frame[9] = (byte)(value >> 8);
                    frame[10] = Fraction ? (byte)1 : (byte)0;
                    break;
            }
            if (WrongReport) frame[0]++;
            response = Echo ? request : Short ? frame[..15] : frame;
            return true;
        }
        public byte[] GetFeature(byte reportId, int length) => response!;
        public bool Write(byte[] packet, int timeoutMs) => throw new NotSupportedException();
        public byte[] Read(int timeoutMs) => throw new NotSupportedException();
        public void Delay(int milliseconds) => Now += milliseconds;
    }
}
