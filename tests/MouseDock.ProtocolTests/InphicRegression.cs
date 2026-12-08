using MouseDock.Models;
using MouseDock.Services.Detection;

internal static class InphicRegression
{
    internal static int Run()
    {
        int checks=0;
        void Check(bool value,string message) { checks++; if(!value) throw new Exception(message); }

        // 身份：网页驱动本地桥认 1D57:FA60 / FA65，桌面驱动认 248A/249A 那一组。
        Check(VendorProtocol.IsInphicDevice(0x1D57,0xFA60),"Web bridge receiver FA60");
        Check(VendorProtocol.IsInphicDevice(0x1D57,0xFA65),"Web bridge receiver FA65");
        Check(!VendorProtocol.IsInphicDevice(0x1D57,0xFA61),"Another 1D57 product is not Inphic");
        Check(VendorProtocol.IsInphicDevice(0x248A,0x5C2F),"Desktop 2.4G receiver");
        Check(VendorProtocol.IsInphicDevice(0x249A,0x5C2F),"Alternate 2.4G receiver id");
        Check(VendorProtocol.IsInphicDevice(0x248A,0x5C2E),"Wired IN9 body");
        Check(!VendorProtocol.IsInphicDevice(0x248A,0x1234),"Unknown PID under the shared OEM vendor id");
        Check(!VendorProtocol.IsInphicDevice(0x248A,0x5C2F,"AJAZZ AJ159 P"),"Do not claim the AJAZZ receiver that shares 248A:5C2F");
        Check(VendorProtocol.IsInphicDevice(0x248A,0x5C2F,"Wireless Receiver"),"Unnamed receiver stays with Inphic");
        Check(!VendorProtocol.IsInphicDevice(0x1D57,0xFA65,"DELUX M900 Pro"),"FA65 shared with DELUX is not Inphic");
        Check(VendorProtocol.IsInphicDevice(0x1D57,0xFA65,"Wireless Receiver"),"Unnamed FA65 stays with Inphic");

        // 身份命令 10 的 33 字节应答：型号字段按结构收，不再走白名单。
        byte[] LegacyFrame(string code,byte level=86,byte charging=0,byte online=1)
        {
            var frame=new byte[33];frame[1]=0x10;frame[3]=1;frame[5]=0x0B;
            System.Text.Encoding.ASCII.GetBytes(code).CopyTo(frame,5);
            frame[13]=charging;frame[14]=level;frame[15]=online;return frame;
        }
        // 真机捕获：249A:5C2F 接收器回 00100001 0B J315 85011501 00 56 01 …D6。
        var captured=Convert.FromHexString("001000010B4A3331358501150100560100000000000000000000000000000000D6");
        Check(captured.Length==33 &&
            VendorProtocol.TryParseInphicLegacy(captured,out int jLevel,out bool jCharging,out string jModel) &&
            jLevel==86 && !jCharging && jModel=="J315","Captured J315 frame gives 86 percent and stays not charging");
        Check(VendorProtocol.TryScopedInphicFrame(captured,false,out var jReading) &&
            jReading.Level==86 && !jReading.Charging && jReading.Status==ReferenceBatteryProtocol.State.Online &&
            jReading.Identity=="J315" && jReading.Model=="英菲克 J315",
            "Unknown but structurally valid model shows as Inphic + code, not IN9");
        // 上游 USB M220 握手样本。2.4G 路由、状态变化和超时使用离线样本。
        byte[] m220 = Convert.FromHexString("1000010B4D323230170311010264010000000000000000000000000000000074");
        bool Decode(byte[] bytes, out ReferenceBatteryProtocol.Reading value) =>
            VendorProtocol.TryScopedInphicFrame(bytes, false, out value, 0x249A, 0x5C2F);
        Check(Decode(m220, out var full) && full.Level == 100 && !full.Charging &&
            full.Model == "瓦尔基里 VK M3 Lite", "M220 status 2 keeps reported level");
        byte[] Changed(int index, byte value)
        {
            var bytes = (byte[])m220.Clone();
            bytes[index] = value;
            bytes[31] = (byte)bytes[4..31].Sum(b => b);
            return bytes;
        }
        var chargingM220 = Changed(12, 1);
        Check(Decode(new byte[]{0}.Concat(chargingM220).ToArray(), out var chargeReading) &&
            chargeReading.Charging, "M220 numbered report and charge flag");
        Check(Decode(Changed(13,0),out var empty) && empty.Level == 0, "M220 genuine zero");
        Check(!Decode(Changed(13,101),out _) && !Decode(Changed(14,0),out _) &&
            !Decode(Changed(12,3),out _), "M220 invalid percentage, offline or unknown charge");
        Check(!Decode(m220[..31],out _) && !Decode(Changed(3,10),out _) &&
            !Decode(m220[..31].Append((byte)0).ToArray(),out _), "M220 length, header and checksum");
        Check(!VendorProtocol.TryScopedInphicFrame(m220,false,out _,0x249A,0x1234),
            "M220 on another receiver cannot confirm model");
        Check(!VendorProtocol.TryParseReceiver33Frame(chargingM220,out _,out _,out _,out _),
            "Generic fallback cannot rebrand M220");
        var collection = new BatteryReplay.Collection("rx",1,0x249A,0x5C2F,"Wireless-Receiver",1,0,33,33,0,false,true);
        var write = new BatteryReplay.Sample("write-identity",true,Length:33,Hex:"0010"+new string('0',62));
        var input = new BatteryReplay.Sample("input",true,Length:32,Hex:Convert.ToHexString(chargingM220));
        var query = new BatteryReplay.Query("rx",1,"SharedReceiverGet10","Charging",null,null,[write,input,write,input]);
        Check(BatteryReplay.Replay(query,[collection]) is { Percent:100, Charging:true, Model:"瓦尔基里 VK M3 Lite" },
            "Two M220 responses replay on the owning receiver");
        Check(BatteryReplay.Replay(query with {Samples=[write,input,write]},[collection]).Percent == null &&
            BatteryReplay.Replay(query,[collection with {Mi02=false}]).Percent == null,
            "Second response timeout and wrong interface leave battery unknown");
        var wrongRequest = write with {Hex=new string('0',66)};
        Check(BatteryReplay.Replay(query with {Samples=[write,input,wrongRequest,input]},[collection]).Percent == null &&
            BatteryReplay.Replay(query with {Samples=[write,input,write,input with {Length=33,Hex=Convert.ToHexString(captured)}]},[collection]).Percent == null,
            "Wrong command or a changed receiver identity cannot confirm M220 battery");
        var displayed = new HidDiscovery.Bucket { Vid=collection.Vid, Pid=collection.Pid,
            Product=collection.Product, Kind=MouseDock.Models.DeviceKind.Keyboard, HandledBy=HandledBy.Inphic, AulaModel=chargeReading.Model,
            AulaOnline=true, Battery=chargeReading.Level, Charging=true }.ToDevice();
        Check(displayed.Name == VendorProtocol.VkM3LiteName && displayed.ConfirmedModel == displayed.Name &&
            displayed.Transport == "2.4G" && displayed.Kind == MouseDock.Models.DeviceKind.Mouse &&
            displayed.Level == 100 && displayed.Charging, "M220 receiver presentation");
        foreach (var (code, expected) in new[] { ("M183", ValkyrieGet10Protocol.M2Name), ("E023", ValkyrieGet10Protocol.M3Name) })
        {
            byte[] reply = m220.ToArray();
            System.Text.Encoding.ASCII.GetBytes(code).CopyTo(reply, 4);
            reply[12] = 1;
            reply[13] = 47;
            reply[31] = (byte)reply[4..31].Sum(b => (int)b);
            foreach (ushort pid in new ushort[] { 0x5C2E, 0x5D2E, 0x5E2E })
                Check(VendorProtocol.TryScopedInphicFrame(reply, false, out var usb, 0x248A, pid) &&
                    usb.Model == expected && usb.Level == 47 && usb.Charging, "wired charging retains the actual reported percentage");
            Check(Decode(new byte[] { 0 }.Concat(reply).ToArray(), out var radio) &&
                radio.Model == expected && radio.Identity == code && radio.Level == 47 && radio.ChargingKnown &&
                radio.Charging, "online named VK mouse with charging percentage on shared receiver");
            Check(!VendorProtocol.TryScopedInphicFrame(reply, false, out _, 0x249A, 0x1234) &&
                !VendorProtocol.TryParseInphicLegacy(reply, out _, out _, out _) &&
                !VendorProtocol.TryParseReceiver33Frame(reply, out _, out _, out _, out _),
                "known names cannot fall through to another OEM route");
            var sample = input with { Hex = Convert.ToHexString(reply) };
            Check(BatteryReplay.Replay(query with { Samples = [write, sample, write, sample] }, [collection]) is
                { Percent: 47, Charging: true } replay && replay.Model == expected,
                "two scoped replies replay the actual charging percentage");
            Check(BatteryReplay.Replay(query with { Samples = [write, input, write, sample] }, [collection]).Percent == null,
                "VK model change during battery refresh discards both samples");
            var wired = collection with { Vid = 0x248A, Pid = 0x5D2E };
            Check(BatteryReplay.Replay(query with { Samples = [write, sample, write, sample] }, [wired]) is
                { Percent: 47, Charging: true } usbReplay && usbReplay.Model == expected, "wired replay is scoped to its topology");
            reply[31] ^= 1;
            Check(!Decode(reply, out _), "invalid checksum leaves charge and model unknown");
            reply[14] = 0;
            reply[31] = (byte)reply[4..31].Sum(b => (int)b);
            Check(!Decode(reply, out _), "offline ACK cannot expose a mouse or its old percentage");
        }
        var idle = new HidDiscovery.Bucket { Vid = 0x249A, Pid = 0x5C2F, Product = "Wireless-Receiver",
            Kind = DeviceKind.Mouse, HandledBy = HandledBy.Inphic };
        Check(idle.ToDevice() == null, "the shared receiver alone is not shown as a mouse");
        // 原有已收录型号的解析和显示都不能变。
        foreach(string known in new[]{"M909","M910","IN90"})
        {
            Check(VendorProtocol.TryParseInphicLegacy(LegacyFrame(known),out int knownLevel,out _,out string knownModel) &&
                knownLevel==86 && knownModel==known,"Known model still parses: "+known);
            Check(VendorProtocol.TryScopedInphicFrame(LegacyFrame(known),false,out var knownReading) &&
                knownReading.Model=="英菲克 IN9" && knownReading.Identity==known,"Known model keeps the IN9 label: "+known);
        }
        // M900 是 A9 的代号：结构合法也不归 IN9 身份路径（原始读取路径仍保留它）。
        Check(!VendorProtocol.TryScopedInphicFrame(LegacyFrame("M900"),false,out _),"M900 is not accepted as IN9");
        // 型号字段必须可打印、大写字母开头，后面只能是字母或数字。
        var controlModel=LegacyFrame("J315");controlModel[5]=0x1F;
        Check(!VendorProtocol.TryParseInphicLegacy(controlModel,out _,out _,out _),"Non-printable model head is rejected");
        var controlTail=LegacyFrame("J315");controlTail[8]=0x7F;
        Check(!VendorProtocol.TryParseInphicLegacy(controlTail,out _,out _,out _),"Non-printable model tail is rejected");
        Check(!VendorProtocol.TryParseInphicLegacy(LegacyFrame("j315"),out _,out _,out _),"Lowercase model code is rejected");

        // 原始报告：有编号报告多一个 report id 位；无编号报告直接从机型号开始。
        var numbered = new byte[] { 0x08, VendorProtocol.InphicModelIn9Pro, 0x40, 0x01, 0x50 };
        Check(VendorProtocol.TryParseInphicStatus(numbered,out int level,out bool charging) && level==80 && !charging,"Numbered report gives 80 percent");

        var unnumbered = new byte[] { VendorProtocol.InphicModelIn9Pro, 0x40, 0x01, 0x1E };
        Check(VendorProtocol.TryParseInphicStatus(unnumbered,out level,out charging) && level==30 && !charging,"Report without report id still parses");

        var chargingFrame = new byte[] { 0x08, VendorProtocol.InphicModelIn9Pro, 0x41, 0x03, 0x2A };
        Check(VendorProtocol.TryParseInphicStatus(chargingFrame,out level,out charging) && level==42 && charging,"Status 3 is charging and keeps the percentage");

        var fullFrame = new byte[] { 0x08, VendorProtocol.InphicModelIn9Pro, 0x40, 0x02, 0x00 };
        Check(VendorProtocol.TryParseInphicStatus(fullFrame,out level,out charging) && level==100 && !charging,"Status 2 means full regardless of the percentage byte");

        var zero = new byte[] { 0x08, VendorProtocol.InphicModelIn9Pro, 0x40, 0x01, 0x00 };
        Check(VendorProtocol.TryParseInphicStatus(zero,out level,out _) && level==0,"A real 0 percent must survive");

        foreach (byte percent in new byte[]{1,50,99,100})
        {
            var frame = new byte[] { 0x08, VendorProtocol.InphicModelIn9Pro, 0x40, 0x01, percent };
            Check(VendorProtocol.TryParseInphicStatus(frame,out level,out _) && level==percent,"Valid percentage "+percent);
        }
        foreach (byte percent in new byte[]{101,200,255})
        {
            var frame = new byte[] { 0x08, VendorProtocol.InphicModelIn9Pro, 0x40, 0x01, percent };
            Check(!VendorProtocol.TryParseInphicStatus(frame,out _,out _),"Reject percentage above 100: "+percent);
        }

        Check(!VendorProtocol.TryParseInphicStatus(new byte[5],out _,out _),"All-zero report is not a status frame");
        Check(!VendorProtocol.TryParseInphicStatus(new byte[4],out _,out _),"Truncated report is rejected");
        var otherModel = new byte[] { 0x08, 0xFE, 0x40, 0x01, 0x50 };
        Check(!VendorProtocol.TryParseInphicStatus(otherModel,out _,out _),"Unknown model id is not accepted as Inphic");
        var otherTag = new byte[] { 0x08, VendorProtocol.InphicModelIn9Pro, 0x42, 0x01, 0x50 };
        Check(!VendorProtocol.TryParseInphicStatus(otherTag,out _,out _),"Subcommand other than 0x40/0x41 is ignored");
        var badStatus = new byte[] { 0x08, VendorProtocol.InphicModelIn9Pro, 0x40, 0x04, 0x50 };
        Check(!VendorProtocol.TryParseInphicStatus(badStatus,out _,out _),"Unknown status code is not a fresh reading");

        // 长报告里状态帧可能不在最前面，扫描要能找到。
        var padded = new byte[64];
        padded[10]=0x08; padded[11]=VendorProtocol.InphicModelIn9Pro; padded[12]=0x40; padded[13]=0x03; padded[14]=0x11;
        Check(VendorProtocol.TryParseInphicStatus(padded,out level,out charging) && level==17 && charging,"Status frame inside a longer report is found");

        // 主动查询用的唤醒帧：官方 open 时发的那 10 个字节，长度不足的应用报告长度补齐。
        var wake = VendorProtocol.BuildInphicWakeRequest(10);
        Check(wake.Length==10 && wake[0]==0x0C && wake[1]==0x0A && wake[2]==0x01 && wake[3]==0xFE
              && wake[4]==0x01 && wake[5]==0xFE && wake[6]==0,"Official open-time feature frame");
        Check(VendorProtocol.BuildInphicWakeRequest(34).Length==34,"Pad the wake frame to the declared feature report length");
        Check(VendorProtocol.BuildInphicWakeRequest(34).Skip(10).All(b=>b==0),"Wake frame padding stays zero");
        Check(VendorProtocol.BuildInphicWakeRequest(4).Length==10,"Never truncate the wake frame below its own size");

        // 报告中的 FA60 在 MI_02 上拆成独立 Feature 和 Input 集合。
        Check(VendorProtocol.IsInphicSplitReceiver(0x1D57, 0xFA60), "FA60 uses split HID collections");
        Check(VendorProtocol.IsInphicSplitReceiver(0x1D57, 0xFA65), "FA65 uses split HID collections");
        Check(VendorProtocol.IsInphicSplitFeature(0x0B, 0, 262), "FA60 feature collection");
        Check(VendorProtocol.IsInphicWakeCollection(0x1D57, 0xFA60, null, 0x0B, 0, 262) &&
            !VendorProtocol.IsInphicWakeCollection(0x1D57, 0xFA65, null, 0x0B, 0, 262) &&
            !VendorProtocol.IsInphicWakeCollection(0x1D57, 0xFA60, null, 0x0B, 0, 261), "Wake only the documented FA60 feature collection");
        const string wakeInputPath = "hid#vid_1d57&pid_fa60&mi_02&col03#7&abc&0&0002";
        Check(VendorProtocol.IsInphicWakeSibling(wakeInputPath, "hid#vid_1d57&pid_fa60&mi_02&col04#7&abc&0&0003") &&
            !VendorProtocol.IsInphicWakeSibling(wakeInputPath, "hid#vid_1d57&pid_fa60&mi_02&col04#7&def&0&0003"), "Initialization never crosses USB instances");
        Check(VendorProtocol.IsInphicSplitInput(0x0A, 0, 5), "FA60 input collection");
        Check(!VendorProtocol.IsInphicSplitInput(1, 2, 8), "Mouse movement is not a battery input report");
        Check(VendorProtocol.BuildInphicWakeRequest(262).Skip(10).All(b => b == 0), "Official wake padding for FA60");
        const string inputPath = @"\?\hid#vid_1d57&pid_fa60&mi_02&col03#8&1381d3a6&0&0002#{guid}";
        const string featurePath = @"\?\hid#vid_1d57&pid_fa60&mi_02&col04#8&1381d3a6&0&0003#{guid}";
        Check(VendorProtocol.InphicCollectionParent(inputPath) == VendorProtocol.InphicCollectionParent(featurePath),
            "Split collections from the same receiver pair together");
        Check(VendorProtocol.InphicCollectionParent(inputPath) !=
            VendorProtocol.InphicCollectionParent(featurePath.Replace("1381d3a6", "1381d3a7")),
            "Different receiver instances do not pair");
        var receiver = new HidDiscovery.Bucket
        {
            Vid = 0x1D57, Pid = 0xFA60, Product = "Inphic 2.4G Receiver", Kind = DeviceKind.Mouse
        };
        receiver.Counts[DeviceKind.Keyboard] = 2;
        receiver.Counts[DeviceKind.Mouse] = 1;
        var detected = receiver.ToDevice();
        Check(detected.Kind == DeviceKind.Mouse && detected.Transport == "2.4G",
            "FA60 mouse collection wins over the two keyboard collections from the report");

        // 兜底协议（SC525）保持原样，别被新路径带坏。
        var sc525 = new byte[32];
        sc525[0]=0x0E; sc525[1]=0x20; sc525[8]=0x80|66; sc525[9]=0x80;
        Check(VendorProtocol.TryParseInphicSc525(sc525,out level,out charging,out bool sleeping) && level==66 && charging && !sleeping,"SC525 fallback still parses");
        sc525[8]=66; sc525[9]=0;
        Check(VendorProtocol.TryParseInphicSc525(sc525,out level,out charging,out sleeping) && !charging && sleeping,"SC525 sleep flag direction is preserved");

        return checks;
    }
}
