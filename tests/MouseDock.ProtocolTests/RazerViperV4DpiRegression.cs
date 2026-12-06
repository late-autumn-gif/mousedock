using System.IO;
using MouseDock.Services.Detection;

internal static class RazerViperV4DpiRegression
{
    internal static int Run()
    {
        var wired = DpiProfiles.Native(0x1532, 0x00E5)!;
        var receiver = DpiProfiles.Native(0x1532, 0x00E6)!;
        int checks = 0;
        void Check(bool valid, string message)
        {
            if (!valid) throw new InvalidOperationException("Viper V4 Pro DPI: " + message);
            checks++;
        }

        var empty = new HashSet<byte>();
        var signature = new DpiSignature(0x0C, 1, 0, 0, 91, empty, empty, new HashSet<byte> { 0 },
            new Dictionary<byte, int>());
        Check(wired.Wired && !receiver.Wired && signature.Main(wired, 3) && signature.Main(receiver, 3) &&
            !signature.Main(receiver, 0) && !(signature with { Page = 1, Usage = 2 }).Main(wired, 3) &&
            !(signature with { FeatureIds = empty }).Main(wired, 3), "match only the proven MI_03 collection");

        var link = new Link { Busy = true };
        var state = DpiProtocol.Read(wired, link);
        Check(state.Active == 1 && state.Stages.Select(item => item.X).SequenceEqual(new[] { 400, 1234, 1600, 3200 }),
            "wired hardware capture decodes exact integer values");
        Check(state.Step == 1 && state.Maximum == 50000 && state.Writable && link.BusyReplies == 1,
            "busy status followed by an ordinary response");
        link.Frame[16] = 0x91;
        state = DpiProtocol.Read(wired, link);
        var next = DpiProtocol.Apply(wired, link, state, 3, null, () => { });
        Check(next.Active == 3 && next.Stages[0] == new DpiStage(400, 401) &&
            next.Stages.SequenceEqual(state.Stages) && link.Writes == 1 &&
            link.LastWrite[12] == 0 && link.LastWrite[19] == 1, "switching preserves both axes and writes zero-based records");
        next = DpiProtocol.Apply(wired, link, next, 0, 12345, () => { });
        Check(next.Active == 3 && next.Stages[0] == new DpiStage(12345, 12345) && link.Writes == 2,
            "editing an inactive stage preserves the active stage");
        link = new Link(singleStage: true);
        state = DpiProtocol.Read(receiver, link);
        Check(state.Active == 0 && state.Stages.Count == 1 && state.Current.X == 800, "wireless single-stage capture");
        Check(DpiProtocol.Apply(receiver, link, state, 0, 50000, () => { }).Current.X == 50000 &&
            link.LastWrite[6] == 10, "wireless single-stage write has the correct payload size");

        void Reject(Action operation, string reason)
        {
            try { operation(); }
            catch (Exception error) when (error is InvalidDataException or InvalidOperationException or TimeoutException)
            { Check(true, reason); return; }
            Check(false, reason);
        }
        Reject(() => DpiProtocol.Read(receiver, new Link { Offline = true }), "offline dongle reports no DPI");
        Reject(() => DpiProtocol.Read(wired, new Link { MismatchedTransaction = true }), "unrelated response rejected");
        Reject(() => DpiProtocol.Read(wired, new Link { BadChecksum = true }), "corrupt response rejected");
        Reject(() => DpiProtocol.Read(wired, new Link { BadSize = true }), "malformed data size rejected");
        link = new Link();
        state = DpiProtocol.Read(wired, link);
        link.Frame[10] = 1;
        Reject(() => DpiProtocol.Apply(wired, link, state, 2, null, () => { }), "stale active stage blocks the write");
        Check(link.Writes == 0, "no write on stale snapshots");
        state = DpiProtocol.Read(wired, link);
        link.IgnoreWrite = true;
        Reject(() => DpiProtocol.Apply(wired, link, state, 2, null, () => { }), "ACK without readback cannot confirm success");
        Check(link.Writes == 1, "a failed readback never reissues a write");
        var carbon = DpiProfiles.Native(0x1532, 0x00F0)!;
        Check(!carbon.Wired && signature.Main(carbon, 3) && !signature.Main(carbon, 0) &&
            DpiProfiles.Native(0x1532, 0x00EF) == null, "DeathAdder V4 Pro Carbon 独立绑定 MI_03 接收器");
        link = new Link { CompactReply = true };
        state = DpiProtocol.Read(carbon, link);
        Check(state.Model == "Razer DeathAdder V4 Pro Carbon Fiber Edition" && !state.Writable &&
            state.Active == 1 && state.Current.X == 1234 && state.Stages.Count == 4, "碳纤维版合成应答显示精确档位");
        Reject(() => DpiProtocol.Apply(carbon, link, state, 2, 800, () => { }), "碳纤维版拒绝档位写入");
        Check(link.Writes == 0, "只读操作未发送设置报文");
        Reject(() => DpiProtocol.Read(carbon, new Link { RadioDisconnected = true }), "碳纤维版接收器缓存档位且鼠标关闭时无读数");
        return checks;
    }

    private sealed class Link(bool singleStage = false) : IDpiLink
    {
        internal readonly byte[] Frame = Capture(singleStage);
        internal byte[] LastWrite = [];
        internal bool Busy, Offline, BadChecksum, BadSize, MismatchedTransaction, IgnoreWrite, CompactReply, RadioDisconnected;
        internal int Writes, BusyReplies;
        private byte[]? pending;
        public long Now { get; private set; }

        private static byte[] Capture(bool singleStage)
        {
            // OpenRazer #2760: the captured payload has zero padding before the CRC and Windows adds report ID 0.
            var frame = new byte[91];
            Convert.FromHexString(singleStage
                ? "020100000050048601010101032003200000"
                : "0218000000500486010204010190019000000204D204D2000003064006400000040C800C800000").CopyTo(frame, 1);
            frame[89] = singleStage ? (byte)0xD2 : (byte)0xD1;
            if (DpiProtocol.RazerChecksum(frame) != frame[89])
                throw new InvalidDataException("Captured Viper V4 table CRC does not match");
            return frame;
        }
        public bool SetFeature(byte[] request)
        {
            if (request is { Length: 91 } && request[7] == 7 && request[8] == RazerBatteryFeature.BatteryLevel)
            {
                if (!request.AsSpan().SequenceEqual(RazerBatteryFeature.Request(request[2], request[8])))
                    throw new IOException("Unexpected online query");
                pending = request.ToArray();
                pending[1] = 2;
                pending[10] = RadioDisconnected ? (byte)255 : (byte)160;
                pending[89] = DpiProtocol.RazerChecksum(pending);
                return true;
            }
            if (request.Length != 91 || request[0] != 0 || request[2] > 31 || request[7] != 4 ||
                request[9] != 1 || request[89] != DpiProtocol.RazerChecksum(request))
                throw new IOException("Unexpected Razer request");
            if (request[8] == 0x06)
            {
                int count = request[11];
                if (count != Frame[11] || request[6] != 3 + 7 * count)
                    throw new IOException("Unexpected Razer table size");
                Writes++;
                LastWrite = request.ToArray();
                if (!IgnoreWrite)
                {
                    request.AsSpan(9, request[6]).CopyTo(Frame.AsSpan(9));
                    for (int index = 0; index < count; index++) Frame[12 + index * 7]++;
                }
                pending = request.ToArray();
            }
            else if (request[8] == 0x86 && request[6] == 80)
            {
                pending = Frame.ToArray();
                if (CompactReply) pending[6] = (byte)(3 + 7 * Frame[11]);
                if (BadSize) pending[6]--;
            }
            else throw new IOException("Unexpected DPI command");
            pending[2] = MismatchedTransaction ? (byte)(request[2] ^ 1) : request[2];
            pending[1] = Offline ? (byte)4 : (byte)2;
            pending[89] = DpiProtocol.RazerChecksum(pending);
            if (BadChecksum) pending[89]++;
            return true;
        }
        public byte[] GetFeature(byte reportId, int length)
        {
            if (reportId != 0 || length != 91 || pending == null) return null!;
            if (Busy)
            {
                Busy = false;
                BusyReplies++;
                var reply = pending.ToArray();
                reply[1] = 1;
                return reply;
            }
            return pending;
        }
        public bool Write(byte[] packet, int timeoutMs) => throw new NotSupportedException();
        public byte[] Read(int timeoutMs) => throw new NotSupportedException();
        public void Delay(int milliseconds) => Now += milliseconds;
    }
}
