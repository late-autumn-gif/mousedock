using System.IO;
using MouseDock.Services.Detection;

internal static class VgnF2DpiRegression
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool result, string message)
        {
            if (!result) throw new InvalidOperationException("VGN F2 DPI: " + message);
            checks++;
        }

        var wireless = DpiProfiles.Native(0x3554, 0xFB3E)!;
        var wired = DpiProfiles.Native(0x3554, 0xFB3D)!;
        var signature = new DpiSignature(0xFF02, 2, 17, 17, 0,
            new HashSet<byte> { 8 }, new HashSet<byte> { 8 }, new HashSet<byte>(), new Dictionary<byte, int>());
        Check(signature.Main(wireless, 1) && signature.Main(wired, 1) &&
            !(signature with { Output = 18 }).Main(wired, 1) &&
            DpiProfiles.Native(0x3554, 0xFB29) == null, "USB IDs and layout are scoped");
        for (byte mid = 9; mid <= 12; mid++)
        {
            var state = DpiProtocol.Read(wireless, new Link { Mid = mid });
            Check(state.Current == new DpiStage(800, 1200) && !state.Writable && state.CurrentOnly,
                "wireless model and independent axes " + mid);
        }
        Check(DpiProtocol.Read(wired, new Link { Transport = 3 }).Current == new DpiStage(800, 1200),
            "wired mode");

        void Reject(DpiProfile profile, Link link, string message)
        {
            try { DpiProtocol.Read(profile, link); }
            catch (InvalidDataException) { Check(true, message); return; }
            Check(false, message);
        }
        Reject(wireless, new Link { Mid = 6 }, "F2 Ultra+ excluded");
        Reject(wireless, new Link { Cid = 2 }, "F1 with overlapping MID excluded");
        Reject(wireless, new Link { Transport = 3 }, "wireless ID rejects wired handshake");
        Reject(wired, new Link(), "wired ID rejects receiver handshake");
        Reject(wireless, new Link { Offline = true }, "receiver offline");
        Reject(wireless, new Link { Replaced = true }, "pairing changes during read");
        Reject(wireless, new Link { BadChecksum = true }, "corrupt stage response");
        Reject(wireless, new Link { BadLength = true }, "short stage response");
        Reject(wireless, new Link { Silent = true }, "silent receiver");
        return checks;
    }

    private sealed class Link : IDpiLink
    {
        internal byte Cid = 118, Mid = 9, Transport = 5;
        internal bool Offline, Replaced, BadChecksum, BadLength, Silent;
        private int onlineReads;
        private byte[]? pending;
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
            if (request.Length != 17 || request[0] != 8 || (request.Sum(b => (int)b) & 0xFF) != 0x55)
                throw new InvalidOperationException("Unexpected VGN DPI packet");
            var frame = request.ToArray();
            switch (request[1])
            {
                case 1:
                    Array.Clear(frame, 6, 10);
                    frame[10] = Cid;
                    frame[11] = Mid;
                    frame[12] = Transport;
                    break;
                case 3:
                    frame[5] = 4;
                    frame[6] = Offline ? (byte)0 : (byte)1;
                    frame[7] = Replaced && onlineReads++ != 0 ? (byte)2 : (byte)1;
                    break;
                case 0x0E:
                    frame[5] = 1;
                    break;
                case 8 when request[4] == 2:
                    new byte[] { 2, 83, 1, 84 }.CopyTo(frame, 6);
                    break;
                case 8 when request[4] == 12:
                    new byte[] { 7, 7, 0, 71, 15, 23, 0, 47 }.CopyTo(frame, 6);
                    break;
                default:
                    throw new InvalidOperationException("Unexpected VGN configuration write");
            }
            VgnF1Protocol.SetChecksum(frame);
            if (request[1] == 8 && request[4] == 12)
            {
                if (BadChecksum) frame[^1]++;
                if (BadLength) frame = frame[..16];
            }
            pending = Silent ? null : frame;
            return true;
        }
        public bool SetFeature(byte[] packet) => throw new NotSupportedException();
        public byte[] GetFeature(byte id, int length) => throw new NotSupportedException();
        public void Delay(int milliseconds) => Now += milliseconds;
    }
}
