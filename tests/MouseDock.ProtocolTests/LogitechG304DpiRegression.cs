using System.IO;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Services.Detection;

internal static class LogitechG304DpiRegression
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException("G304 DPI: " + reason);
            checks++;
        }
        bool Rejects(Action action)
        {
            try { action(); return false; }
            catch (Exception e) when (e is InvalidDataException or ArgumentException or InvalidOperationException)
            { return true; }
        }
        var service = new DpiService(() => false, () => null);
        var device = new DeviceInfo { Id = "instance-logitech-c53f", Detail = "046D:C53F", Kind = DeviceKind.Mouse,
            Name = "罗技 Lightspeed 接收器" };
        Check(!service.Supports(device), "the receiver label alone never enables DPI");
        device.Name = "G305 Lightspeed Wireless Gaming Mouse";
        Check(service.Supports(device), "the live G305 name exposes the DPI settings");
        device.Name = "G304";
        Check(service.Supports(device), "the live G304 name exposes the same transport");

        var profile = DpiProfiles.Native(0x046D, 0xC53F)!;
        var ids = new HashSet<byte> { 0x11 };
        var signature = new DpiSignature(0xFF00, 2, 20, 20, 0, ids, ids, new HashSet<byte>(), new Dictionary<byte, int>());
        Check(signature.Main(profile, 1) && !(signature with { Output = 7 }).Main(profile, 1) &&
            !(signature with { Usage = 1 }).Main(profile, 1), "the routing is limited to the long report");

        var link = new Link();
        DpiSnapshot Read() => DpiProtocol.Read(profile, link);
        DpiSnapshot Apply(DpiSnapshot before, int value) => DpiProtocol.Apply(profile, link, before, 0, value, () => {});
        var state = Read();
        Check(state.CurrentOnly && state.Writable && state.Current.X == 800 &&
            state.Minimum == 200 && state.Maximum == 12000 && state.Step == 50,
            "host mode uses the advertised sensor range");
        foreach (int value in new[] { 200, 1600, 12000 })
        {
            state = Apply(state, value);
            Check(state.Current.X == value && state.Current.Y == value, "bounded host-mode DPI readback " + value);
        }
        Check(Rejects(() => Apply(state, 1225)) && link.SettingsWrites == 3, "invalid step rejected without sending");
        link.Unit = 2;
        Check(Rejects(() => Apply(state, 2400)) && link.SettingsWrites == 3, "second unit on the same receiver invalidates the snapshot");
        link = new Link { Mode = 1 };
        state = Read();
        Check(state.Current.X == 800 && !state.Writable && Rejects(() => Apply(state, 1600)) && link.SettingsWrites == 0,
            "onboard mode remains read-only");
        link = new Link { WrongModel = true };
        Check(Rejects(() => Read()) && link.SensorQueries == 0, "different paired model receives only identity queries");
        link = new Link { WrongClient = true };
        Check(Rejects(() => Read()) && link.SettingsWrites == 0, "mismatched software id is rejected");
        link = new Link { IgnoreChange = true };
        state = Read();
        Check(Rejects(() => Apply(state, 2400)) && link.SettingsWrites == 1, "mismatched readback does not resend");
        return checks;
    }

    private sealed class Link : IDpiLink
    {
        private byte[]? pending;
        private int dpi = 800;
        internal byte Mode = 2, Unit = 1;
        internal bool WrongModel, WrongClient, IgnoreChange;
        internal int SettingsWrites, SensorQueries;
        public long Now { get; private set; }

        public byte[] Read(int timeoutMs)
        {
            Now += timeoutMs;
            var frame = pending;
            pending = null;
            return frame!;
        }

        public bool Write(byte[] request, int timeoutMs)
        {
            if (request.Length != 20 || request[0] != 0x11 || request[1] != 1 || (request[3] & 15) == 0)
                throw new Exception("Invalid HID++ route");
            pending = new byte[20];
            request.AsSpan(0, 4).CopyTo(pending);
            if (WrongClient) pending[3] ^= 1;
            int feature = request[2], function = request[3] >> 4;
            switch ((feature, function))
            {
                case (0, 0):
                    pending[4] = ((request[4] << 8) | request[5]) switch
                    {
                        0x0003 => 2, 0x2201 => 0x1A, 0x8100 => 7, _ => throw new Exception("Unexpected HID++ feature")
                    };
                    break;
                case (2, 0):
                    pending[4] = 3; pending[5] = Unit; pending[10] = 4;
                    pending[11] = 0x40; pending[12] = WrongModel ? (byte)0x79 : (byte)0x74;
                    break;
                case (7, 2):
                    pending[4] = Mode;
                    break;
                case (0x1A, 0):
                    SensorQueries++;
                    pending[4] = 1;
                    break;
                case (0x1A, 1):
                    new byte[] { 0, 0, 0xC8, 0xE0, 0x32, 0x2E, 0xE0 }.CopyTo(pending, 4);
                    break;
                case (0x1A, 2):
                    pending[5] = (byte)(dpi >> 8); pending[6] = (byte)dpi;
                    break;
                case (0x1A, 3):
                    SettingsWrites++;
                    if (!IgnoreChange) dpi = (request[5] << 8) | request[6];
                    request.CopyTo(pending, 0);
                    break;
                default:
                    throw new Exception("Unexpected HID++ command");
            }
            return true;
        }

        public bool SetFeature(byte[] request) => throw new NotSupportedException();
        public byte[] GetFeature(byte reportId, int length) => throw new NotSupportedException();
        public void Delay(int milliseconds) => Now += milliseconds;
    }
}
