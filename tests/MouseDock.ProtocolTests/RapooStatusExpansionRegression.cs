using System.IO;
using MouseDock.Models;
using MouseDock.Services.Detection;
using static MouseDock.Services.Detection.RapooMouseStatusProtocol;

internal static class RapooStatusExpansionRegression
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool valid, string message)
        {
            if (!valid) throw new InvalidOperationException("Rapoo mouse status: " + message);
            checks++;
        }

        void Verify(Profile profile, string captured, int level, bool? charging, string product)
        {
            byte[] frame = Convert.FromHexString(captured);
            var decoded = Decode(profile, frame);
            Check(decoded != null && decoded.Model == profile.Model && decoded.Level == level &&
                (decoded.ChargingKnown ? (bool?)decoded.Charging : null) == charging, $"captured {profile.Pid:X4}");
            Check(Decode(profile, frame[..^1]) == null && Decode(profile, [.. frame, 0]) == null,
                $"wrong lengths {profile.Pid:X4}");

            var otherMouse = frame.ToArray();
            var offline = frame.ToArray();
            if (profile.MousePid != 0)
            {
                otherMouse[13] ^= 1;
                offline[18] &= 0x7F;
            }
            else
            {
                otherMouse[2] ^= 1;
                offline[5] = 0;
            }
            Check(Decode(profile, otherMouse) == null && Decode(profile, offline) == null,
                $"wrong mouse or offline {profile.Pid:X4}");
            Check(DeviceRoutes.Find(Vendor, profile.Pid, product) is { Kind: DeviceKind.Other, Reader: var reader } &&
                reader == profile.Reader && HidDiscovery.TryDeviceKind(Vendor, profile.Pid, 1, 2, out var kind, product) &&
                kind == DeviceKind.Other, $"receiver remains unconfirmed {profile.Pid:X4}");

            InstanceScope.BeginScan();
            HidDiscovery.VendorCollectionInfo Channel(string serial, string collection, string name = "")
            {
                string path = $@"\\?\hid#vid_24ae&pid_{profile.Pid:x4}&{collection}#{serial}";
                InstanceScope.Register(path, [($@"USB\VID_24AE&PID_{profile.Pid:X4}\{serial}", "USB")]);
                return new() { Path = path, Vid = Vendor, Pid = profile.Pid, Product = name.Length == 0 ? product : name,
                    UsagePage = 0xFF00, Usage = 2, Input = profile.ReportLength, Output = profile.ReportLength };
            }
            var target = Channel("A", "mi_01&col03");
            var other = Channel("B", "mi_01&col03");
            var ambiguous = Channel("A", "mi_01&col04");
            var wrongUsage = Channel("A", "mi_01&col05");
            wrongUsage.Usage = 14;
            string instance = InstanceScope.ForPath(target.Path, "");
            if (profile == Vt3ProV2)
            {
                target.Output = 0;
                Check(SelectChannel(profile, instance, [target, wrongUsage]) == target,
                    "original VT3 PRO V2 input-only collection remains readable");
                target.Output = profile.ReportLength;
            }
            Check(SelectChannel(profile, instance, [target, other, wrongUsage]) == target &&
                SelectChannel(profile, instance, [other]) == null &&
                SelectChannel(profile, instance, [target, ambiguous]) == null, $"unique physical HID collection {profile.Pid:X4}");

            var trace = new BatteryReplay.Trace();
            var link = new Input(otherMouse, offline, frame);
            var reading = Read(profile, new ExpansionWire(link, profile.ReportLength, 0), trace);
            Check(reading.Level == level && reading.Model == profile.Model,
                $"wait skips wrong frames {profile.Pid:X4}");
            var silent = new Input(offline);
            try
            {
                Read(profile, new ExpansionWire(silent, profile.ReportLength, 0), null!);
                Check(false, "silent receiver");
            }
            catch (IOException)
            {
                Check(silent.Now == ListenTimeoutMs, $"silent receiver has a deadline {profile.Pid:X4}");
            }
            var bucket = new HidDiscovery.Bucket { InstanceId = instance, Vid = Vendor, Pid = profile.Pid,
                Product = product, Path = target.Path };
            var buckets = new Dictionary<string, HidDiscovery.Bucket> { [instance] = bucket };
            HidDiscovery.QueryExtraDevices(buckets, [target, other], false, null,
                (_, _, _, _, _, _) => ReferenceBatteryProtocol.Reading.Failed("silent"));
            Check(bucket.ToDevice() == null, $"a plugged-in receiver alone does not create a mouse {profile.Pid:X4}");
            HidDiscovery.QueryExtraDevices(buckets, [target, other], false, null,
                (_, _, _, _, _, _) => reading);
            Check(bucket.ToDevice() is { Kind: DeviceKind.Mouse, ReceiverDiscovered: true, PeripheralConfirmed: true } device &&
                device.Name == profile.Model && device.Level == level, $"live reading reaches device list {profile.Pid:X4}");

            var layout = new BatteryReplay.Collection("r1", 1, Vendor, profile.Pid, product, 0xFF00, 2,
                profile.ReportLength, profile.ReportLength, 0, false, false,
                InterfaceLabel: "MI_01/COL_03", ReportIds: $"IN[{profile.ReportId:X2}] OUT[] FEATURE[]");
            var query = new BatteryReplay.Query("r1", null, profile.Reader, reading.Status.ToString(), "receiver", 99, trace.Snapshot());
            var replay = BatteryReplay.Replay(query, [layout]);
            Check(replay.Percent == level && replay.Charging == charging && replay.Model == profile.Model,
                $"replay recomputes fields {profile.Pid:X4}");
            Check(BatteryReplay.Replay(query, [layout with { Pid = 0x1417 }]).Percent == null &&
                BatteryReplay.Replay(query, [layout with { Receiver = "r2" }]).Percent == null &&
                BatteryReplay.Replay(query, [layout, layout with { Interface = 2 }]).Percent == null,
                $"replay enforces receiver and descriptor {profile.Pid:X4}");
        }

        Verify(Vt3V2, "072004F00AF00A0164000301006246010202BB", 100, null, "Rapoo Gaming Device");
        Verify(Vt3ProV2, "07400008070807015400030100A546100202B5", 84, false, "Rapoo Gaming Device");
        Verify(Vt3ProV2, "07400008070807025500030100A546100202A3", 85, true, "Rapoo Gaming Device");
        Verify(Vt3ProV2, "07400008070807026400030100A546100202A3", 100, true, "Rapoo Gaming Device");
        Verify(Vt9Pro1601, "BBB04320030155", 85, null, "HID KEYBOARD DEVICE");
        Verify(Vt9Pro1211, "BBB05120030126", 38, null, "Rapoo Gaming Device");
        Check(Decode(Vt9Pro1601, Convert.FromHexString("BBB04320030154"))?.Level == 84 &&
            Decode(Vt9Pro1211, Convert.FromHexString("BBB04320030154")) == null,
            "1601 discharge observation cannot confirm the 1211");
        Check(Decode(Vt9Pro1k, Convert.FromHexString("BBB04240060260")) is { Level: 96, ChargingKnown: true, Charging: true } &&
            Decode(Vt9Pro1k, Convert.FromHexString("BBB04240060162")) is { Level: 98, ChargingKnown: true, Charging: false },
            "1K charging and unplugged reports");
        byte[] legacy = Convert.FromHexString("BBB00000000025");
        Check(Decode(Vt9Pro1k, Convert.FromHexString("BBB04240060062")) == null && Decode(Vt9Pro1k, legacy) == null &&
            Decode(Vt9Pro1k, legacy, allowLegacyReplay: true) is { Level: 37, ChargingKnown: false },
            "existing redacted 1K reports replay without creating a live measurement");
        return checks;
    }

    private sealed class Input(params byte[][] frames) : ReferenceBatteryProtocol.ILink
    {
        private readonly Queue<byte[]> queue = new(frames);
        public long Now { get; private set; }
        public byte[]? Read(int timeoutMs)
        {
            if (queue.TryDequeue(out var frame)) return frame;
            Now += timeoutMs;
            return null;
        }
        public bool Write(byte[] request, int timeoutMs) => throw new InvalidOperationException("Unexpected Output");
        public bool SetFeature(byte[] request) => throw new InvalidOperationException("Unexpected Feature write");
        public byte[]? GetFeature(byte reportId, int length) => throw new InvalidOperationException("Unexpected Feature read");
        public void Delay(int milliseconds) => Now += milliseconds;
    }
}
