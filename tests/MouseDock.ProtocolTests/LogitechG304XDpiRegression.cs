using System.IO;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Services.Detection;

internal static class LogitechG304XDpiRegression
{
    internal static int Run()
    {
        var profile = DpiProfiles.Native(0x046D, 0xC547)!;
        int checks = 0;
        void Check(bool valid, string message)
        {
            if (!valid) throw new InvalidOperationException("G304 X DPI: " + message);
            checks++;
        }

        var device = new DeviceInfo { Id = "instance-g304x", Kind = DeviceKind.Mouse, Detail = "046D:C547",
            Name = "G304 X LIGHTSPEED" };
        var service = new DpiService(() => false, () => null);
        Check(!service.Supports(device), "a display name does not establish receiver identity");
        device.PeripheralConfirmed = true;
        device.ConfirmedModel = "Logitech G PRO X SUPERLIGHT";
        Check(!service.Supports(device), "other paired mice keep their own path");
        device.ConfirmedModel = "G305 X LIGHTSPEED";
        Check(service.Supports(device), "the proven regional model can open the native window");
        device.IsStale = true;
        Check(!service.Supports(device), "old pairing evidence expires");

        var ids = new HashSet<byte> { 0x11 };
        var signature = new DpiSignature(0xFF00, 1, 20, 20, 0, ids, ids, new HashSet<byte>(), new Dictionary<byte, int>());
        Check(signature.Main(profile, 2) && (signature with { Usage = 2 }).Main(profile, 2) &&
            !(signature with { Feature = 32 }).Main(profile, 2) && !(signature with { Input = 7 }).Main(profile, 2),
            "same long-report collections as the paired-mouse reader");
        var link = new Link();
        var state = DpiProtocol.Read(profile, link);
        Check(state.Current == new DpiStage(1600, 25000) && state.CurrentOnly && !state.Writable &&
            link.Queries.SequenceEqual(new[] { (0, 0), (1, 0), (0, 0), (2, 0), (2, 1), (2, 5), (1, 0) }),
            "only the proven WPID is queried and read back");
        Check(DpiProtocol.Read(profile, new Link { Split = false, Transport = 0x0F }).Current == new DpiStage(1600, 1600),
            "transport ordering and a shared axis");
        try
        {
            DpiProtocol.Apply(profile, link, state, 0, 3200, () => { });
            Check(false, "writes stay disabled");
        }
        catch (InvalidOperationException) { Check(link.Queries.Count == 7, "readonly requests only"); }

        void Reject(Link mock, string reason)
        {
            try { DpiProtocol.Read(profile, mock); }
            catch (InvalidDataException) { Check(true, reason); return; }
            Check(false, reason);
        }
        var other = new Link { Wpid = 0x4093 };
        Reject(other, "the original Superlight WPID is excluded");
        Check(other.Queries.Count == 2, "wrong model never reaches the DPI feature");
        Reject(new Link { ChangeUnit = true }, "paired unit changes during the transaction");
        Reject(new Link { Transport = 8 }, "wired identity cannot satisfy the receiver path");
        Reject(new Link { Short = true }, "short HID++ reply rejected");
        Reject(new Link { WrongSensor = true }, "unrelated sensor rejected");
        Reject(new Link { Y = 25001 }, "value above declared maximum rejected");
        Reject(new Link { X = 0 }, "missing live value is not replaced by the default DPI");
        Reject(new Link { Silent = true }, "timeout");
        return checks;
    }

    private sealed class Link : IDpiLink
    {
        internal readonly List<(int Feature, int Function)> Queries = [];
        internal ushort Wpid = 0x40BC;
        internal byte Transport = 0x0C;
        internal int X = 1600, Y = 25000;
        internal bool Split = true, ChangeUnit, Short, WrongSensor, Silent;
        private int infoReads;
        private byte[]? pending;
        public long Now { get; private set; }
        public byte[] Read(int timeoutMs)
        {
            Now += timeoutMs;
            var value = pending;
            pending = null;
            return value!;
        }
        public bool Write(byte[] request, int timeoutMs)
        {
            if (request.Length != 20 || request[0] != 0x11 || request[1] != 1 || (request[3] & 15) == 0)
                throw new InvalidOperationException("Unexpected slot or report");
            int function = request[3] >> 4;
            Queries.Add((request[2], function));
            var frame = new byte[20];
            request.AsSpan(0, 4).CopyTo(frame);
            switch ((request[2], function))
            {
                case (0, 0):
                    frame[4] = (request[4], request[5]) switch { (0, 3) => (byte)1, (0x22, 2) => (byte)2, _ => (byte)0 };
                    break;
                case (1, 0):
                    frame[5] = (byte)(ChangeUnit ? ++infoReads : 1);
                    frame[10] = Transport;
                    int offset = 11 + ((Transport & 1) != 0 ? 2 : 0) + ((Transport & 2) != 0 ? 2 : 0);
                    frame[offset] = (byte)(Wpid >> 8);
                    frame[offset + 1] = (byte)Wpid;
                    break;
                case (2, 0): frame[4] = 1; break;
                case (2, 1): frame[5] = 5; frame[6] = Split ? (byte)1 : (byte)0; break;
                case (2, 5):
                    frame[4] = WrongSensor ? (byte)1 : (byte)0;
                    frame[5] = (byte)(X >> 8);
                    frame[6] = (byte)X;
                    frame[7] = 0x03;
                    frame[8] = 0x20;
                    frame[9] = (byte)(Y >> 8);
                    frame[10] = (byte)Y;
                    if (Short) frame = frame[..7];
                    break;
                default: throw new InvalidOperationException("Unexpected DPI function");
            }
            pending = Silent ? null : frame;
            return true;
        }
        public bool SetFeature(byte[] packet) => throw new NotSupportedException();
        public byte[] GetFeature(byte id, int length) => throw new NotSupportedException();
        public void Delay(int milliseconds) => Now += milliseconds;
    }
}
