using System;
namespace MouseDock.Services.Detection;
internal static class ZeroRainyProtocol
{
    internal const string AtkA9Model = "ATK A9 Pro Max 2.0 NK";
    internal const string AtkA9Reader = "AtkA9ProMax2Nk";
    internal const byte AtkA9IdentityCommand = 0x4A;

    internal static bool IsAtkA9Receiver(ushort vid, ushort pid) => vid == 0x373B && pid == 0x11DC;

    internal static bool IsAtkA9Candidate(ushort vid, ushort pid, string product) =>
        IsAtkA9Receiver(vid, pid) &&
        string.Equals(product?.Trim(), "NK mouse 8K NANO dongle", StringComparison.OrdinalIgnoreCase);

    internal static bool IsAtkA9Channel(string path, ushort vid, ushort pid, string product,
        ushort page, ushort usage, int input, int output, int feature)
    {
        if (!IsAtkA9Candidate(vid, pid, product) || page != 0xFF05 || usage != 1 ||
            input != 64 || output != 64 || feature != 0) return false;
        HidInventory.ParsePath(path, out ushort pathVid, out ushort pathPid, out string label);
        return pathVid == vid && pathPid == pid && label == "MI_02/COL_02";
    }

    internal static bool RainyName(string product)
    {
        string n=(product??"").Trim().Replace(" ","").Replace("-","").ToUpperInvariant();
        return n is "RAINY75" or "WOBRAINY75" or "WOBKEYRAINY75" or "RAINY75RGB" or "WOBKEYRAINY75RGB";
    }
    // 接收器模式的通用产品串不做型号映射：WOB 官方驱动（wobwxe.com 的 JS）没有任何电量
    // 或型号查询命令，见 scholzri/rainy75-zmk 的 docs/wob-driver-analysis.md。
    // 拿通用串去表 Rainy 75 只是猜，不做。
    internal static bool Candidate(ushort vid,ushort pid,string product) => VendorProtocol.IsAtkZeroBitMouse(vid,pid) || IsAtkA9Candidate(vid,pid,product) ||
        (VendorProtocol.IsRainy75Candidate(vid,pid) && (RainyName(product) ||
        (product?.Trim().ToUpperInvariant() is "WIRELESS GAMING KEYBOARD" or "USB KEYBOARD" or "GAMING KEYBOARD")));
    internal static bool Channel(string path,ushort vid,ushort pid,string product,ushort page,ushort usage,int input,int output,int feature) =>
        IsAtkA9Receiver(vid, pid) ? IsAtkA9Channel(path, vid, pid, product, page, usage, input, output, feature) :
        Candidate(vid,pid,product) && feature==0 && (VendorProtocol.IsAtkZeroBitMouse(vid,pid)?
            VendorProtocol.IsAtkZeroBatteryCollection(page,usage,(ushort)input,(ushort)output):
            page==0xFF1C && usage==0x92 && input==64 && output==64);
    internal static ReferenceBatteryProtocol.Reading Read(ReferenceBatteryProtocol.ILink link,ushort vid,ushort pid,string product,
        bool readDpi = false, MouseDpiChange dpiChange = null, BatteryReplay.Trace evidence = null)
    {
        bool a9 = IsAtkA9Receiver(vid, pid);
        if (a9 && !IsAtkA9Candidate(vid, pid, product))
            return ReferenceBatteryProtocol.Reading.Failed("A9 接收器产品字符串不符");
        bool atkZero = VendorProtocol.IsAtkZeroBitMouse(vid, pid);
        bool atk = atkZero || a9, receiver = pid != 0x1154;
        string model=atkZero?"ATK ZERO":RainyName(product)?"WOBKEY Rainy 75":null;
        bool identified=atk && !receiver;
        string trace="";long deadline=link.Now+4500;
        byte[] Query(byte[] tx,byte command, Func<byte[], bool> matches = null)
        {
            if(link.Now>=deadline){trace=" 总时长超限";return null;}
            bool drained=false;
            for(int i=0;i<32;i++)if(link.Read(1) is not {Length:>0}){drained=true;break;}
            if(!drained){trace=" 输入队列未清空，未发送";return null;}
            bool sent = link.Write(tx, 300);
            evidence?.Add("tx", sent, command, tx, keep: true);
            if(!sent){trace=" TX 写入失败";return null;}
            bool sawAny=false;long until=Math.Min(deadline,link.Now+650);
            while(link.Now<until)
            {
                var raw=link.Read((int)Math.Max(1,Math.Min(100,until-link.Now)));
                if(raw is not {Length:>0})continue;
                sawAny=true;
                trace = a9 ? $" RX={raw.Length} 字节，命令=0x{command:X2}" :
                    " RX=" + Convert.ToHexString(raw.AsSpan(0, Math.Min(64, raw.Length)));
                if(raw.AsSpan().SequenceEqual(tx))continue;
                if(atk && (raw.Length!=64 || raw[2]!=0))continue;
                if (a9 && (raw[1] != 0x72 || raw[6] > 57 ||
                    raw[6] < (command == AtkA9IdentityCommand ? 6 : 1))) continue;
                // Rainy bytes1/2 are a checksum, not ATK's request nonce.
                // Native transport correlates command3; do not require checksum echo.
                if(!atk && raw.Length!=64)continue;
                if(matches != null && !matches(raw)) continue;
                if(atk?VendorProtocol.AtkReplyOffset(raw,command)>=0:
                    VendorProtocol.TryParseRainy75OfficialBattery(raw,out _,out _))
                {
                    if (evidence != null)
                    {
                        // Keep only fields used to diagnose identity, level and charging.
                        int visiblePayload = command == AtkA9IdentityCommand ? 6 :
                            command == 0x07 && raw[6] >= 3 ? 3 : 1;
                        evidence.Add("rx", true, command, raw[..(7 + visiblePayload)], keep: true);
                    }
                    return raw;
                }
            }
            if(!sawAny)trace=$" TX={Convert.ToHexString(tx.AsSpan(0,Math.Min(8,tx.Length)))} 无任何应答";
            evidence?.Add("rx", false, command, result: sawAny ? "no-valid-reply" : "timeout");
            return null;
        }
        ReferenceBatteryProtocol.Reading Fail(string why)=>ReferenceBatteryProtocol.Reading.Failed(why+trace) with {Model=atk&&!identified?null:model};
        byte? ReadA9Identity()
        {
            var raw = Query(VendorProtocol.BuildAtkZeroRequest(AtkA9IdentityCommand, true),
                AtkA9IdentityCommand);
            return raw != null && raw[8] == 2 && raw[9] is 1 or 14 or 27 &&
                raw[10] == 0 && raw[11] == 0 && raw[12] == 0 ? raw[9] : null;
        }

        byte? a9Identity = null;
        if (a9)
        {
            a9Identity = ReadA9Identity();
            if (!a9Identity.HasValue) return Fail("A9 接收器未返回受支持的鼠标身份");
        }
        if(atkZero && receiver)
        {
            for(int i=0;i<2;i++)if(!VendorProtocol.IsAtkZeroPairedModel(Query(VendorProtocol.BuildAtkZeroRequest(0x89,true),0x89)))
                return Fail("ZERO接收器未取得两次CID/MID=1/1；不按公共接收器确认型号");
            identified=true;
        }
        int level=-1, firstLevel=-1;bool charging=false,known=false;
        for(int i=0;i<2;i++)
        {
            var raw=Query(atk?VendorProtocol.BuildAtkZeroRequest(7,receiver):VendorProtocol.BuildRainy75BatteryRequest(),atk?(byte)7:(byte)0x1A);
            bool valid=atk?VendorProtocol.TryParseAtkZeroBattery(raw,out level):VendorProtocol.TryParseRainy75OfficialBattery(raw,out level,out charging);
            if(!valid)return Fail($"第{i+1}/2次未取得有效电量响应");
            if (i == 0) firstLevel = level;
        }
        if(atk)
        {
            var raw=Query(VendorProtocol.BuildAtkZeroRequest(0x0F,receiver),0x0F);
            known=raw is {Length:64} && raw[7]<=1;charging=known&&raw[7]==1;
        }
        // 型号可以由接收器产品串推定，但充电语义只有产品串明确是 Rainy 时才算已知。
        else {known=model!=null;if(!known)charging=false;}
        if (a9)
        {
            if (ReadA9Identity() != a9Identity) return Fail("A9 电量查询前后鼠标身份不一致");
            identified = true;
            model = AtkA9Model;
            // 厂商充电百分比会波动。两份样本不一致时保留独立确认的充电状态。
            if (charging && firstLevel != level)
                return new(-1, true, true, ReferenceBatteryProtocol.State.Charging,
                    "A9 充电中，本轮两次估算电量不一致", model);
        }
        var reading = new ReferenceBatteryProtocol.Reading(level,charging,known,charging?ReferenceBatteryProtocol.State.Charging:ReferenceBatteryProtocol.State.Online,
            (a9 ? "A9 BitMouse 设备上报估算电量" : atkZero ? "ZERO两次电量响应" :"Evision两次有效电量响应；型号按接收器产品串推定，待实机确认")+
            (known?"；充电字段已知":"；充电状态未知")+"；不推断独立RF在线位"+trace,model)
            { IsBatteryEstimated = a9 };
        if (!readDpi || !atkZero || !identified ||
            (!receiver && !string.Equals(product?.Trim(), AtkZeroDpi.Model, StringComparison.OrdinalIgnoreCase)) ||
            (dpiChange != null && dpiChange.Expected.Protocol != MouseDpiProtocol.AtkZero)) return reading;

        deadline = link.Now + 2700;
        return reading with { Dpi = AtkZeroDpi.ReadOrChange(receiver, dpiChange, Query) };
    }
}
