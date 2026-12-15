using System;
namespace MouseDock.Services.Detection;
internal static class ZeroRainyProtocol
{
    internal const string AtkA9Model = "ATK A9 Pro Max 2.0 NK";
    internal const string AtkA9Reader = "AtkA9ProMax2Nk";
    internal const byte AtkA9IdentityCommand = 0x4A;
    internal const string VxeR1NkModel = "VXE R1 NK";

    internal sealed record BitMouseProfile(string Model, string Reader, bool Wired, byte? Mid);
    private static readonly BitMouseProfile A9Receiver = new(AtkA9Model, AtkA9Reader, false, null);
    private static readonly BitMouseProfile A9Wired = new(AtkA9Model, AtkA9Reader, true, 14);
    private static readonly BitMouseProfile R1Wired = new(VxeR1NkModel, "VxeR1Nk", true, 8);

    internal static BitMouseProfile FindBitMouse(ushort vid, ushort pid) => vid != 0x373B ? null : pid switch
    {
        0x11DC => A9Receiver,
        0x1264 => A9Wired,
        0x124C => R1Wired,
        _ => null
    };

    internal static bool IsAtkA9Receiver(ushort vid, ushort pid) => vid == 0x373B && pid == 0x11DC;

    internal static bool IsAtkA9Candidate(ushort vid, ushort pid, string product) =>
        IsAtkA9Receiver(vid, pid) &&
        string.Equals(product?.Trim(), "NK mouse 8K NANO dongle", StringComparison.OrdinalIgnoreCase);

    internal static bool IsBitMouseCandidate(ushort vid, ushort pid, string product) =>
        FindBitMouse(vid, pid) is { } profile && (profile.Wired || IsAtkA9Candidate(vid, pid, product));

    private static bool IsBitMouseChannel(BitMouseProfile profile, string path, ushort vid, ushort pid,
        string product, ushort page, ushort usage, int input, int output, int feature)
    {
        if (string.IsNullOrEmpty(path) || !path.StartsWith(@"\\?\hid#", StringComparison.OrdinalIgnoreCase) ||
            (!profile.Wired && !IsAtkA9Candidate(vid, pid, product)) || page != 0xFF05 || usage != 1 ||
            input != 64 || output != 64 || feature != 0) return false;
        HidInventory.ParsePath(path, out ushort pathVid, out ushort pathPid, out string label);
        return pathVid == vid && pathPid == pid && (profile.Wired || label == "MI_02/COL_02");
    }

    internal static bool RainyName(string product)
    {
        string n=(product??"").Trim().Replace(" ","").Replace("-","").ToUpperInvariant();
        return n is "RAINY75" or "WOBRAINY75" or "WOBKEYRAINY75" or "RAINY75RGB" or "WOBKEYRAINY75RGB";
    }
    // 接收器模式的通用产品串不做型号映射：WOB 官方驱动（wobwxe.com 的 JS）没有任何电量
    // 或型号查询命令，见 scholzri/rainy75-zmk 的 docs/wob-driver-analysis.md。
    // 拿通用串去表 Rainy 75 只是猜，不做。
    internal static bool Candidate(ushort vid,ushort pid,string product) => VendorProtocol.IsAtkZeroBitMouse(vid,pid) || IsBitMouseCandidate(vid,pid,product) ||
        (VendorProtocol.IsRainy75Candidate(vid,pid) && (RainyName(product) ||
        (product?.Trim().ToUpperInvariant() is "WIRELESS GAMING KEYBOARD" or "USB KEYBOARD" or "GAMING KEYBOARD")));
    internal static bool Channel(string path,ushort vid,ushort pid,string product,ushort page,ushort usage,int input,int output,int feature) =>
        FindBitMouse(vid, pid) is { } profile ? IsBitMouseChannel(profile, path, vid, pid, product, page, usage, input, output, feature) :
        Candidate(vid,pid,product) && feature==0 && (VendorProtocol.IsAtkZeroBitMouse(vid,pid)?
            VendorProtocol.IsAtkZeroBatteryCollection(page,usage,(ushort)input,(ushort)output):
            page==0xFF1C && usage==0x92 && input==64 && output==64);
    internal static ReferenceBatteryProtocol.Reading Read(ReferenceBatteryProtocol.ILink link,ushort vid,ushort pid,string product,
        bool readDpi = false, MouseDpiChange dpiChange = null, BatteryReplay.Trace evidence = null)
    {
        if (!Candidate(vid, pid, product))
            return ReferenceBatteryProtocol.Reading.Failed("设备不在 ZERO/Rainy 或 BitMouse 只读范围内");
        var bitMouse = FindBitMouse(vid, pid);
        bool atkZero = VendorProtocol.IsAtkZeroBitMouse(vid, pid);
        bool atk = atkZero || bitMouse != null, receiver = pid != 0x1154 && bitMouse?.Wired != true;
        string model=atkZero?"ATK ZERO":RainyName(product)?"WOBKEY Rainy 75":null;
        bool identified=atkZero && !receiver;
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
                trace = bitMouse != null ? $" RX={raw.Length} 字节，命令=0x{command:X2}" :
                    " RX=" + Convert.ToHexString(raw.AsSpan(0, Math.Min(64, raw.Length)));
                if(raw.AsSpan().SequenceEqual(tx))continue;
                if(atk && (raw.Length!=64 || raw[2]!=0))continue;
                if (bitMouse != null && (raw[1] != 0x72 || raw[6] > 57 ||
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
        byte? ReadBitMouseIdentity()
        {
            var raw = Query(VendorProtocol.BuildAtkZeroRequest(AtkA9IdentityCommand, receiver),
                AtkA9IdentityCommand);
            if (raw == null || raw[8] != 2 || raw[10] != 0 || raw[11] != 0 || raw[12] != 0) return null;
            byte mid = raw[9];
            return (bitMouse.Mid is byte wiredMid ? mid == wiredMid : mid is 1 or 14 or 27) ? mid : null;
        }

        byte? bitMouseIdentity = null;
        if (bitMouse != null)
        {
            bitMouseIdentity = ReadBitMouseIdentity();
            if (!bitMouseIdentity.HasValue) return Fail("BitMouse 未返回受支持的鼠标身份");
        }
        if(atkZero && receiver)
        {
            for(int i=0;i<2;i++)if(!VendorProtocol.IsAtkZeroPairedModel(Query(VendorProtocol.BuildAtkZeroRequest(0x89,true),0x89)))
                return Fail("ZERO接收器未取得两次CID/MID=1/1；不按公共接收器确认型号");
            identified=true;
        }
        int level=-1, firstLevel=-1;bool charging=false,known=false;
        int? millivolts = null;
        for(int i=0;i<2;i++)
        {
            var raw=Query(atk?VendorProtocol.BuildAtkZeroRequest(7,receiver):VendorProtocol.BuildRainy75BatteryRequest(),atk?(byte)7:(byte)0x1A);
            bool valid=atk?VendorProtocol.TryParseAtkZeroBattery(raw,out level):VendorProtocol.TryParseRainy75OfficialBattery(raw,out level,out charging);
            if(!valid)return Fail($"第{i+1}/2次未取得有效电量响应");
            if (i == 0) firstLevel = level;
            if (bitMouse != null)
            {
                int mv = raw[6] >= 3 ? raw[8] | raw[9] << 8 : 0;
                // 保留第二次的原值。两次都须有电压，不能拿上一次的数补空帧。
                millivolts = mv is >= 3000 and <= 4500 && (i == 0 || millivolts.HasValue) ? mv : null;
            }
        }
        if(atk)
        {
            var raw=Query(VendorProtocol.BuildAtkZeroRequest(0x0F,receiver),0x0F);
            known=raw is {Length:64} && raw[7]<=1;charging=known&&raw[7]==1;
        }
        // 型号可以由接收器产品串推定，但充电语义只有产品串明确是 Rainy 时才算已知。
        else {known=model!=null;if(!known)charging=false;}
        if (bitMouse != null)
        {
            if (ReadBitMouseIdentity() != bitMouseIdentity) return Fail("BitMouse 电量查询前后鼠标身份不一致");
            identified = true;
            model = bitMouse.Model;
            bool unstable = charging && firstLevel != level;
            var power = new ReferenceBatteryProtocol.Reading(unstable ? -1 : level, charging, known,
                charging ? ReferenceBatteryProtocol.State.Charging : ReferenceBatteryProtocol.State.Online,
                unstable ? "充电中，本轮两次估算电量不一致" : "BitMouse 设备上报估算电量", model)
                { IsBatteryEstimated = !unstable, Millivolts = millivolts };
            if (!readDpi || dpiChange != null || evidence != null) return power;
            // DPI 是独立的只读请求。超时只放弃 DPI，不能丢掉已确认的电量。
            deadline = link.Now + 1800;
            try
            {
                int current = ReadBitMouseDpi(receiver, Query);
                if (current <= 0) return power;
                byte? after = ReadBitMouseIdentity();
                if (after == null) return power;
                if (after != bitMouseIdentity) return Fail("BitMouse DPI 查询时鼠标身份改变");
                return power with { DpiValue = current };
            }
            catch (System.IO.IOException) { return power; }
            catch (TimeoutException) { return power; }
        }
        var reading = new ReferenceBatteryProtocol.Reading(level,charging,known,charging?ReferenceBatteryProtocol.State.Charging:ReferenceBatteryProtocol.State.Online,
            (atkZero ? "ZERO两次电量响应" :"Evision两次有效电量响应；型号按接收器产品串推定，待实机确认")+
            (known?"；充电字段已知":"；充电状态未知")+"；不推断独立RF在线位"+trace,model);
        if (!readDpi || !atkZero || !identified ||
            (!receiver && !string.Equals(product?.Trim(), AtkZeroDpi.Model, StringComparison.OrdinalIgnoreCase)) ||
            (dpiChange != null && dpiChange.Expected.Protocol != MouseDpiProtocol.AtkZero)) return reading;

        deadline = link.Now + 2700;
        return reading with { Dpi = AtkZeroDpi.ReadOrChange(receiver, dpiChange, Query) };
    }

    internal static int ReadBitMouseDpi(bool receiver, Func<byte[], byte, Func<byte[], bool>, byte[]> query)
    {
        // 地址 1 开始是当前档位、表容量和每档 8 字节。每轮只读取包含当前档的块。
        byte[] Block(byte address) => query(AtkZeroDpi.ReadRequest(receiver, address), 0x17, f =>
            f[6] == 13 && f[7] == address && f[8] == 0 && f[9] == 10);
        byte[] first = Block(1);
        if (first == null || first[11] is < 1 or > 8 || first[10] >= first[11]) return -1;
        int index = first[10];
        byte[] row = index == 0 ? first : Block((byte)(1 + 8 * index));
        if (row == null) return -1;
        int x = row[12] | row[13] << 8, y = row[14] | row[15] << 8;
        if (x != y || x is < 50 or > 42000) return -1;
        var last = Block(1);
        return last != null && last.AsSpan(10, 10).SequenceEqual(first.AsSpan(10, 10)) ? x : -1;
    }
}
