using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Services.Detection;

internal static class KeyboardExpansionTransactions
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool ok,string name)
        {
            if (!ok) throw new InvalidOperationException("Keyboard transactions: " + name);
            checks++;
        }
        bool Reject(Action action)
        {
            try { action(); return false; }
            catch (Exception ex) when (ex is IOException or InvalidDataException) { return true; }
        }
        byte[] Frame(int size,params (int At,byte Value)[] fields)
        {
            var b = new byte[size];
            foreach (var (at,value) in fields) b[at] = value;
            return b;
        }
        KeyboardExpansionWire Wire(Input link,int input,int output,byte id = 0,
            int feature = 0,byte featureId = 0,ushort revision = 0) =>
            new(link,input,output,feature,id,id,featureId,revision);

        ReferenceBatteryProtocol.Reading Logitech(bool identityChanges, bool twoKeyboards,
            string name = "MX Mechanical Mini", bool loseFragment = false, BatteryReplay.Trace? trace = null,
            ushort? pairing = null, bool pairingChanges = false)
        {
            int samples = 0, identities = 0, pairingReads = 0;
            byte[] modelBytes = Encoding.UTF8.GetBytes(name);
            var longInput = new Input(_ => throw new InvalidDataException("Unexpected long-channel write"));
            var shortInput = new Input(packet =>
            {
                if (pairing is ushort wpid && packet.AsSpan().SequenceEqual(new byte[] { 0x10, 0xFF, 0x83, 0xB5, 0x21, 0, 0 }))
                {
                    if (++pairingReads == 2 && pairingChanges) wpid ^= 1;
                    longInput.Enqueue(Frame(20, (0, 0x11), (1, 0xFF), (2, 0x83), (3, 0xB5), (4, 0x21),
                        (7, (byte)(wpid >> 8)), (8, (byte)wpid), (11, 1)));
                    return [];
                }
                if (packet.Length != 7 || packet[0] != 0x10 || (packet[3] & 0x0f) == 0)
                    throw new InvalidDataException("Invalid HID++ request");
                int slot = packet[1];
                if (slot != 2 && !(twoKeyboards && slot == 5)) return [];

                byte feature = packet[2], function = (byte)(packet[3] >> 4);
                if (loseFragment && feature == 8 && function == 1 && packet[4] != 0) return [];
                byte[] parameters = (feature, function) switch
                {
                    (0, 1) => [2, 0, packet[6]],
                    (0, 0) when packet[4] == 0 && packet[5] == 5 => [8],
                    (0, 0) when packet[4] == 0 && packet[5] == 3 => [9],
                    (0, 0) when packet[4] == 0x10 && packet[5] == 4 => [10],
                    (8, 2) => [0],
                    (8, 0) => [(byte)modelBytes.Length],
                    (8, 1) => modelBytes.Skip(packet[4]).Take(16).ToArray(),
                    (9, 0) => [1, 2, 3, 4, (byte)(identityChanges ? ++identities : 5)],
                    (10, 1) => [(byte)(60 + ++samples), 4, 2, 0],
                    _ => throw new InvalidDataException("Unexpected HID++ keyboard feature")
                };
                var reply = Frame(20, (0, 0x11), (1, packet[1]), (2, feature), (3, packet[3]));
                parameters.CopyTo(reply, 4);
                var oldReply = reply.ToArray();
                oldReply[3] ^= 1;
                oldReply[4] = 99;
                longInput.Enqueue(oldReply);
                longInput.Enqueue(reply);
                return [];
            });
            return KeyboardExpansionLogitech.Read(new(shortInput, 7, 7, 0, 0x10, 0x10, 0, trace: trace),
                new(longInput, 20, 20, 0, 0x11, 0x11, 0, trace: trace), pairing.HasValue);
        }

        var logiTrace = new BatteryReplay.Trace();
        Check(Logitech(false, false, trace: logiTrace) is
            { Level: 62, Charging: true, Identity: not null, Model: "Logitech MX Mechanical Mini" },
            "HID++ correlates long replies and takes the second fresh battery sample");
        Check(logiTrace.Snapshot().Count(s => s.Stage == "keyboard-input" && s.Hex != null &&
            (s.Hex.Substring(4, 2) == "09" || s.Hex.Substring(4, 2) == "08" && s.Hex[6] is '0' or '1') &&
            s.Hex[8..].All(c => c == '0')) == 5, "HID++ diagnostic omits name and unit identifiers");
        foreach (string model in new[] { "MX Keys", "MX Keys S", "MX Keys Mini", "MX Mechanical",
            "ERGO K860", "K380", "K380s", "K580", "K780", "Craft", "K375s", "K850" })
            Check(Logitech(false, false, model).Model == "Logitech " + model, "HID++ reports model " + model);
        Check(Logitech(false, false, "Logitech MX Keys S").Model == "Logitech MX Keys S", "HID++ preserves a single brand prefix");
        Check(Reject(() => Logitech(false, false, "Logitech Wireless Keyboard")) &&
            Reject(() => Logitech(false, false, name: "MX\u0000 Keys")) &&
            Reject(() => Logitech(false, false, name: "")) &&
            Reject(() => Logitech(false, false, name: new string('x', 65))) &&
            Reject(() => Logitech(false, false, loseFragment: true)), "HID++ rejects generic, malformed and missing names");
        Check(Reject(() => Logitech(true, false)), "HID++ rejects a replaced paired keyboard");
        Check(Reject(() => Logitech(false, true)), "HID++ refuses to merge two keyboard slots");

        foreach (var (wpid, model) in new (ushort, string)[] { (0x4003, "K270"), (0x400D, "K230"), (0x400E, "K400"),
            (0x4024, "K400"), (0x4023, "MK270"), (0x4032, "K830"), (0x404D, "K400 Plus"), (0x405B, "K780"),
            (0x4061, "K375s"), (0x4066, "Craft") })
            Check(Logitech(false, false, "Wireless Keyboard", pairing: wpid) is { Level: 62 } paired &&
                paired.Model == "Logitech " + model, "HID++ 2.0 receiver pairing identifies " + model);
        Check(Reject(() => Logitech(false, false, "Wireless Keyboard", pairing: 0x4321)) &&
            Reject(() => Logitech(false, false, "Wireless Keyboard", pairing: 0x4003, pairingChanges: true)),
            "HID++ rejects unknown or changed receiver identity with generic name");
        foreach (ushort receiver in new ushort[] { 0xC52B, 0xC532, 0xC52E, 0xC52F, 0xC534 })
            Check(VendorProtocol.ExtraKeyboardFamily(0x046D, receiver, "USB Receiver") == "Logi" &&
                KeyboardExpansionLogitech.SupportsPairingRegisters(receiver), "pairing register receiver route");
        Check(!KeyboardExpansionLogitech.SupportsPairingRegisters(0xC548) &&
            !KeyboardExpansionLogitech.SupportsPairingRegisters(0xC547), "Bolt and Lightspeed retain their existing HID++ route");

        ReferenceBatteryProtocol.Reading LegacyLogitech(ushort wpid, bool replace = false, byte levelBand = 5,
            byte kind = 1, BatteryReplay.Trace? trace = null, byte pingError = 1)
        {
            int identityReads = 0;
            var longInput = new Input(_ => throw new InvalidDataException("Unexpected long-channel write"));
            var shortInput = new Input(packet =>
            {
                if (packet[2] == 0x83 && packet[1] == 0xFF && packet[3] == 0xB5)
                {
                    if (packet[4] == 0x20)
                    {
                        longInput.Enqueue(Frame(20, (0, 0x11), (1, 0xFF), (2, 0x83), (3, 0xB5), (4, 0x21),
                            (7, 0x20), (8, 0x11), (11, 1)));
                        longInput.Enqueue(Frame(20, (0, 0x11), (1, 0xFF), (2, 0x83), (3, 0xB5), (4, 0x20),
                            (7, (byte)(wpid >> 8)), (8, (byte)wpid), (11, kind)));
                    }
                    else if (packet[4] == 0x30)
                    {
                        byte id = (byte)(replace ? ++identityReads : 1);
                        longInput.Enqueue(Frame(20, (0, 0x11), (1, 0xFF), (2, 0x83), (3, 0xB5), (4, 0x30),
                            (5, id), (6, 0x34), (7, 0x56), (8, 0x78)));
                    }
                    return [];
                }
                if (packet.AsSpan().SequenceEqual(new byte[] { 0x10, 1, 0x81, 0x07, 0, 0, 0 }))
                    return [Frame(7, (0, 0x10), (1, 1), (2, 0x81), (3, 0x07), (4, levelBand), (5, 0x21))];
                if (packet[2] == 0 && (packet[3] & 0xF0) == 0x10)
                    return packet[1] == 1 ? [Frame(7, (0, 0x10), (1, 1), (2, 0x8F), (4, packet[3]), (5, pingError))] : [];
                throw new InvalidDataException("Unexpected HID++ 1.0 command");
            });
            return KeyboardExpansionLogitech.Read(new(shortInput, 7, 7, 0, 0x10, 0x10, 0, trace: trace),
                new(longInput, 20, 20, 0, 0x11, 0x11, 0, trace: trace), true);
        }

        foreach (var (wpid, model) in new (ushort, string)[] { (0x2007, "K340"), (0x2008, "MK700"), (0x200A, "K350"),
            (0x200F, "MK320"), (0x2010, "K800"), (0x2011, "K520") })
            Check(LegacyLogitech(wpid) is { Level: 50, IsBatteryEstimated: true, Charging: true } legacy &&
                legacy.Model == "Logitech " + model, "HID++ 1.0 coarse battery for " + model);
        Check(Reject(() => LegacyLogitech(0x2011, replace: true)) &&
            Reject(() => LegacyLogitech(0x2011, levelBand: 0)) &&
            Reject(() => LegacyLogitech(0x2011, kind: 2)) && Reject(() => LegacyLogitech(0x2222)),
            "HID++ 1.0 rejects changed, unknown, non-keyboard or sleeping paired slots");
        var offlineTrace = new BatteryReplay.Trace();
        Check(Reject(() => LegacyLogitech(0x2011, trace: offlineTrace, pingError: 9)) &&
            !offlineTrace.Snapshot().Any(s => s.Hex?.StartsWith("10FF83B5", StringComparison.Ordinal) == true),
            "HID++ 1.0 does not query a paired slot that reports offline");
        var legacyTrace = new BatteryReplay.Trace();
        LegacyLogitech(0x2011, trace: legacyTrace);
        var identityReplies = legacyTrace.Snapshot().Where(s => s.Stage == "keyboard-input" &&
            s.Hex?.StartsWith("11FF83B5", StringComparison.Ordinal) == true).ToArray();
        Check(identityReplies.Length == 4 && identityReplies.All(s => s.Hex![8..].All(c => c == '0')),
            "HID++ 1.0 report redacts receiver's paired identity bytes");

        int statusCount = 0,batteryCount = 0;
        var atk = new Input(packet =>
        {
            if (packet.Length != 33 || packet[0] != 0) throw new InvalidDataException("Wrong HFD framing");
            if (packet[1] == 0xAA && packet[2] == 0xFD)
            { statusCount++; return [Frame(32,(0,0x55),(1,0xFD),(2,1))]; }
            if (packet[1] != 2 || packet[2] != 0x96 || packet[3] != 0x24)
                throw new InvalidDataException("Undocumented HFD command");
            batteryCount++;
            return [Frame(32,(0,2),(1,0x96),(2,0x24),(3,(byte)(60 + batteryCount)))];
        });
        Check(KeyboardExpansionAtk.Read(Wire(atk,32,33),false).Level == 62 &&
            statusCount == 3 && batteryCount == 2,"ATK final fresh reading and online recheck");
        statusCount = 0;
        var atkDisconnect = new Input(packet => packet[1] == 0xAA
            ? [Frame(32,(0,0x55),(1,0xFD),(2,(byte)(++statusCount == 3 ? 2 : 1)))]
            : [Frame(32,(0,2),(1,0x96),(2,0x24),(3,64))]);
        Check(Reject(() => KeyboardExpansionAtk.Read(Wire(atkDisconnect,32,33),false)),
            "ATK final disconnect rejects earlier valid battery");

        byte[] HubInfo(ushort pid,byte level) => Frame(56,(4,0xA6),(5,0x38),
            (6,(byte)pid),(7,(byte)(pid >> 8)),(12,1),(17,level),(18,1));
        Input Hub(ushort board,bool change = false,bool disconnect = false, byte charge = 1,
            ushort vendor = 0x38A6, byte? percent = null, bool shortReply = false)
        {
            int reads = 0;
            return new Input(packet =>
            {
                if (packet.Length != 33 || packet[1] != 0xAA || packet[2] != 0x10)
                    throw new InvalidDataException("Unexpected HUB command");
                int count = packet[3],at = packet[4] | packet[5] << 8;
                if (count != Math.Min(24,56 - at)) throw new InvalidDataException("Wrong HUB block range");
                int round = reads++ / 3;
                byte[] data = HubInfo((ushort)(change && round == 1 ? 0x2738 : board),(byte)(77 + round));
                data[4] = (byte)vendor;
                data[5] = (byte)(vendor >> 8);
                if (percent.HasValue && round == 1) data[17] = percent.Value;
                data[18] = charge;
                var reply = Frame(32,(0,0x55),(1,0x10),(2,(byte)count),(3,(byte)at));
                Array.Copy(data,at,reply,8,count);
                if (shortReply && reads == 6) return [reply[..^1]];
                return disconnect && reads == 6 ? [reply,new byte[] {0x55,0xFC,6}] : [reply];
            });
        }
        var he = KeyboardExpansionAulaHub.Read(Wire(Hub(0x2729, charge:2),32,33),0xFEFE,"AULA F75 HE Dongle",false);
        Check(he is { Level:78, Charging:true, ChargingKnown:true, Identity:"38A6:2729" }, "HE state 2 and paired identity");
        Check(Reject(() => KeyboardExpansionAulaHub.Read(Wire(Hub(0x80A2),32,33),0xFEFE,
            "MINI 60 HE PRO Dongle",false)), "MINI rejects matching board PID with different vendor");
        Check(KeyboardExpansionProfiles.Find(0x391D,0x2A07,"VGN Neon75 Turbo2.4G")?.Family == "Neon" &&
            KeyboardExpansionProfiles.Find(0x385D,0x2A05,"VGN Neon75 Air 2.4G") == null &&
            KeyboardExpansionProfiles.Find(0x391D,0x2A07,"Unknown") == null, "Neon Turbo requires correct name and VID");
        var hub = KeyboardExpansionAulaHub.Read(Wire(Hub(0x2712),32,33),0xFEFC,"AULA F87ProV2C Dongle",false);
        Check(hub.Level == 78 && hub.Model == "AULA F87 Pro V2 C" &&
            hub.Identity == "38A6:2712" && !hub.ChargingKnown,"AULA verifies board and suppresses unverified charging");
        Check(Reject(() => KeyboardExpansionAulaHub.Read(Wire(Hub(0x9999),32,33),0xFEFC,
            "AULA F87ProV2C Dongle",false)),"AULA rejects another board on shared receiver");
        Check(Reject(() => KeyboardExpansionAulaHub.Read(Wire(Hub(0x2712,true),32,33),0xFEFC,
            "AULA F87ProV2C Dongle",false)),"AULA rejects board replacement");
        Check(Reject(() => KeyboardExpansionAulaHub.Read(Wire(Hub(0x2712,disconnect:true),32,33),0xFEFC,
            "AULA F87ProV2C Dongle",false)),"AULA invalidating event in final queue rejects battery");

        void CheckWin60()
        {
            // 诊断中的两个厂商集合。设备信息响应为合成帧，原始报告处于安全模式。
            const string win = "MINI60HE MAX Dongle";
            const ushort vid = 0x0C45, pid = 0xFEFC;
            var winProfile = KeyboardExpansionProfiles.Find(vid, pid, win)!;
            Check(DeviceRoutes.IsKnown(vid, pid, win) && DeviceRoutes.Find(vid, pid, win) is
                { Kind: DeviceKind.Keyboard, Transport: "2.4G", Reader: "ExtraKeyboard:AulaHub" }, "WIN60 routed as keyboard");
            Check(!DeviceRoutes.IsKnown(vid, pid, "WIN60") && !DeviceRoutes.IsKnown(vid, pid, "MINI60HE MAX Dongle 2") &&
                !DeviceRoutes.IsKnown(vid, pid, "AK820MAX"), "shared FEFC needs exact product");
            var port = new HidDiscovery.VendorCollectionInfo
            {
                Path = @"\\?\hid#vid_0c45&pid_fefc&mi_02#demo", Vid = vid, Pid = pid, Product = win,
                UsagePage = 0xFF80, Usage = 1, Input = 33, Output = 33
            };
            Check(winProfile.Matches(port), "WIN60 MI_02");
            port.Usage = 0x71;
            Check(!winProfile.Matches(port), "WIN60 rejects adjacent usage");
            port.Usage = 1;
            port.Input = port.Output = 65;
            Check(!winProfile.Matches(port), "WIN60 rejects 65-byte channel");
            port.Input = port.Output = 33;
            port.Path = port.Path.Replace("mi_02", "mi_03");
            Check(!winProfile.Matches(port), "WIN60 wrong interface despite matching shape");
            port.Path = port.Path.Replace("mi_03", "mi_02");
            Check(Reject(() => winProfile.ValidateIds(port, [1], [0], [], out _, out _, out _)), "wrong report ID");
            ReferenceBatteryProtocol.Reading Win(Input io, BatteryReplay.Trace? trace = null) =>
                KeyboardExpansionProfiles.Read(winProfile, new(io, 32, 33, 0, 0, 0, 0, trace: trace));
            foreach (var (level, status) in new (byte, byte)[] { (0,0), (61,0), (63,1), (74,2), (100,0), (100,1) })
            {
                var io = Hub(0x80A1, vendor:vid, charge:status, percent:level);
                var result = Win(io);
                Check(result.Level == level && result.ChargingKnown && result.Charging == (status != 0) &&
                    !result.IsBatteryEstimated && result.Identity == "0C45:80A1", "WIN60 exact second reading");
                Check(io.Outputs.Count == 6 && io.Outputs.Select(p => p[4]).SequenceEqual(new byte[] {0,24,48,0,24,48}) &&
                    io.Outputs.All(p => p[0] == 0 && p[7] == (p[4] == 48 ? 1 : 0)), "WIN60 read-only block sequence");
            }
            foreach (var bad in new[] { Hub(0x80A1), Hub(0x80A2, vendor:vid), Hub(0x80A1, vendor:vid, charge:3),
                Hub(0x80A1, vendor:vid, percent:101), Hub(0x80A1, vendor:vid, disconnect:true),
                Hub(0x80A1, vendor:vid, change:true), Hub(0x80A1, vendor:vid, shortReply:true), new Input(_ => []) })
                Check(Reject(() => Win(bad)), "WIN60 invalid, absent or interrupted response");
            InstanceScope.BeginScan();
            var id = InstanceScope.Register(port.Path, [(@"USB\VID_0C45&PID_FEFC\DEMO","")]);
            var bucket = new HidDiscovery.Bucket { InstanceId = id, Vid = vid, Pid = pid, Product = win, Kind = DeviceKind.Mouse };
            var buckets = new Dictionary<string,HidDiscovery.Bucket> { [id] = bucket };
            HidDiscovery.QueryExtraDevices(buckets, [port], true, null, (_,_,_,_,_,_) =>
                throw new Exception("safe mode"));
            Check(bucket.ToDevice() is { Level: -1, Kind: DeviceKind.Keyboard, PeripheralConfirmed:false,
                ReceiverDiscovered:true } && bucket.BatteryFailures.Any(x => x.Contains("安全模式")), "WIN60 safe mode");
            var savedScan = BatteryReplay.Current;
            try
            {
                foreach (byte status in new byte[] { 1, 0 })
                {
                    var scan = BatteryReplay.Current = new BatteryReplay.Scan();
                    scan.AddCollection(id,port.Path,vid,pid,win,0xFF80,1,33,33,0,false);
                    HidDiscovery.QueryExtraDevices(buckets, [port], false, null,
                        (_,_,_,_,_,trace) => Win(Hub(0x80A1,vendor:vid,charge:status,percent:63),trace));
                    var detected = bucket.ToDevice();
                    Check(detected is { Kind:DeviceKind.Keyboard, Transport:"2.4G", Level:63, PeripheralConfirmed:true,
                        IsBatteryEstimated:false } && detected.Charging == (status == 1), "WIN60 device snapshot");
                    scan.Detected.Add(detected);
                    var capture = scan.Finish(null);
                    var winQuery = capture.Queries.Single();
                    Check(capture.Observations.Single().Charging == (status == 1) &&
                        winQuery.Samples.All(s => s.Hex == null || s.Stage == "win60-power" && s.Hex.Length == 4),
                        "WIN60 report contains no raw identity blocks");
                    var replay = BatteryReplay.Replay(winQuery, capture.Collections);
                    Check(replay.Percent == 63 && replay.Charging == (status == 1) && replay.ValueKind == "validated-summary",
                        "WIN60 sanitized summary");
                    Check(BatteryReplay.Replay(winQuery with { ObservedPercent = 0 }, capture.Collections).Percent == null &&
                        BatteryReplay.Replay(winQuery, [capture.Collections[0], capture.Collections[0]]).Percent == null,
                        "WIN60 reject inconsistent summary or ambiguous collections");
                }
            }
            finally { BatteryReplay.Current = savedScan; }
            HidDiscovery.QueryExtraDevices(buckets, [port], false, null, (_,_,_,_,_,_) =>
                ReferenceBatteryProtocol.Reading.Failed("offline"));
            Check(bucket.ToDevice() is { Level:-1, Charging:false, PeripheralConfirmed:false }, "WIN60 drops old data");

        }
        CheckWin60();

        Input Rf32(bool corrupt) => new Input(_ =>
            [Frame(32,(0,0x20),(1,1),(3,91),(31,(byte)(corrupt ? 0 : 124)))]);
        Check(KeyboardExpansionNova.Read(Wire(Rf32(false),32,33),true).Level == 91 &&
            Reject(() => KeyboardExpansionNova.Read(Wire(Rf32(true),32,33),true)), "AK820 MAX requires a valid response checksum");
        int byReads = 0;
        var by = new Input(packet =>
        {
            if (packet.Length != 20 || !packet.AsSpan(0,3).SequenceEqual(new byte[] {19,74,1}) ||
                packet[19] != 94) throw new InvalidDataException("Wrong BY query");
            var reply = Frame(20,(0,19),(1,74),(2,1),(4,2),(5,(byte)(80 + ++byReads)),(6,0x11));
            reply[19] = unchecked((byte)reply.Take(19).Sum(v => (int)v));
            return [reply];
        });
        var byResult = KeyboardExpansionMchoseBy.Read(Wire(by,20,20,19));
        Check(byResult.Level == 82 && byResult.ChargingKnown && byResult.Charging && byResult.Model == null,
            "MCHOSE BY uses two checksummed fresh replies with documented high-nibble charging");

        const string k87Product = "MCHOSE 2.4G Wireless";
        var k87Route = ExtraDeviceRoutes.Find(0x05AC, 0x024F, k87Product);
        Check(k87Route?.Reader == KeyboardExpansionK87By.Reader &&
            ExtraDeviceRoutes.Find(0x05AC, 0x024F, "Apple Keyboard") == null &&
            ExtraDeviceRoutes.Find(0x05AC, 0x024F, "2.4G Wireless Receiver")?.Family == "Shared024F",
            "K87 route preserves shared receiver and Apple routing");
        var k87Profile = KeyboardExpansionProfiles.Find(0x05AC, 0x024F, k87Product)!;
        var k87Channel = new HidDiscovery.VendorCollectionInfo
        {
            Path = "hid#vid_05ac&pid_024f&mi_01&col01#instance", Vid = 0x05AC, Pid = 0x024F,
            UsagePage = 0xFF02, Usage = 2, Input = 20, Output = 20, Product = k87Product
        };
        Check(k87Profile.Matches(k87Channel) && k87Profile.RevisionAllowed(0x3000, k87Product) &&
            !k87Profile.RevisionAllowed(0x2007, k87Product) &&
            Reject(() => k87Profile.ValidateIds(k87Channel, [0x13, 0x14], [0x13], [], out _, out _, out _)),
            "K87 requires the observed firmware and sole descriptor report ID");
        k87Channel.UsagePage = 0xFF60;
        Check(!k87Profile.Matches(k87Channel), "K87 rejects other protocols on the shared VID/PID");

        byte[] K87Model(bool expected) => Frame(20, (0, 0x13), (1, 5), (2, 1),
            (4, 6), (5, 3), (9, 1), (10, expected ? (byte)0x35 : (byte)0x77));
        byte[] K87Battery(byte level, byte charge) => Frame(20, (0, 0x13), (1, 0x4A), (2, 1),
            (4, 2), (5, level), (6, charge));

        var k87Trace = new BatteryReplay.Trace();
        var k87 = new Input(packet => packet[1] == 5
            ? [packet, K87Model(true)]
            : [Frame(20, (0, 0x13), (1, 0x0A)), K87Battery(84, 0x10)]);
        var k87Reading = KeyboardExpansionK87By.Read(new KeyboardExpansionWire(k87, 20, 20, 0,
            0x13, 0x13, 0, trace: k87Trace));
        Check(k87Reading is { Level: 84, Charging: true, Model: "MCHOSE K87" } &&
            k87.Outputs.Select(b => b[1]).SequenceEqual(new byte[] {5, 0x4A, 0x4A, 5}) &&
            k87.Outputs.Select(b => b[19]).SequenceEqual(new byte[] {0x19, 0x5E, 0x5E, 0x19}),
            "K87 confirms identity before and after two fresh battery replies");
        var query = new BatteryReplay.Query("receiver-1", null, KeyboardExpansionK87By.Reader, "Charging",
            "MCHOSE K87", 84, k87Trace.Snapshot());
        BatteryReplay.Collection[] channels =
        [
            new("receiver-1", 6, 0x05AC, 0x024F, k87Product, 0xFF02, 2, 20, 20, 0, false, false,
                InterfaceLabel: "MI_01/COL_01", UsbRevision: 0x3000, ReportIds: "IN[13] OUT[13] FEATURE[]"),
            new("receiver-1", 5, 0x05AC, 0x024F, k87Product, 0xFF04, 2, 0, 0, 8, false, false,
                InterfaceLabel: "MI_01/COL_06", UsbRevision: 0x3000, ReportIds: "IN[] OUT[] FEATURE[06]")
        ];
        Check(query.Samples.All(s => s.Stage != "keyboard-input") &&
            BatteryReplay.Replay(query, channels) is { Percent: 84, Charging: true, ValueKind: "captured" },
            "K87 replay uses approved frames and omits unrelated input");
        Check(BatteryReplay.Replay(query, [channels[0], channels[1] with { Receiver = "receiver-2" }]).Percent == null &&
            BatteryReplay.Replay(query with { Samples = query.Samples[..^1] }, channels).Percent == null,
            "K87 replay refuses cross-instance collection or incomplete transaction");
        byte[] Pr60Model() => Convert.FromHexString("1305010003000000013500000000000000000052");
        var compactTrace = new BatteryReplay.Trace();
        var compactInput = new Input(packet => packet[1] == 5 ? [Pr60Model()] : [K87Battery(72, 0x10)]);
        var compactReading = KeyboardExpansionProfiles.Read(k87Profile,
            new KeyboardExpansionWire(compactInput, 20, 20, 0, 0x13, 0x13, 0, 0x3000, compactTrace));
        var compactSamples = compactTrace.Snapshot();
        Check(compactReading is { Level: 72, Charging: true } &&
            compactSamples.Count(s => s.Stage == KeyboardExpansionK87By.CompactModelMatchStage && s.Hex == null) == 2 &&
            BatteryReplay.Replay(query with { ObservedPercent = 72, Samples = compactSamples }, channels).Percent == 72,
            "PR #60 compact model format works live and replays without raw model replies");
        var badCompact = Pr60Model();
        badCompact[^1] ^= 1;
        var corruptCompact = new Input(_ => [badCompact]);
        Check(Reject(() => KeyboardExpansionK87By.Read(Wire(corruptCompact, 20, 20, 0x13))) &&
            corruptCompact.Outputs.Count == 1, "PR #60 compact model checksum is required");
        var other = new Input(_ => [K87Model(false)]);
        Check(Reject(() => KeyboardExpansionK87By.Read(Wire(other, 20, 20, 0x13))) && other.Outputs.Count == 1,
            "K87 sends no battery query when paired to a different model");
        var silent = new Input(_ => []);
        Check(Reject(() => KeyboardExpansionK87By.Read(Wire(silent, 20, 20, 0x13))) && silent.Outputs.Count == 1,
            "K87 times out without probing for battery");
        foreach (var invalid in new[] { K87Battery(101, 0), K87Battery(70, 2), K87Battery(70, 0)[..19] })
            Check(Reject(() => KeyboardExpansionK87By.Read(command => command == 5 ? K87Model(true) : invalid)),
                "K87 rejects invalid percent, status or length");
        var badChecksum = K87Battery(70, 0);
        badChecksum[19] = 0xFF;
        Check(Reject(() => KeyboardExpansionK87By.Read(command => command == 5 ? K87Model(true) : badChecksum)),
            "K87 rejects an invalid nonzero checksum");
        int modelReads = 0;
        Check(Reject(() => KeyboardExpansionK87By.Read(command => command == 5
            ? K87Model(++modelReads == 1) : K87Battery(65, 1))), "K87 rejects a changed final identity");
        Check(KeyboardExpansionK87By.Read(command => command == 5 ? K87Model(true) : K87Battery(0, 1))
            is { Level: 0, Charging: false, ChargingKnown: true }, "K87 accepts zero and distinguishes full from charging");

        Input Glw(bool change)
        {
            int baseReads = 0;
            return new Input(packet =>
            {
                if (packet.Length != 65 || packet[1] != 0x55) throw new InvalidDataException("Wrong GLW header");
                int command = packet[2],count = packet[5],offset = packet[6] | packet[7] << 8;
                if (command != 4 && command != 5) throw new InvalidDataException("GLW settings write");
                var b = Frame(64,(0,0xAA),(1,(byte)command),(4,(byte)count),(5,(byte)offset));
                if (command == 4)
                {
                    baseReads++;
                    byte[] basis = [0,4,2,0,3,1];
                    if (change && baseReads == 2) basis[0] = 1;
                    basis.CopyTo(b,8);
                }
                else
                {
                    if (offset is not (128 or 184)) throw new InvalidDataException("Wrong active physical slot");
                    if (offset == 128) b[8 + 32] = 0x80 | 69;
                }
                return [b];
            });
        }
        Check(KeyboardExpansionGlw.Read(Wire(Glw(false),64,65)) is {Level:69,Charging:true},
            "GLW resolves permutation to physical slot");
        Check(Reject(() => KeyboardExpansionGlw.Read(Wire(Glw(true),64,65))),
            "GLW rejects base change without repairing settings");

        Input Qhw(bool badXor = false,bool wrongBoard = false)
        {
            return new Input(packet =>
            {
                int cmd = packet[4] | packet[5] << 8;
                if (cmd is not (0x0900 or 0x0904)) throw new InvalidDataException("QHW settings write");
                int count = cmd == 0x0900 ? 16 : 2;
                var b = Frame(32,(0,77),(1,1),(2,3),(3,(byte)count),
                    (4,packet[4]),(5,packet[5]),(7,packet[7]));
                if (cmd == 0x0900)
                {
                    b[8] = 0x37; b[9] = 0x38;
                    b[10] = wrongBoard ? (byte)0x23 : (byte)0x25; b[11] = 0x20;
                    b[18] = 2; b[20] = 48;
                }
                else { b[8] = 1; b[9] = 49; }
                byte xor = 0;
                for (int i = 2; i < 8 + count; i++) xor ^= b[i];
                b[8 + count] = badXor ? (byte)(xor ^ 1) : xor;
                return [b];
            });
        }
        Check(KeyboardExpansionQhw.Read(Wire(Qhw(),32,32,77)) is {Level:49,Charging:true,Model:null},
            "G98 checks identity and battery XOR without changing K87");
        Check(Reject(() => KeyboardExpansionQhw.Read(Wire(Qhw(true),32,32,77))),"G98 rejects response XOR mismatch");
        Check(Reject(() => KeyboardExpansionQhw.Read(Wire(Qhw(wrongBoard:true),32,32,77))),
            "G98 does not accept K87-specific downstream board");

        Input Fa09(bool wrongModel)
        {
            return new Input(packet =>
            {
                if (packet.Length != 20 || packet[0] != 19 || packet[2] != 1 ||
                    packet[1] is not (5 or 74)) throw new InvalidDataException("Wrong FA09 query");
                var b = Frame(20,(0,19),(1,packet[1]),(2,1),(4,(byte)(packet[1] == 5 ? 6 : 2)));
                if (packet[1] == 5)
                    new byte[] {3,0,0,0,(byte)(wrongModel ? 3 : 1),0x58}.CopyTo(b,5);
                else { b[5] = 43; b[6] = 0xFF; }
                b[19] = unchecked((byte)b.Take(19).Sum(x => (int)x));
                return [b];
            });
        }
        Check(KeyboardExpansionFa09.Read(Wire(Fa09(false),20,20,19,revision:0x2007)) is
            {Level:43,Model:"AULA F99 Pro",ChargingKnown:false},"F99 runtime identity before and after power");
        Check(Reject(() => KeyboardExpansionFa09.Read(Wire(Fa09(true),20,20,19,revision:0x2007))),
            "F99 shared receiver cannot imply model identity");

        Input RogPair(bool changed)
        {
            int calls = 0;
            return new Input(packet =>
            {
                if (packet.Length != 64 || packet[0] != 1 || packet[1] != 0xA0)
                    throw new InvalidDataException("Wrong ROG pairing query");
                ushort pid = changed && ++calls == 2 ? (ushort)0x1C25 : (ushort)0x1C12;
                return [Frame(64,(0,1),(1,0xA0),(3,1),(5,(byte)pid),(6,(byte)(pid >> 8)),(7,2),(8,4))];
            });
        }
        Input RogPower(bool offline = false) => new(packet =>
        {
            if (packet.Length != 64 || packet[0] != 2 || packet[1] != 0x12 ||
                packet[2] is not (1 or 3)) throw new InvalidDataException("Wrong ROG power command");
            return packet[2] == 3 ? [Frame(64,(0,2),(1,0x12),(2,3),(5,(byte)(offline ? 255 : 1)))] :
                [Frame(64,(0,2),(1,0x12),(2,1),(6,45),(9,1))];
        });
        Check(KeyboardExpansionRog.ReadOmni(Wire(RogPair(false),64,64,1),Wire(RogPower(),64,64,2),true)
            is {Level:45,Model:"ROG Azoth 98 HE / LITE",ChargingKnown:false},"8K pairing and online checks");
        Check(Reject(() => KeyboardExpansionRog.ReadOmni(Wire(RogPair(true),64,64,1),
            Wire(RogPower(),64,64,2),true)),"8K pairing replacement rejects valid earlier power");
        Check(Reject(() => KeyboardExpansionRog.ReadOmni(Wire(RogPair(false),64,64,1),
            Wire(RogPower(true),64,64,2),true)),"8K offline state rejects numeric bytes");

        Input Pmo(bool invalidBattery)
        {
            return new Input(packet =>
            {
                if (packet.Length != 33 || packet[1] != 0xAA || packet[2] is not (0xD0 or 0x10 or 0x11 or 0x30))
                    throw new InvalidDataException("Unexpected PMO command");
                byte command = packet[2];
                var b = Frame(32,(0,0xAA),(1,command),(4,24),(7,0x55));
                if (command == 0xD0) { b[9] = 0xB0; b[10] = 0x36; b[11] = 9; b[12] = 0x30; b[13] = 4; }
                if (command == 0x30) { b[8] = invalidBattery ? (byte)101 : (byte)38; b[9] = 1; }
                return [b];
            });
        }
        var pmo = Pmo(false);
        Check(KeyboardExpansionPmo.Read(Wire(pmo,32,33)) is
            {Level:38,Model:"PMO WAVE 75 RGB",ChargingKnown:false},"PMO scoped session and downstream model");
        var pmoBad = Pmo(true);
        Check(Reject(() => KeyboardExpansionPmo.Read(Wire(pmoBad,32,33))) &&
            pmoBad.Outputs.Any(b => b[2] == 0x11),"PMO battery failure still stops session");

        Input PmoCable(int length, byte type, ushort echoedPid = 0, byte? battery = 89)
        {
            return new Input(packet =>
            {
                byte command = packet[2];
                if (packet.Length != length || packet[0] != 0 || packet[1] != 0xAA ||
                    command is not (0x10 or 0x11 or 0x12 or 0x30) ||
                    packet[5] != (command == 0x30 ? 24 : length == 65 ? 56 : 26))
                    throw new InvalidDataException("Undocumented PMO cable command");
                if (command == 0x30 && !battery.HasValue) return [];
                var reply = Frame(length - 1, (0, 0xAA), (1, command), (4, packet[5]), (7, 0x55));
                if (command == 0x12)
                {
                    reply[19] = type;
                    if (echoedPid != 0)
                    {
                        reply[8] = 0xAA; reply[9] = 0xBB; reply[10] = 0xB0; reply[11] = 0x36;
                        reply[12] = (byte)echoedPid; reply[13] = (byte)(echoedPid >> 8);
                    }
                }
                if (command == 0x30) { reply[8] = battery.GetValueOrDefault(); reply[9] = 1; }
                return [reply];
            });
        }
        foreach (var (pid, type, model) in new (ushort, byte, string)[]
        {
            (0x3004, 101, "PMO Aurora 80"), (0x302B, 102, "PMO P75"),
            (0x3009, 103, "PMO WAVE 75 RGB"), (0x3012, 151, "PMO 80")
        })
        {
            Check(ExtraDeviceRoutes.Find(0x36B0, pid, model) is
                { Family: KeyboardExpansionPmo.CableFamily, DynamicModel: true, Transport: "USB" },
                model + " uses live USB model verification");
            foreach (int length in new[] { 33, 65 })
            {
                var cable = PmoCable(length, type);
                Check(KeyboardExpansionPmo.Read(Wire(cable, length - 1, length), pid) is
                    { Level: 89, ChargingKnown: false } cableReading && cableReading.Model == model &&
                    cable.Outputs.Select(b => b[2]).SequenceEqual(new byte[] { 0x10, 0x12, 0x30, 0x30, 0x11 }),
                    model + " validates the session and both battery replies");
            }
        }
        var pmoEchoedId = PmoCable(65, 2, 0x302B);
        Check(KeyboardExpansionPmo.Read(Wire(pmoEchoedId, 64, 65), 0x302B).Model == "PMO P75",
            "PMO accepts a documented VID/PID echo with firmware-specific type");
        foreach (var pmoInvalid in new[] { PmoCable(65, 0), PmoCable(65, 102), PmoCable(65, 103, 0x302B) })
            Check(Reject(() => KeyboardExpansionPmo.Read(Wire(pmoInvalid, 64, 65), 0x3009)) &&
                pmoInvalid.Outputs.Select(b => b[2]).SequenceEqual(new byte[] { 0x10, 0x12, 0x11 }),
                "PMO closes a shared-PID session when the model is missing or conflicts");
        foreach (byte? level in new byte?[] { null, 0, 101 })
        {
            var pmoFailed = PmoCable(65, 103, battery: level);
            Check(Reject(() => KeyboardExpansionPmo.Read(Wire(pmoFailed, 64, 65), 0x3009)) &&
                pmoFailed.Outputs.Last()[2] == 0x11, "PMO closes after battery timeout or invalid level");
        }

        var direct = new Input(_ => []);
        direct.Feature = packet =>
        {
            if (packet[0] != 0 || packet[1] != 0 || packet[2] != 3 || packet[3] != 7 || packet[4] != 0x80)
                throw new InvalidDataException("Direct A98 must not query receiver A0");
            return Frame(65,(1,2),(2,3),(3,7),(4,0x80),(7,1),(8,39));
        };
        Check(KeyboardExpansionDareu.Read(Wire(direct,0,0,feature:65),0x0051) is {Level:-1,Model:"DAREU A98"},
            "direct A98 uses target zero power command only");

        var lofree = new Input(packet =>
        {
            if (packet.Length != 32 || packet[0] != 4 || packet[3] is not (1 or 2 or 0xAA or 0x1A))
                throw new InvalidDataException("Unexpected Lofree command");
            return packet[3] == 2 ? [] : [Frame(32,(0,4),(3,packet[3]),(8,(byte)(packet[3] == 0x1A ? 52 : 1)))];
        });
        Check(KeyboardExpansionLofree.Read(Wire(lofree,32,32,4)).Level == 52 &&
            lofree.Outputs.Count(b => b[3] == 2) == 5,"Lofree session always stops");
        var lofreeFlood = new Input(_ => []) { Flood = true };
        Check(Reject(() => KeyboardExpansionLofree.Read(Wire(lofreeFlood,32,32,4))) &&
            lofreeFlood.Outputs.Count == 0, "Lofree does not stop a session whose start was never attempted");
        var pmoFlood = new Input(packet =>
        {
            if (packet[2] != 0xD0) return [];
            return new[] { Frame(32,(0,0xAA),(1,0xD0),(9,0xB0),(10,0x36),(11,9),(12,0x30),(13,4)) }
                .Concat(Enumerable.Range(0,32).Select(_ => new byte[32]));
        });
        Check(Reject(() => KeyboardExpansionPmo.Read(Wire(pmoFlood,32,33))) &&
            pmoFlood.Outputs.All(b => b[2] == 0xD0),
            "PMO does not release a session whose initial queue failed");

        var f = KeyboardExpansionIpi.Fragment(5,1,7,new byte[] {1,2,3},20);
        Check(KeyboardExpansionIpi.ParseFragment(f,20) is {Total:5,Current:1,Sync:7} &&
            KeyboardExpansionIpi.ParseFragment(f,20).Payload.SequenceEqual(new byte[] {1,2,3}),
            "IPI fragment counters and checksum");
        f[5] ^= 1;
        Check(Reject(() => KeyboardExpansionIpi.ParseFragment(f,20)),"IPI rejects fragment checksum corruption");

        var channel = new HidDiscovery.VendorCollectionInfo
        {
            Path = @"\\?\hid#vid_0c45&pid_fefc&mi_03&col01#test",Vid = 0x0C45,Pid = 0xFEFC,
            Product = "AULA F87ProV2C Dongle",UsagePage = 0xFF68,Usage = 0x61,Input = 33,Output = 33
        };
        var profile = KeyboardExpansionProfiles.Find(channel.Vid,channel.Pid,channel.Product);
        Check(profile != null && profile.Matches(channel),"exact HUB collection");
        channel.Output = 65;
        Check(!profile!.Matches(channel),"HUB rejects unequal report capacities");
        channel.Output = 33; channel.Product = "AULA F87ProV2D Dongle";
        Check(!profile.Matches(channel),"opened shared-ID product replacement rejected");
        Check(!KeyboardExpansionProfiles.Find(0x3837,0x201B,"MCHOSE 2.4G Wireless")!
            .RevisionAllowed(0x0120,"MCHOSE 2.4G Wireless"),"generic G87 1K name requires documented revision");
        return checks;
    }

    private sealed class Input(Func<byte[],IEnumerable<byte[]>> respond) : ReferenceBatteryProtocol.ILink
    {
        private readonly Queue<byte[]> queue = new();
        private byte[] featureRequest = [];
        internal Func<byte[],byte[]>? Feature;
        internal bool Flood;
        internal readonly List<byte[]> Outputs = new();
        public long Now { get; private set; }
        internal void Enqueue(byte[] report) => queue.Enqueue(report);
        public byte[]? Read(int timeoutMs)
        {
            Now += Math.Max(1,queue.Count == 0 ? timeoutMs : 1);
            return queue.Count == 0 ? Flood ? new byte[32] : null : queue.Dequeue();
        }
        public bool Write(byte[] request,int timeoutMs)
        {
            Outputs.Add((byte[])request.Clone());
            foreach (var b in respond(request)) queue.Enqueue(b);
            return true;
        }
        public bool SetFeature(byte[] request) { featureRequest = request; return true; }
        public byte[]? GetFeature(byte reportId,int length) => Feature?.Invoke(featureRequest);
        public void Delay(int milliseconds) => Now += milliseconds;
    }
}
