using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using State = MouseDock.Services.Detection.ReferenceBatteryProtocol.State;
namespace MouseDock.Services.Detection;
internal static partial class VendorProtocol
{
    internal const string A7V3ProProduct = "MCHOSE A7 V3 Pro";
    private const string V7ProProduct = "MCHOSE V7 Pro";

    internal sealed record ModernMouseProfile(ushort Wired, ushort[] Receivers, int MaxDpi = 50000, bool RequireLink = false);

    internal static readonly Dictionary<string, ModernMouseProfile> ModernMouseProfiles = new(StringComparer.OrdinalIgnoreCase)
    {
        // M HUB 的 101D 为多款鼠标共用，产品串、回包本体 PID 和连接方式须同时匹配。
        [V7ProProduct] = new(0x403E, [0x101D], 42000, RequireLink: true),
        ["MCHOSE V7"] = new(0x402A, [0x1016], 26000, RequireLink: true),
        ["MCHOSE G3 V3"] = new(0x4029, [0x101D], 18000, RequireLink: true),
        ["MCHOSE G3 S"] = new(0x4041, [0x101D], 18000, RequireLink: true),
        ["MCHOSE A5 V3 Pro"] = new(0x4035, [0x1014,0x1018]),
        ["MCHOSE A5 V3 Ultra"] = new(0x4042, [0x1014,0x1018]),
        ["MCHOSE A5 V3 Ultra+"] = new(0x4026, [0x1014,0x1018]),
        ["MCHOSE A5 V3 Ultra+(3955)"] = new(0x4034, [0x1014,0x1018]),
        ["MCHOSE K7 V2 Pro"] = new(0x403b, [0x1014,0x1018]),
        ["MCHOSE K7 V2 Pro+"] = new(0x4027, [0x1014,0x1018]),
        ["MCHOSE K7 V2 Ultra"] = new(0x403c, [0x1014,0x1018]),
        ["MCHOSE K7 V2 Ultra+"] = new(0x4028, [0x1014,0x1018]),
        ["MCHOSE A7 V3"] = new(0x4030, [0x1014,0x1018]),
        [A7V3ProProduct] = new(0x4031, [0x1014,0x1018]),
        ["MCHOSE A7 V3 Pro+"] = new(0x4032, [0x1014,0x1018]),
        ["MCHOSE A7 V3 Ultra"] = new(0x403d, [0x1014,0x1018]),
        ["MCHOSE A7 V3 Ultra+"] = new(0x4033, [0x1014,0x1018]),
        ["MCHOSE A7 V3-X"] = new(0x403a, [0x1014,0x1018]),
        ["MCHOSE A7 V3 Magnetic"] = new(0x403f, [0x1014,0x1018]),
        ["MCHOSE K5 V2"] = new(0x4040, [0x101c]),
        ["MCHOSE K5 Pro"] = new(0x4037, [0x1014,0x1018]),
        ["MCHOSE K5 Ultra"] = new(0x4038, [0x1014,0x1018]),
        ["MCHOSE R7 Ultra"] = new(0x4036, [0x1014,0x1018]),
    };
    internal static bool IsScopedModernMouse(ushort vid,ushort pid,string product)=>vid==0x3837&&ModernMouseProfiles.TryGetValue((product??"").Trim(),out var p)&&(pid==p.Wired||p.Receivers.Contains(pid));
    internal static bool IsScopedModernChannel(ushort vid,ushort pid,string name,ushort page,ushort usage,int input,int output,int feature)=>
        IsScopedModernMouse(vid,pid,name)&&page==0xFF01&&usage==1&&input==64&&output==64&&
        (feature==64 || (feature==0 && string.Equals(name?.Trim(),"MCHOSE K5 Ultra",StringComparison.OrdinalIgnoreCase)));

    internal static bool TryModernScopedFrame(byte[] raw, string product, out int level, out State status,
        byte? expectedLink = null)
    {
        level = -1;
        status = State.Invalid;
        if (!ModernMouseProfiles.TryGetValue(product?.Trim() ?? "", out var p) ||
            !ModernMouseDpi.TryPayload(raw, 0x0900, 14, out var body) ||
            raw[8] != 0x37 || raw[9] != 0x38 || raw[20] > 100) return false;
        int modelPid = raw[10] | raw[11] << 8;
        // A verified A7 V3 Pro reports 4026 over both direct USB and its 1018 receiver.
        // Require the observed descriptor and transport byte before accepting that firmware identity.
        bool a7V3ProFirmwareIdentity = modelPid == 0x4026 && expectedLink is 1 or 2 &&
            raw[18] == expectedLink &&
            string.Equals(product?.Trim(), A7V3ProProduct, StringComparison.OrdinalIgnoreCase);
        if (modelPid != p.Wired && !a7V3ProFirmwareIdentity) return false;

        // V7 Pro 的 101D 接收器实测可用 01 表示在线。只对 403E 本体的 16 字节回复
        // 接受这种编码，不能把共用接收器的 G3 或错误的 USB 路径也视为无线在线。
        bool v7Wireless = expectedLink == 2 && raw[18] == 1 && body.Length == 16 &&
            string.Equals(product?.Trim(), V7ProProduct, StringComparison.OrdinalIgnoreCase) &&
            !raw.AsSpan(25).ContainsAnyExcept((byte)0);
        if (p.RequireLink && !v7Wireless &&
            (raw[18] is not (1 or 2) || (expectedLink.HasValue && raw[18] != expectedLink))) return false;
        // 无线零值表示断连，按实际 USB 路径判断，避免 01 被当成直连的真实 0%。
        if (p.RequireLink && (expectedLink ?? raw[18]) == 2 && raw[20] == 0) return false;
        status = raw[19] switch
        {
            0 => State.Online,
            1 => State.Charging,
            2 when v7Wireless && raw[20] == 100 => State.Full,
            _ => State.Invalid
        };
        if (status == State.Invalid) return false;
        level = raw[20];
        return true;
    }

    internal static ReferenceBatteryProtocol.Reading ReadModernMouseExchange(ReferenceBatteryProtocol.ILink link, string product,
        byte? expectedLink = null, BatteryReplay.Trace evidence = null, Action<int> drainedCount = null,
        bool requireTransport = false, int budgetMs = 3000)
    {
        product = product?.Trim() ?? "";
        if (!ModernMouseProfiles.ContainsKey(product)) return ReferenceBatteryProtocol.Reading.Failed("未收录的MHUB型号");
        bool v7Receiver = expectedLink == 2 && string.Equals(product, V7ProProduct, StringComparison.OrdinalIgnoreCase);
        long deadline = link.Now + budgetMs;
        var tx = BuildMchoseModernRequest();
        int level = -1, retries = 0, drained = 0;
        State status = State.Invalid;
        string trace = "";
        for (int round = 1; round <= 2; round++)
        {
            drained = 0;
            while (drained < 32 && link.Now < deadline && link.Read(1) is { Length: > 0 }) drained++;
            if (drained == 32 || link.Now >= deadline) return ReferenceBatteryProtocol.Reading.Failed("MHUB旧输入未排空或超时");
            evidence?.Add("battery-request", true, raw: tx, keep: true);
            if (!link.Write(tx, (int)Math.Min(300, Math.Max(1, deadline - link.Now)))) return ReferenceBatteryProtocol.Reading.Failed("MHUB请求未完整发送");
            long end = Math.Min(deadline, link.Now + 1000);
            bool ok = false, rejected = false;
            while (link.Now < end)
            {
                var raw = link.Read((int)Math.Max(1, Math.Min(100, end - link.Now)));
                if (link.Now > end) break;
                if (raw is not { Length: > 0 } || raw.AsSpan().SequenceEqual(tx)) continue;
                // M HUB 对 FF 忙响应等待 30 ms 后重查。两轮合计最多补查两次，不延长原有期限。
                if (v7Receiver && raw.Length == 64 && raw[3] == 1 && retries < 2 && end - link.Now > 30 &&
                    ModernMouseDpi.TryPayload(raw, 0x0900, 1, out var body) && body is [0xFF] &&
                    !raw.AsSpan(10).ContainsAnyExcept((byte)0))
                {
                    link.Delay(30);
                    int remaining = (int)(end - link.Now);
                    if (remaining <= 0) break;
                    retries++;
                    evidence?.Add("battery-busy-retry", true, raw: tx, keep: true);
                    if (!link.Write(tx, Math.Min(300, remaining)))
                        return ReferenceBatteryProtocol.Reading.Failed("MHUB忙后重查未完整发送");
                    continue;
                }
                if (!TryModernScopedFrame(raw, product, out level, out status, expectedLink) ||
                    (requireTransport && raw[18] != expectedLink))
                {
                    rejected = true;
                    continue;
                }
                trace = $" PID={raw[11]:X2}{raw[10]:X2} link={raw[18]}";
                if (evidence != null)
                {
                    // 校验原包后再脱敏。保留响应长度、身份与状态，清空固件和无关字段，重算 XOR。
                    Span<byte> fields = new byte[raw[3]];
                    raw.AsSpan(8, 4).CopyTo(fields);
                    raw.AsSpan(18, 3).CopyTo(fields[10..]);
                    evidence.Add("battery-response", true, raw: ModernMouseDpi.BuildRequest(0x0900, fields), keep: true);
                    evidence.Add("battery-state", true, result: $"level-byte={raw[20]};charging-byte={raw[19]}");
                }
                ok = true;
                break;
            }
            if (!ok)
            {
                evidence?.Add(rejected ? "battery-response-invalid" : "battery-deadline", false,
                    result: $"round={round};retries={retries}");
                return ReferenceBatteryProtocol.Reading.Failed($"MHUB第{round}/2次未取得匹配型号且校验正确的设备信息" + trace);
            }
        }
        drainedCount?.Invoke(drained);
        return new(level, status == State.Charging, true, status,
            "MHUB4D/0900两次身份与电量响应校验通过" + trace, product, product);
    }
    internal static bool AllowsModernReport(HashSet<byte> ids, int declaredCaps, bool k5) =>
        k5 ? ids.Contains(0x4D) : declaredCaps == 0 || (ids.Count == 1 && ids.Contains(0x4D));

    internal static bool AllowsA7V3ProReports(ushort vid, ushort pid, string product, string interfaceLabel,
        IReadOnlySet<byte> inputIds, IReadOnlySet<byte> outputIds) =>
        vid == 0x3837 && pid is 0x1018 or 0x4031 && interfaceLabel == "MI_02/COL_02" &&
        string.Equals(product?.Trim(), A7V3ProProduct, StringComparison.OrdinalIgnoreCase) &&
        inputIds.SetEquals(new byte[] { 0x11, 0x13, 0x4D }) &&
        outputIds.SetEquals(new byte[] { 0x13, 0x4D });

    internal static ReferenceBatteryProtocol.Reading ReadScopedModernMouse(string path, ushort vid, ushort pid,
        string expectedProduct, MouseDpiChange dpiChange, bool readDpi)
    {
        if(InstanceScope.Current==null||!InstanceScope.Allows(path))return ReferenceBatteryProtocol.Reading.Failed("MHUB物理实例不符");
        return ReadModernChannel(path, vid, pid, expectedProduct, dpiChange, readDpi, false);
    }

    // 快查仅复用已核实的同实例接口，打开后仍核对产品、报告号和两轮 0900。
    internal static ReferenceBatteryProtocol.Reading ReadModernPower(string path, ushort pid)
    {
        if (InstanceScope.Current == null || pid is not (0x1018 or 0x4031))
            return ReferenceBatteryProtocol.Reading.Failed("A7 接口未确认");
        return ReadModernChannel(path, 0x3837, pid, A7V3ProProduct, null, false, true);
    }

    private static ReferenceBatteryProtocol.Reading ReadModernChannel(string path, ushort vid, ushort pid,
        string expectedProduct, MouseDpiChange dpiChange, bool readDpi, bool quick)
    {
        // 诊断上下文是线程局部的，切换到原生查询线程前只传递当前实例的线程安全记录器。
        var evidence = BatteryReplay.Current?.Active;
        return ReferenceQueryGate.Run(path,()=>{
            IntPtr h=CreateFile(path,GENERIC_READ|GENERIC_WRITE,FILE_SHARE_READ|FILE_SHARE_WRITE,IntPtr.Zero,OPEN_EXISTING,FILE_FLAG_OVERLAPPED,IntPtr.Zero);
            if(h==IntPtr.Zero||h==new IntPtr(-1))throw new IOException("MHUB接口打开失败");
            IntPtr signal=IntPtr.Zero;
            try{
                var a=new HIDD_ATTRIBUTES{Size=Marshal.SizeOf<HIDD_ATTRIBUTES>()};var c=Caps(h);string product=HidDiscovery.ReadHidProduct(h,path);
                if (!string.Equals(product?.Trim(), expectedProduct?.Trim(), StringComparison.OrdinalIgnoreCase))
                    throw new IOException("MHUB 打开后产品型号已变更");
                if(!HidD_GetAttributes(h,ref a)||a.VendorID!=vid||a.ProductID!=pid||!IsScopedModernChannel(vid,pid,product,c.UsagePage,c.Usage,c.InputReportByteLength,c.OutputReportByteLength,c.FeatureReportByteLength))throw new IOException("MHUB打开后身份/集合不符");
                if(!HidD_GetPreparsedData(h,out var prep))throw new IOException("MHUB报告描述符不可读");
                var profile = ModernMouseProfiles[product.Trim()];
                byte? expectedLink = null;
                bool dpiReports;
                try{
                    bool k5 = string.Equals(product?.Trim(), "MCHOSE K5 Ultra", StringComparison.OrdinalIgnoreCase);
                    var inputIds = ReadDescriptorReportIds(prep, 0, c.NumberInputValueCaps, c.NumberInputButtonCaps);
                    var outputIds = ReadDescriptorReportIds(prep, 1, c.NumberOutputValueCaps, c.NumberOutputButtonCaps);
                    dpiReports = inputIds.Contains(0x4D) && outputIds.Contains(0x4D);
                    HidInventory.ParsePath(path, out _, out _, out string label);
                    bool a7V3ProReports = AllowsA7V3ProReports(vid, pid, product, label, inputIds, outputIds);
                    if (quick && !a7V3ProReports) throw new IOException("A7 快查报告不符");
                    if (profile.RequireLink && !dpiReports) throw new IOException("MHUB 缺少双向 4D 报告");
                    if (a7V3ProReports || profile.RequireLink) expectedLink = pid == profile.Wired ? (byte)1 : (byte)2;
                    if (!a7V3ProReports &&
                        (!AllowsModernReport(inputIds, c.NumberInputValueCaps + c.NumberInputButtonCaps, k5) ||
                         !AllowsModernReport(outputIds, c.NumberOutputValueCaps + c.NumberOutputButtonCaps, k5)))
                        throw new IOException($"MHUB 报告编号不匹配（输入 {string.Join(",", inputIds.Select(id => id.ToString("X2")))}；输出 {string.Join(",", outputIds.Select(id => id.ToString("X2"))) }）");
                }finally{HidD_FreePreparsedData(prep);}
                signal=CreateEvent(IntPtr.Zero,true,false,IntPtr.Zero);if(signal==IntPtr.Zero)throw new IOException("MHUB事件创建失败");
                var link = new G7Link(h, signal, 64);
                int drained = 0;
                var reading = ReadModernMouseExchange(link, product, expectedLink, evidence, count => drained = count,
                    requireTransport: quick, budgetMs: quick ? 200 : 3000);
                // The vendor driver uses these commands for its modern mouse profiles.
                // The battery identity exchange first confirms the exact product on this handle.
                if (readDpi && dpiReports && reading.Level >= 0)
                    reading = reading with { Dpi = ModernMouseDpi.ReadSettings(link, dpiChange, evidence,
                        profile.MaxDpi, product.Trim()) };
                return reading;
            }finally{if(signal!=IntPtr.Zero)CloseHandle(signal);CloseHandle(h);}
        }, quick ? 225 : readDpi ? 5500 : 4000, usePool: quick);
    }
}
