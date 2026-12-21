using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using MouseDock.Models;
using static MouseDock.Services.Detection.ExpansionFacts;
using Channel = MouseDock.Services.Detection.HidDiscovery.VendorCollectionInfo;
using Link = MouseDock.Services.Detection.ReferenceBatteryProtocol.ILink;
using Reading = MouseDock.Services.Detection.ReferenceBatteryProtocol.Reading;
using State = MouseDock.Services.Detection.ReferenceBatteryProtocol.State;

namespace MouseDock.Services.Detection;

internal static class ZowieProtocol
{
    internal const string Family = "Zowie";
    internal const string Reader = "ExtraMouse:" + Family;
    internal const ushort Vid = 0x04A5, Dw = 0x800A, Cw = 0x8006, CwUsb = 0x8005;
    internal const ushort U2Receiver = 0x8008, EwUsb = 0x8022;
    // 已核对过鼠标端版本、报告描述符、B415、B407 和档位表的版本。
    private static bool DwFirmware(int version) => version is 0x2519 or 0x2523 or 0x2524 or 0x2526;
    internal static bool CachedReceiver(ushort pid) => pid is Dw or U2Receiver;
    private static bool EwReceiver(ushort pid) => pid is 0x8020 or 0x8021;
    internal const ushort U2Usb = 0x8007, FkUsb = 0x8009, S2Usb = 0x800B, ZaUsb = 0x800C, EcUsb = 0x800D, U2DwUsb = 0x800E;
    internal static bool IsCw(ushort pid) => pid is Cw or CwUsb;
    internal static bool VoltageUsb(ushort pid) => pid is U2Usb or FkUsb or S2Usb or ZaUsb or EcUsb or U2DwUsb;
    internal static bool IsUsb(ushort pid) => pid is CwUsb or EwUsb || VoltageUsb(pid);

    // 有线设备号只确认固件家族。共用编号的尺寸仍由用户选择。
    private static string UsbName(ushort pid) => pid switch
    {
        U2Usb => "ZOWIE U2", FkUsb => "ZOWIE FK-DW", S2Usb => "ZOWIE S2-DW",
        ZaUsb => "ZOWIE ZA-DW", EcUsb => "ZOWIE EC-DW", U2DwUsb => "ZOWIE U2-DW",
        _ => throw new InvalidDataException("未知的卓威有线型号")
    };
    internal const string EwModel = "ZOWIE U2-EW";
    internal static readonly string[] DwModels = ["EC1-DW", "EC2-DW", "EC3-DW", "FK1-DW", "FK2-DW", "S2-DW", "ZA12-DW", "ZA13-DW", "U2-DW"];
    internal static readonly string[] CwModels = ["EC1-CW", "EC2-CW", "EC3-CW"];
    internal static bool Matches(ushort vid, ushort pid) => vid == Vid && (IsUsb(pid) || CachedReceiver(pid) || pid == Cw || EwReceiver(pid));
    internal static string[] Choices(DeviceInfo device) =>
        device.HandledByLabel != nameof(HandledBy.ExtraMouse) ? [] : device.Detail switch
        {
            "04A5:800A" when device.ZowieMouseFirmware == 0x2511 => ["U2"],
            "04A5:800A" => DwModels,
            "04A5:8005" or "04A5:8006" => CwModels,
            "04A5:8009" => ["FK1-DW", "FK2-DW"],
            "04A5:800C" => ["ZA12-DW", "ZA13-DW"],
            "04A5:800D" => ["EC1-DW", "EC2-DW", "EC3-DW"],
            _ => []
        };

    internal static string VoltageText(int cv) => $"{cv / 100}.{cv % 100:D2}V";
    // 接收器固件不能区分具体鼠标。没有对应镜像的型号只显示缓存电压。
    internal static string Band(int cv, string model)
    {
        if (model is "FK1-DW" or "ZA12-DW" || (model != "U2" && !DwModels.Contains(model))) return VoltageText(cv);
        bool ec = model.StartsWith("EC", StringComparison.Ordinal);
        // 固件按 ADC > 3472/3590（EC）或 > 3446/3510 切档，回包截断为厘伏。
        // ADC * 0x3CA50 / 0x38000 / 10 的同一厘伏可能跨档，临界点只保留电压。
        if (ec ? cv == 388 : cv is 373 or 380) return VoltageText(cv);
        return cv >= (ec ? 389 : 381) ? "≈高" : cv >= (ec ? 376 : 374) ? "≈中" : "≈低";
    }

    // 手册给的是开机/充电指示灯范围。三格无法排除已满，不缩窄成 51–99%。
    private static string BandRange(string band) => band switch
    {
        "≈低" => "≈0–25%",
        "≈中" => "≈26–50%",
        "≈高" => "≈51–100%",
        _ => ""
    };

    internal static string CachedStatus(int cv, string band, bool received)
    {
        // 缓存不带供电模式，不使用常规模式独有的低电量警示阈值。
        string range = BandRange(band);
        string status = "缓存 " + VoltageText(cv) + (range == "" ? "" : " · " + range);
        return received ? status + " · 有收包记录" : status;
    }

    internal static string UsbStatus(string detail, string name, int cv, bool? mode)
    {
        if (!mode.HasValue) return "USB 电压 · 充电状态未知";
        string model = detail switch
        {
            "04A5:8007" => "U2",
            "04A5:800B" => "S2-DW",
            "04A5:800D" => "EC1-DW", // EC 三个尺寸共用阈值
            "04A5:800E" => "U2-DW",
            "04A5:8009" when name == "ZOWIE FK2-DW" => "FK2-DW",
            "04A5:800C" when name == "ZOWIE ZA13-DW" => "ZA13-DW",
            _ => null
        };
        string band = Band(cv, model);
        // 充电低档分支不细分 10% 警告。
        string range = !mode.Value && band == "≈低" && cv < 368 ? "≈0–10%" : BandRange(band);
        // 仅在常规灯态下推断充电指示。高档受独立满电引脚和锁存状态影响。
        // 这个提示不写入 Charging，也不产生满电通知。
        string label = !mode.Value ? "常规模式" :
            band is "≈低" or "≈中" ? "充电指示" : "充电或已满";
        return range.Length == 0 ? label : label + " · " + range;
    }

    internal static bool Input(ushort pid, ushort page, ushort usage, int input, int output) => IsCw(pid)
        ? page == 0x00FF && usage == 1 && input == 65 && output == 65
        : page == 0xFF04 && input == 16 && (!(VoltageUsb(pid) || pid == U2Receiver) || (usage == 0 && output == 0));
    internal static bool Output(ushort pid, ushort page, ushort usage, int input, int output) =>
        !IsCw(pid) && page == 0xFF03 && output == 16 && (!(VoltageUsb(pid) || pid == U2Receiver) || (usage == 0 && input == 0));

    // 只将已确认实例的唯一鼠标集合指纹传给卡片。设备路径、序列号和位移不进入诊断。
    internal static string MouseKey(string instance, ushort pid, IReadOnlyList<Channel> channels)
    {
        if (!Matches(Vid, pid) || string.IsNullOrEmpty(instance)) return null;
        var mice = channels.Where(c => c is { Vid: Vid, UsagePage: 1, Usage: 2, Input: > 0 } && c.Pid == pid &&
            InstanceScope.MatchesUsbInstance(instance, c.Path, Vid, pid)).Take(2).ToArray();
        return mice.Length == 1 ? MousePathKey(mice[0].Path) : null;
    }

    internal static string MousePathKey(string path)
    {
        // RAWINPUT 可能使用 NT 前缀，SetupAPI 使用 Win32 前缀。保留完整集合和实例部分。
        if (string.IsNullOrEmpty(path)) return null;
        if (path.StartsWith(@"\??\", StringComparison.Ordinal)) path = @"\\?\" + path[4..];
        if (!path.StartsWith(@"\\?\HID#", StringComparison.OrdinalIgnoreCase)) return null;
        int suffix = path.LastIndexOf("#{", StringComparison.Ordinal);
        if (suffix < 0 || !Guid.TryParseExact(path.AsSpan(suffix + 1), "B", out var guid) ||
            (guid != new Guid("4D1E55B2-F16F-11CF-88CB-001111000030") &&
             guid != new Guid("378DE44C-56EF-11D1-BC8C-00A0C91405DD"))) return null;
        // 同一集合可同时发布 HID 和鼠标接口，去掉接口类 GUID，保留 MI、COL 和实例。
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.Unicode.GetBytes(path[..suffix].ToUpperInvariant())));
    }

    internal static (Channel Input, Channel Output)? Channels(ushort vid, ushort pid, IReadOnlyList<Channel> channels)
    {
        if (!Matches(vid, pid) || InstanceScope.Current == null || channels == null) return null;
        var local = channels.Where(c => c != null && c.Vid == vid && c.Pid == pid &&
            InstanceScope.MatchesUsbInstance(InstanceScope.Current, c.Path, vid, pid)).ToArray();
        var input = local.Where(c => Input(pid, c.UsagePage, c.Usage, c.Input, c.Output)).ToArray();
        if (input.Length != 1) return null;
        if (IsCw(pid)) return (input[0], input[0]);
        var output = local.Where(c => Output(pid, c.UsagePage, c.Usage, c.Input, c.Output)).ToArray();
        return output.Length == 1 && !string.Equals(input[0].Path, output[0].Path, StringComparison.OrdinalIgnoreCase)
            ? (input[0], output[0]) : null;
    }

    private static bool IsQuery(ushort pid, byte command) => (pid, command) is
        (Cw or CwUsb, 3) or (Dw, 0x40 or 0x25 or 0x15 or 0x24) or (U2Receiver, 0x40 or 0x15) or
        (EwUsb, 0x15 or 0x35) or (0x8020 or 0x8021, 0x55 or 0x53 or 0x15 or 0x35) ||
        (VoltageUsb(pid) && command is 0x40 or 0x15 or 0x07);

    internal static byte[] Request(ushort pid, byte command)
    {
        if (!IsQuery(pid, command)) throw new InvalidDataException("不支持的卓威查询");
        // 已核对的 DW 和 U2 直连只读配置查询要求字节 1..15 的和为 FF。写入指令不在白名单。
        if (command == 0x07)
        {
            var settings = Packet(16, 8, 0xB4, command);
            settings[15] = 0x44;
            return settings;
        }
        return IsCw(pid) ? Packet(65, 0, 0xA5, command) : Packet(16, 8, 0xB4, command);
    }

    internal static ExpansionHidRules Rules(ushort pid, bool input) => new(Family,
        c => c.Vid == Vid && c.Pid == pid && (input ? Input(pid, c.UsagePage, c.Usage, c.Input, c.Output) : Output(pid, c.UsagePage, c.Usage, c.Input, c.Output)),
        (_, m) => Require(IsCw(pid) ? m.InputIds.SetEquals([0]) && m.OutputIds.SetEquals([0])
            : input ? m.InputIds.SetEquals([9]) : m.OutputIds.SetEquals([8]), "卓威报告号不匹配"),
        Passive: input && !IsCw(pid), UnnumberedInput: IsCw(pid),
        OutputAllowed: frame => (!input || IsCw(pid)) && frame is { Length: >= 3 } &&
            IsQuery(pid, frame[2]) && frame.AsSpan().SequenceEqual(Request(pid, frame[2])));

    internal static Reading ReadDevice(ushort vid, ushort pid, string product, IReadOnlyList<Channel> channels, BatteryReplay.Trace trace)
    {
        if (Channels(vid, pid, channels) is not { } pair) return Reading.Failed("卓威同实例专用集合缺失或不唯一");
        return ReferenceQueryGate.Run(pair.Input.Path, () =>
        {
            // 回复不回显命令。与采用同一互斥量的工具串行，先开输入，整次查询独占接口对。
            using var mutex = new Mutex(false, @"Local\ZowieU2DW.HidQuery.v1");
            try { if (!mutex.WaitOne(50)) return Reading.Failed("卓威接口忙"); }
            catch (AbandonedMutexException) { /* 本线程已取得互斥量，查询前仍排空旧报告。 */ }
            try
            {
                using var input = new VendorProtocol.ExpansionHidLink(Rules(pid, true), pair.Input, trace);
                using var output = IsCw(pid) ? null : new VendorProtocol.ExpansionHidLink(Rules(pid, false), pair.Output, trace);
                return Exchange(pid, input, output ?? input, trace,
                    pair.Input is { Usage: 0, Output: 0 } && pair.Output is { Usage: 0, Input: 0 });
            }
            finally { mutex.ReleaseMutex(); }
        }, 2600);
    }

    internal static Reading Exchange(ushort pid, Link input, Link output, BatteryReplay.Trace trace, bool standardPair = false)
    {
        long deadline = input.Now + 2100;
        bool pairingChanged = false;
        byte[] Transfer(byte cmd, long limit, BatteryReplay.Trace evidence)
        {
            var request = Request(pid, cmd);
            int drained = 0;
            while (drained < 16 && input.Now < limit && input.Read(1) is { Length: > 0 }) drained++;
            int left = (int)(limit - input.Now);
            if (drained == 16 || left <= 0 || !output.Write(request, Math.Min(left, 200))) return null;
            evidence?.Add("zowie-request", true, cmd, request, keep: true);
            left = (int)(limit - input.Now);
            if (left <= 0) return null;
            long end = Math.Min(limit, input.Now + 900);
            var raw = input.Read(Math.Min(left, 900));
            if (input.Now > end || raw == null)
            {
                evidence?.Add("zowie-deadline", false, cmd);
                return null;
            }
            if (!Valid(pid, cmd, raw))
            {
                // 明确的离线或重新配对会使本轮电量也失效。普通 DPI 读失败不影响电量。
                pairingChanged = EwReceiver(pid) && cmd is 0x55 or 0x53 && EwShortReply(raw);
                return null;
            }
            // CW 和 EW 只保留已解释的前缀，尾部可能含有与电量无关的信息。
            if (evidence != null) evidence.Add("zowie-response", true, cmd, raw[..Prefix(pid, cmd)], keep: true);
            return raw;
        }
        var result = Decode(pid, cmd => Transfer(cmd, deadline, trace));
        if (result.Status == State.Failed)
        {
            trace?.Add("zowie-response-invalid", false, result: result.Diagnostic);
            return result;
        }
        // 仅 8507/8511 已验证的专用集合可查。收包记录不证明电池采样时间或当前在线。
        if (pid == Dw && standardPair)
        {
            try
            {
                var evidence = trace == null ? null : new BatteryReplay.Trace();
                var stats = Transfer(0x24, Math.Min(deadline, input.Now + 80), evidence);
                if (stats != null)
                {
                    // 只附上成功的请求与应答，保留原时间戳。超时不影响已有电压回放。
                    trace?.Append(evidence.Snapshot());
                    return WithRadioEvidence(result, stats);
                }
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or InvalidDataException)
            {
                trace?.Add("receiver-statistics", false, result: ex.GetType().Name);
            }
            return result;
        }
        if (!VoltageUsb(pid) && pid != EwUsb && !EwReceiver(pid)) return result;

        // 电量已独立核实。DPI 只占用剩余时间，不把其他配置字节收进诊断包。
        long dpiEnd = Math.Min(deadline, input.Now + 350);
        try
        {
            byte cmd = VoltageUsb(pid) ? (byte)0x07 : (byte)0x35;
            var raw = Transfer(cmd, dpiEnd, null);
            if (raw == null)
            {
                trace?.Add("dpi-read", false, result: "no-validated-reply");
                return result;
            }
            if (EwReceiver(pid) && (Transfer(0x55, dpiEnd, null) == null || Transfer(0x53, dpiEnd, null) == null))
            {
                if (pairingChanged)
                {
                    trace?.Add("zowie-response-invalid", false, result: "pairing-changed");
                    return Reading.Failed("EW 读取 DPI 时在线状态或配对型号变化");
                }
                trace?.Add("dpi-read", false, result: "unconfirmed-pairing");
                return result;
            }
            int x = CurrentDpi(pid, raw);
            if (VoltageUsb(pid) && raw[2] == 6)
            {
                // 自定义档的两个小端值分别送到传感器 X/Y 参数。只读快照不提供写入档位。
                int y = raw[10] + 256 * raw[11];
                if (x != y) return result with
                {
                    DpiValue = x,
                    Dpi = new MouseDpiState(0, 0, 1, true, [x], MouseDpiProtocol.Zowie, Writable: false, CurrentY: y)
                };
            }
            return result with { DpiValue = x };
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or InvalidDataException)
        {
            trace?.Add("dpi-read", false, result: ex.GetType().Name);
        }
        return result;
    }

    internal static Reading WithRadioEvidence(Reading reading, byte[] stats) =>
        reading.CachedCentivolts.HasValue && reading.ZowieMouseFirmware.HasValue &&
        Valid(Dw, 0x24, stats) && stats[1] != 0
            ? reading with { ZowieReceivedPackets = true, Diagnostic = reading.Diagnostic + " · 接收器有收包记录" }
            : reading;

    internal static int Prefix(ushort pid, byte cmd) => IsCw(pid) ? 4 : CachedReceiver(pid) || VoltageUsb(pid) ? 16 : cmd == 0x15 ? 6 : 3;
    private static int Big(byte[] r) => r[1] * 256 + r[2];
    // EW 走官方 GetDpi。旧款直连按固件表读取，分离的 X/Y 不合成单一读数。
    private static int CurrentDpi(ushort pid, byte[] r)
    {
        bool wired = VoltageUsb(pid);
        int stage = wired ? r[2] : r[1] - 0x20;
        if (stage is >= 0 and <= 5)
        {
            ReadOnlySpan<int> presets = [400, 800, 1000, 1200, 1600, 3200];
            return presets[stage];
        }
        if (stage != 6) return -1;
        if (!wired)
        {
            int dpi = r[2] * 256 + r[3];
            return dpi is >= 100 and <= 42000 ? dpi : -1;
        }
        int x = r[8] + 256 * r[9], y = r[10] + 256 * r[11];
        static bool Axis(int dpi) => dpi is >= 50 and <= 26000 && dpi % 50 == 0;
        return Axis(x) && Axis(y) ? x : -1;
    }

    // 延迟的 DPI 回复也可能以 09 22 C8 开头，必须排除它及较长的电池回复。
    private static bool EwShortReply(byte[] raw) =>
        raw is { Length: 16 } && raw[0] == 9 && raw[2] == 0xC8 && raw[4] != 0xC8 && raw[5] != 0xC8;

    internal static bool Valid(ushort pid, byte cmd, byte[] r)
    {
        if (IsCw(pid))
            return cmd == 3 && r is { Length: 64 } && r[3] == 0xEC && r[2] <= 100 &&
                r[0] + 256 * r[1] is >= 3000 and <= 4500;
        if (r is not { Length: 16 } || r[0] != 9 || !IsQuery(pid, cmd)) return false;
        if (cmd == 0x07)
            return r[1] == 0xFF && r[5] == 0 && r[12] == 0xC8 &&
                !r.AsSpan(13).ContainsAnyExcept((byte)0) && CurrentDpi(pid, r) > 0;
        if (cmd == 0x35)
            return r[4] == 0xC8 && CurrentDpi(pid, r) > 0;
        if (pid == U2Receiver)
        {
            // 只匹配公开的 8027 版本应答。未知的 01 不解释为在线或充电。
            if (cmd == 0x40) return r.AsSpan().SequenceEqual(Packet(16, 9, 0x80, 0x27, 1, 0xC8));
            return Big(r) is > 300 and <= 450 && r[3] == 0 && r[4] == 0xC8 &&
                !r.AsSpan(5).ContainsAnyExcept((byte)0);
        }
        if (VoltageUsb(pid))
        {
            // 官方 DW 和 U2 有线固件 0x15 返回厘伏和三态码。不能把状态码当百分比或充电位。
            if (r[4] != 0xC8 || r.AsSpan(5).ContainsAnyExcept((byte)0)) return false;
            return cmd switch
            {
                0x40 => r[3] == 0 && (pid == U2Usb ? Big(r) == 0x2511 : DwFirmware(Big(r))),
                0x15 => Big(r) is > 300 and <= 450 && r[3] <= 2,
                _ => false
            };
        }
        if (pid == Dw)
        {
            // B424 读取上个统计窗口的按包平均值。零也可能来自有效样本，不能据此判离线。
            if (cmd == 0x24) return r[2] == 0 && r[3] == 0xC8 && !r.AsSpan(4).ContainsAnyExcept((byte)0);
            int marker = cmd == 0x25 ? 3 : 4;
            if (r[marker] != 0xC8 || (marker == 4 && r[3] != 0) || r.AsSpan(marker + 1).ContainsAnyExcept((byte)0)) return false;
            return cmd switch
            {
                0x40 => Big(r) is 0x8507 or 0x8511,
                0x25 => Big(r) == 0x2511 || DwFirmware(Big(r)),
                0x15 => Big(r) is > 300 and <= 450,
                _ => false
            };
        }
        // 短回复与部分电池数据共用前缀，不能把延迟到达的电池包当成在线证明。
        return (EwReceiver(pid) || pid == EwUsb) && cmd switch
        {
            0x55 => EwShortReply(r) && r[1] == 1,
            0x53 => EwShortReply(r) && r[1] == 0x22,
            0x15 => r[5] == 0xC8 && Big(r) is >= 300 and <= 450 && r[3] <= 100 && r[4] <= 1,
            _ => false
        };
    }

    // 实时和诊断回放共用顺序及跨帧约束。query 仅返回已通过 Valid 的响应。
    internal static Reading Decode(ushort pid, Func<byte, byte[]> query)
    {
        if (pid == U2Receiver)
        {
            if (query(0x40) == null || query(0x15) is not { } cached)
                return Reading.Failed("初代 U2 原装接收器版本或缓存电压未确认");
            return new Reading(-1, false, false, State.Online, "接收器缓存 · 鼠标在线状态未知", "ZOWIE U2 接收器")
                { CachedCentivolts = Big(cached) };
        }
        if (pid == EwUsb)
        {
            // 直连无配对查询，复读同一接口核对百分比及独立充电位。
            if (query(0x15) is not { } a || query(0x15) is not { } b)
                return Reading.Failed("U2-EW USB 两次电池应答未确认");
            if (a[3] != b[3] || a[4] != b[4])
            {
                // 插拔或跨过 1% 边界时，在原时限内补一次。后两帧的电量和充电位都要稳定。
                if (Math.Abs(a[3] - b[3]) > 1 || query(0x15) is not { } last ||
                    last[3] != b[3] || last[4] != b[4])
                    return Reading.Failed("U2-EW USB 电量变化未确认");
                b = last;
            }
            return EwBattery(b, "EW USB 电池状态");
        }
        if (VoltageUsb(pid))
        {
            if (query(0x40) is not { } start || query(0x15) is not { } wired ||
                query(0x40) is not { } end || Big(start) != Big(end))
                return Reading.Failed("卓威 USB 固件或电压未确认");
            // 两种供电信号均进入充电灯分支，充满还依赖独立引脚和计数器，回包没有该位。
            bool mode = wired[3] != 0;
            return new Reading(-1, false, false, State.Online,
                mode ? "USB 电压 · 充电或已满" : "USB 电压 · 常规模式", UsbName(pid))
                { Millivolts = Big(wired) * 10, ZowieChargeMode = mode };
        }
        if (pid == Dw)
        {
            if (query(0x40) == null || query(0x25) is not { } before || query(0x15) is not { } battery ||
                query(0x25) is not { } after || Big(before) != Big(after))
                return Reading.Failed("DW 未确认稳定的鼠标固件和缓存电压");
            int cv = Big(battery);
            return new Reading(-1, false, false, State.Online, $"接收器缓存 {Band(cv, null)} · 非实时百分比", "ZOWIE DW")
            { CachedCentivolts = cv, ZowieMouseFirmware = Big(before) };
        }
        if (IsCw(pid))
        {
            if (query(3) is not { } first || query(3) is not { } second)
                return Reading.Failed("EC-CW 两次电量未确认");
            // 跨过 1% 边界时只补读一次，仍须相邻两包一致，共用原查询时限。
            if (first[2] != second[2])
            {
                if (Math.Abs(first[2] - second[2]) != 1 || query(3) is not { } last || last[2] != second[2])
                    return Reading.Failed("EC-CW 电量变化未确认");
                second = last;
            }
            return new Reading(second[2], false, false, State.Online, "EC-CW 设备上报百分比", "ZOWIE EC-CW")
            { Millivolts = second[0] + 256 * second[1] };
        }
        if (query(0x55) == null || query(0x53) == null || query(0x15) is not { } ew ||
            query(0x55) == null || query(0x53) == null) return Reading.Failed("EW 在线状态、配对型号或电量未确认");
        return EwBattery(ew, "EW 配对型号 22 与电池状态");
    }

    private static Reading EwBattery(byte[] ew, string diagnostic) =>
        new(ew[3], ew[4] == 1, true, ew[4] == 1 ? State.Charging : State.Online, diagnostic, EwModel)
        { Millivolts = Big(ew) * 10 };
}
