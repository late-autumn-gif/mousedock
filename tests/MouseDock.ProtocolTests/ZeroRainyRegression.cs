using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Services.Detection;
internal static class ZeroRainyRegression
{
    internal static int Run()
    {
        int n=0;void Check(bool ok,string why){n++;if(!ok)throw new Exception(why);}
        Check(DeviceRoutes.IsKnown(0x373B,0x1155,"Receiver"),"ZERO candidate enabled");
        Check(DeviceRoutes.IsKnown(0x373B,0x11D8,"ATK Zero"),"Existing verified COMPX profile preserved");
        Check(ZeroRainyProtocol.Candidate(0x320F,0x5088,"Wireless Gaming Keyboard"),"Generic receiver is candidate, not identity");
        // 通用产品串不映射型号：WOB 官方驱动没有任何电量/型号查询命令。
        foreach(string other in new[]{"ATK V75X","VGN V98 Pro","Rainy68","WOB Other","VXE V75"})Check(!ZeroRainyProtocol.Candidate(0x320F,0x5088,other),"Other shared-ID products gated");
        Check(!ZeroRainyProtocol.Channel("",0x320F,0x5088,"Rainy75",0xFF1C,0x92,64,64,64),"Wrong feature caps rejected");
        var atk=new Link(true);var r=ZeroRainyProtocol.Read(atk,0x373B,0x1155,"Receiver");
        Check(r.Level==42 && r.Model=="ATK ZERO" && r.Charging && atk.Commands.SequenceEqual(new byte[]{0x89,0x89,7,7,15}),"Two identities, two batteries, separate charge query");
        var badId=new Link(true){WrongModel=true};r=ZeroRainyProtocol.Read(badId,0x373B,0x1155,"Receiver");
        Check(r.Level==-1 && r.Model==null && !badId.Commands.Contains((byte)7),"CID/MID0/0 not ZERO and no battery query");
        var pending=new Link(true){Pending=true};Check(ZeroRainyProtocol.Read(pending,0x373B,0x1155,"Receiver").Level==42,"Not-ready frame skipped before actual response");
        var missing=new Link(true){MissingSecond=true};Check(ZeroRainyProtocol.Read(missing,0x373B,0x1155,"Receiver").Level==-1,"Second battery required");
        var noCharge=new Link(true){BadCharge=true};r=ZeroRainyProtocol.Read(noCharge,0x373B,0x1155,"Receiver");Check(r.Level==42&&!r.ChargingKnown&&!r.Charging,"Invalid charge cannot create charging");
        foreach(int pct in Enumerable.Range(0,101))foreach(byte state in new byte[]{0,1,2})
        {
            var rainy=new Link(false){Percent=(byte)pct,Charge=state};r=ZeroRainyProtocol.Read(rainy,0x320F,0x5055,"WOB Rainy75");
            Check(r.Level==pct && r.Charging==(state==1) && r.Model=="WOBKEY Rainy 75","Rainy percentage and its own charge enum");
        }
        var generic=new Link(false){Charge=2};r=ZeroRainyProtocol.Read(generic,0x320F,0x5088,"Wireless Gaming Keyboard");
        Check(r.Level==42&&r.Model==null&&!r.ChargingKnown&&!r.Charging,"Shared protocol does not establish Rainy identity/charge semantics");
        var correlation=new Link(false){WrongCode=true};Check(ZeroRainyProtocol.Read(correlation,0x320F,0x5088,"Rainy75").Level==42,"Rainy checksum is not a request nonce and need not echo20");
        var opcode=new Link(false){WrongOpcode=true};Check(ZeroRainyProtocol.Read(opcode,0x320F,0x5088,"Rainy75").Level==-1,"Wrong Rainy opcode rejected");
        InstanceScope.BeginScan();const string aPath="test#rainy#A",bPath="test#rainy#B";
        string a=InstanceScope.Register(aPath,new[]{(@"USB\VID_320F&PID_5088\SYNTHETIC_A","usbccgp")});
        string b=InstanceScope.Register(bPath,new[]{(@"USB\VID_320F&PID_5088\SYNTHETIC_B","usbccgp")});
        var bucket=new HidDiscovery.Bucket{Vid=0x320F,Pid=0x5088,Product="Wireless Gaming Keyboard",InstanceId=a,Kind=DeviceKind.Keyboard};
        var buckets=new Dictionary<string,HidDiscovery.Bucket>{[a]=bucket};
        HidDiscovery.VendorCollectionInfo Channel(string p)=>new(){Vid=0x320F,Pid=0x5088,Product=bucket.Product,Path=p,UsagePage=0xFF1C,Usage=0x92,Input=64,Output=64};
        var channels=new List<HidDiscovery.VendorCollectionInfo>{Channel(aPath),Channel(aPath),Channel(bPath)};int calls=0;
        ReferenceBatteryProtocol.Reading Query(string p,ushort vid,ushort pid){calls++;Check(p==aPath&&InstanceScope.Allows(p)&&!InstanceScope.Allows(bPath),"Exact physical instance");return new(42,false,false,ReferenceBatteryProtocol.State.Online,"synthetic");}
        HidDiscovery.QueryZeroRainy(buckets,channels,false,null,Query);var d=bucket.ToDevice();
        Check(calls==1&&d.Level==42&&d.Name==bucket.Product&&d.ConfirmedModel==""&&!d.PeripheralConfirmed,"Generic keyboard keeps original identity with independent battery");
        calls=0;HidDiscovery.QueryZeroRainy(buckets,channels,true,null,Query);Check(calls==0&&bucket.Battery==-1,"Safe mode no query");
        var prefs=new DevicePreferences(new AppSettings{DisabledRecognitionDeviceIds=new(){a}});
        HidDiscovery.QueryZeroRainy(buckets,channels,false,prefs,Query);Check(calls==0,"Disabled instance no query");
        channels.RemoveAll(c=>c.Path==aPath);HidDiscovery.QueryZeroRainy(buckets,channels,false,null,Query);Check(calls==0,"Other receiver cannot lend collection");
        Check(VendorProtocol.ProbeDevice(0x320F,0x5088,"Alias",false).Exchanges==0,"Export cannot reopen all shared-PID devices");
        Check(VendorProtocol.ReadZeroRainy(aPath,0x320F,0x5088).Level==-1,"Unscoped native call rejected");
        const ushort a9Vid = 0x373B, a9Pid = 0x11DC;
        const string a9Product = "NK mouse 8K NANO dongle";
        const string a9Path = @"\\?\hid#vid_373b&pid_11dc&mi_02&col02#synthetic";
        Check(DeviceRoutes.IsKnown(a9Vid, a9Pid, a9Product) &&
            DeviceRoutes.Find(a9Vid, a9Pid, a9Product)?.Reader == ZeroRainyProtocol.AtkA9Reader,
            "Reported A9 receiver reaches the scoped reader");
        Check(!ZeroRainyProtocol.Candidate(a9Vid, a9Pid, "Wireless mouse") &&
            !ZeroRainyProtocol.Candidate(a9Vid, 0x1216, a9Product),
            "Only the reported receiver product and PID are accepted");
        Check(ZeroRainyProtocol.Channel(a9Path, a9Vid, a9Pid, a9Product, 0xFF05, 1, 64, 64, 0) &&
            !ZeroRainyProtocol.Channel(a9Path.Replace("col02", "col01"), a9Vid, a9Pid, a9Product, 0xFF05, 1, 64, 64, 0) &&
            !ZeroRainyProtocol.Channel(a9Path, a9Vid, a9Pid, a9Product, 0xFFB1, 1, 0, 13, 0),
            "Only the reported A9 collection is accepted");
        Check(VendorProtocol.BuildAtkZeroRequest(0x4A, true).Take(8).SequenceEqual(
            new byte[] { 8, 0xCB, 0x72, 8, 0, 1, 0x4A, 6 }), "A9 identity request targets mouse");
        foreach (byte model in new byte[] { 1, 14, 27 })
        foreach (byte percent in new byte[] { 0, 42, 100 })
        {
            var link = new Link(true) { A9Model = model, Percent = percent };
            var reading = ZeroRainyProtocol.Read(link, a9Vid, a9Pid, a9Product, readDpi: true);
            Check(reading.Level == percent && reading.Model == ZeroRainyProtocol.AtkA9Model &&
                reading.IsBatteryEstimated && reading.ChargingKnown && reading.Charging && reading.Dpi == null &&
                link.Commands.SequenceEqual(new byte[] { 0x4A, 7, 7, 0x0F, 0x4A, 0x17 }),
                "A9 identity surrounds battery reads and does not unlock ZERO DPI");
        }
        foreach (var link in new Link[]
        {
            new(true) { A9Model = 8 }, new(true) { A9Model = 1, HighModelByte = 1 },
            new(true) { A9Model = 1, ShortIdentity = true }, new(true) { A9Model = 1, WrongMarker = true },
            new(true) { A9Model = 1, Truncated = true }, new(true) { A9Model = 1, NoReply = true }
        })
        {
            var reading = ZeroRainyProtocol.Read(link, a9Vid, a9Pid, a9Product);
            Check(reading.Level == -1 && reading.Model == null && link.Commands.SequenceEqual(new byte[] { 0x4A }),
                "Wrong, incomplete and timed-out identities stop before battery");
        }
        foreach (var link in new Link[]
        {
            new(true) { A9Model = 1, Percent = 101 }, new(true) { A9Model = 1, MissingSecond = true },
            new(true) { A9Model = 1, NextModel = 14 }
        })
        {
            var reading = ZeroRainyProtocol.Read(link, a9Vid, a9Pid, a9Product);
            Check(reading.Level == -1 && reading.Model == null, "A9 rejects invalid battery and changed identity");
        }
        var a9UnknownCharge = ZeroRainyProtocol.Read(new Link(true) { A9Model = 1, BadCharge = true },
            a9Vid, a9Pid, a9Product);
        Check(a9UnknownCharge.Level == 42 && !a9UnknownCharge.ChargingKnown, "Unknown A9 charge retains valid battery");
        var a9Trace = new BatteryReplay.Trace();
        var a9Fluctuation = ZeroRainyProtocol.Read(new Link(true) { A9Model = 1, NextPercent = 99, Voltage = 4038 },
            a9Vid, a9Pid, a9Product, evidence: a9Trace);
        Check(a9Fluctuation is { Level: -1, ChargingKnown: true, Charging: true, Millivolts: 4038, Model: ZeroRainyProtocol.AtkA9Model },
            "A9 inconsistent estimates do not generate a charging percentage");
        var batteryReplies = a9Trace.Snapshot().Where(s => s.Stage == "rx" && s.Sequence == 7).ToArray();
        Check(batteryReplies.Length == 2 && batteryReplies.All(s => s.Length == 10 && s.Hex!.EndsWith("C60F")) &&
            a9Trace.Snapshot().Single(s => s.Stage == "rx" && s.Sequence == 0x0F).Length == 8,
            "A9 report preserves documented voltage bytes without extra packet fields");
        InstanceScope.BeginScan();
        string a9Instance = InstanceScope.Register(a9Path, new[] { (@"USB\VID_373B&PID_11DC\SYNTHETIC_A9", "usbccgp") });
        var a9Bucket = new HidDiscovery.Bucket { Vid = a9Vid, Pid = a9Pid, Product = a9Product,
            InstanceId = a9Instance, Kind = DeviceKind.Mouse };
        var a9Buckets = new Dictionary<string, HidDiscovery.Bucket> { [a9Instance] = a9Bucket };
        var a9Channels = new List<HidDiscovery.VendorCollectionInfo>
        {
            new() { Path = a9Path, Vid = a9Vid, Pid = a9Pid, Product = a9Product,
                UsagePage = 0xFF05, Usage = 1, Input = 64, Output = 64 }
        };
        HidDiscovery.QueryZeroRainy(a9Buckets, a9Channels, false, null, (path, vid, pid) =>
        {
            Check(path == a9Path && InstanceScope.Allows(path), "A9 query is bound to its physical receiver");
            return ZeroRainyProtocol.Read(new Link(true) { A9Model = 14 }, vid, pid, a9Product);
        });
        var a9Device = a9Bucket.ToDevice();
        Check(a9Device.Level == 42 && a9Device.IsBatteryEstimated && a9Device.Name == ZeroRainyProtocol.AtkA9Model &&
            a9Device.Kind == DeviceKind.Mouse && a9Device.ReceiverDiscovered && a9Device.Transport == "2.4G",
            "A9 reading is delivered through regular device discovery");
        HidDiscovery.QueryZeroRainy(a9Buckets, a9Channels, false, null, (_, _, _) => a9Fluctuation);
        Check(a9Bucket.ToDevice() is { Level: -1, Charging: true, IsBatteryEstimated: false, ChargeFull: false },
            "A9 charging state survives discovery when the percentage is withheld");
        foreach (var (pid, mid, confirmedModel) in new (ushort, byte, string)[]
        {
            (0x1264, 14, ZeroRainyProtocol.AtkA9Model),
            (0x124C, 8, ZeroRainyProtocol.VxeR1NkModel)
        })
        {
            string wiredPath = $@"\\?\hid#vid_373b&pid_{pid:x4}&mi_03&col01#synthetic_bitmouse";
            Check(DeviceRoutes.IsKnown(a9Vid, pid, confirmedModel) &&
                DeviceRoutes.Find(a9Vid, pid, confirmedModel) is { Kind: DeviceKind.Mouse, Transport: "有线" },
                "Wired BitMouse has a dedicated route");
            Check(ZeroRainyProtocol.Channel(wiredPath, a9Vid, pid, confirmedModel, 0xFF05, 1, 64, 64, 0) &&
                !ZeroRainyProtocol.Channel(a9Path, a9Vid, pid, confirmedModel, 0xFF05, 1, 64, 64, 0) &&
                !ZeroRainyProtocol.Channel(wiredPath, a9Vid, pid, confirmedModel, 0xFF05, 2, 64, 64, 0) &&
                !ZeroRainyProtocol.Channel(wiredPath, a9Vid, pid, confirmedModel, 0xFF05, 1, 65, 64, 0),
                "Wired BitMouse requires matching HID path and documented collection");

            var wired = new Link(true) { A9Model = mid, Percent = 82, Voltage = 4038 };
            var reading = ZeroRainyProtocol.Read(wired, a9Vid, pid, confirmedModel, readDpi: true);
            Check(reading is { Level: 82, ChargingKnown: true, Charging: true, IsBatteryEstimated: true, Dpi: null } &&
                reading.Millivolts == 4038 && reading.Model == confirmedModel && wired.Commands.SequenceEqual(new byte[] { 0x4A, 7, 7, 15, 0x4A, 0x17 }) &&
                wired.Targets.All(target => target == 0), "Wired BitMouse confirms the model and sends only direct reads");
            var wrongWiredModel = new Link(true) { A9Model = (byte)(mid == 8 ? 14 : 8) };
            Check(ZeroRainyProtocol.Read(wrongWiredModel, a9Vid, pid, confirmedModel) is { Level: -1, Model: null } &&
                wrongWiredModel.Commands.SequenceEqual(new byte[] { 0x4A }),
                "Wired BitMouse refuses another model before battery queries");
            var changedModel = new Link(true) { A9Model = mid, NextModel = (byte)(mid + 1) };
            Check(ZeroRainyProtocol.Read(changedModel, a9Vid, pid, confirmedModel) is { Level: -1, Model: null },
                "Wired BitMouse discards readings after an identity change");

            InstanceScope.BeginScan();
            string usbParent = $@"USB\VID_373B&PID_{pid:X4}\SYNTHETIC_WIRED";
            string wiredInstance = InstanceScope.Register(wiredPath, new[] { (usbParent, "usbccgp") });
            var wiredBucket = new HidDiscovery.Bucket { Vid = a9Vid, Pid = pid, Product = confirmedModel,
                InstanceId = wiredInstance, Kind = DeviceKind.Mouse };
            var wiredBuckets = new Dictionary<string, HidDiscovery.Bucket> { [wiredInstance] = wiredBucket };
            var wiredChannel = new HidDiscovery.VendorCollectionInfo { Path = wiredPath, Vid = a9Vid, Pid = pid,
                Product = confirmedModel, UsagePage = 0xFF05, Usage = 1, Input = 64, Output = 64 };
            int wiredReads = 0;
            ReferenceBatteryProtocol.Reading QueryWired(string path, ushort deviceVid, ushort devicePid)
            {
                ++wiredReads;
                Check(InstanceScope.MatchesUsbInstance(wiredInstance, path, deviceVid, devicePid),
                    "Wired reader scoped to the matching USB parent");
                return reading;
            }
            HidDiscovery.QueryZeroRainy(wiredBuckets, new() { wiredChannel }, false, null, QueryWired);
            Check(wiredReads == 1 && wiredBucket.ToDevice() is
                { Level: 82, Kind: DeviceKind.Mouse, Transport: "有线", ReceiverDiscovered: false, IsBatteryEstimated: true } &&
                wiredBucket.ToDevice().ConfirmedModel == confirmedModel, "Wired BitMouse arrives as its identified USB model");
            string duplicate = wiredPath + "-duplicate";
            InstanceScope.Register(duplicate, new[] { (usbParent, "usbccgp") });
            var duplicateChannel = new HidDiscovery.VendorCollectionInfo { Path = duplicate, Vid = a9Vid, Pid = pid,
                Product = confirmedModel, UsagePage = 0xFF05, Usage = 1, Input = 64, Output = 64 };
            HidDiscovery.QueryZeroRainy(wiredBuckets, new() { wiredChannel, duplicateChannel }, false, null, QueryWired);
            Check(wiredReads == 1 && wiredBucket.Battery == -1, "Wired BitMouse ambiguity blocks queries");
        }
        foreach (var (pid, mid) in new (ushort, byte)[] { (0x11DC, 1), (0x1264, 14), (0x124C, 8) })
        {
            var test = new Link(true) { A9Model = mid, Voltage = 4038, Percent = 82, Dpi = 1600 };
            var result = ZeroRainyProtocol.Read(test, a9Vid, pid, a9Product, readDpi: true);
            Check(result is { DpiValue: 1600, Level: 82, IsBatteryEstimated: true, Charging: true, Millivolts: 4038 } &&
                test.Commands.SequenceEqual(new byte[] { 74, 7, 7, 15, 74, 23, 23, 23, 74 }), "NK scoped readback");
            foreach (byte error in new byte[] { 1, 2, 3 })
            {
                test = new Link(true) { A9Model = mid, Dpi = 1600, DpiError = error, Voltage = 65535 };
                Check(ZeroRainyProtocol.Read(test, a9Vid, pid, a9Product, readDpi: true)
                    is { DpiValue: -1, Level: 42, Millivolts: null }, "wrong block, changed stage or separate axes");
            }
        }
        var shared = new Link(true) { A9Model = 8 };
        Check(!ZeroRainyProtocol.IsBitMouseCandidate(a9Vid, 0x1216, "NK mouse NANO dongle") &&
            ZeroRainyProtocol.Read(shared, a9Vid, 0x1216, "NK mouse NANO dongle").Level == -1 &&
            shared.Commands.Count == 0, "Shared Nano receiver does not inherit VXE R1 NK");
        return n;
    }
    private sealed class Link(bool atk):ReferenceBatteryProtocol.ILink
    {
        public long Now{get;private set;}public Queue<byte[]> Input=new();public List<byte>Commands=new();
        public List<byte> Targets = new();
        public bool WrongModel,Pending,MissingSecond,BadCharge,WrongCode,WrongOpcode;public byte Percent=42,Charge=1;private int batteries;
        public byte A9Model, HighModelByte, NextModel;
        public byte? NextPercent;
        public ushort Voltage;
        public ushort Dpi;
        public byte DpiError;
        public bool ShortIdentity, WrongMarker, Truncated, NoReply;
        private int identityReads;
        public byte[]? Read(int ms){Now+=Math.Max(1,ms);return Input.Count>0?Input.Dequeue():null;}
        public bool Write(byte[] tx,int ms)
        {
            byte command=atk?tx[6]:(byte)0x1A;Commands.Add(command);Input.Enqueue(tx.ToArray());
            if (atk) Targets.Add(tx[5]);
            if (NoReply) return true;
            if (A9Model != 0)
            {
                var reply = new byte[64];
                reply[0] = 8;
                reply[1] = WrongMarker ? (byte)0x71 : (byte)0x72;
                reply[5] = command;
                reply[6] = 1;
                if (command == 0x4A)
                {
                    reply[6] = ShortIdentity ? (byte)5 : (byte)6;
                    reply[8] = 2;
                    reply[9] = ++identityReads > 1 && NextModel != 0 ? NextModel : A9Model;
                    reply[10] = HighModelByte;
                }
                else if (command == 7)
                {
                    if (++batteries > 1 && MissingSecond) return true;
                    reply[7] = batteries > 1 ? NextPercent ?? Percent : Percent;
                    if (Voltage > 0)
                    {
                        reply[6] = 3;
                        reply[8] = (byte)Voltage;
                        reply[9] = (byte)(Voltage >> 8);
                    }
                }
                else if (command == 0x17 && Dpi > 0)
                {
                    reply[6] = 13;
                    reply[7] = DpiError == 1 ? (byte)99 : tx[8];
                    reply[9] = 10;
                    reply[10] = DpiError == 2 && Commands.Count == 8 ? (byte)0 : (byte)2;
                    reply[11] = 8;
                    if (tx[8] == 17)
                    {
                        reply[12] = reply[14] = (byte)Dpi;
                        reply[13] = reply[15] = (byte)(Dpi >> 8);
                        if (DpiError == 3) reply[14]++;
                    }
                }
                else reply[7] = BadCharge ? (byte)2 : Charge;
                Input.Enqueue(Truncated ? reply[..13] : reply);
                return true;
            }
            var r=new byte[64];
            if(atk){r[0]=8;r[5]=command;if(command==0x89){r[8]=WrongModel?(byte)0:(byte)1;r[9]=WrongModel?(byte)0:(byte)1;}else if(command==7){batteries++;if(MissingSecond&&batteries>1)return true;r[7]=Percent;}else r[7]=BadCharge?(byte)255:Charge;
                if(Pending){var waiting=r.ToArray();waiting[2]=1;Input.Enqueue(waiting);}}
            else{r=tx.ToArray();r[7]=1;r[8]=Percent;r[9]=Charge;if(WrongCode)r[1]++;if(WrongOpcode)r[3]=0xFF;}
            Input.Enqueue(r);return true;
        }
        public bool SetFeature(byte[] b)=>throw new Exception();public byte[] GetFeature(byte id,int n)=>throw new Exception();public void Delay(int ms)=>throw new Exception();
    }
}


