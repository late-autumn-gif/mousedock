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
    internal const ushort Vid = 0x04A5, Dw = 0x800A, Cw = 0x8006;
    internal const string EwModel = "ZOWIE U2-EW";
    internal static readonly string[] DwModels = ["EC1-DW", "EC2-DW", "EC3-DW", "FK2-DW", "S2-DW", "ZA13-DW", "U2-DW"];
    internal static readonly string[] CwModels = ["EC1-CW", "EC2-CW"];
    internal static bool Matches(ushort vid, ushort pid) => vid == Vid && pid is Dw or Cw or 0x8020 or 0x8021;
    internal static string[] Choices(DeviceInfo device) =>
        device.HandledByLabel != nameof(HandledBy.ExtraMouse) ? [] : device.Detail switch
        {
            "04A5:800A" => DwModels,
            "04A5:8006" => CwModels,
            _ => []
        };

    // 接收器的固件版本无法区分具体鼠标。不选型号时只显示缓存电压。
    internal static string Band(int cv, string model)
    {
        if (!DwModels.Contains(model)) return $"{cv / 100}.{cv % 100:D2}V";
        bool ec = model.StartsWith("EC", StringComparison.Ordinal);
        return cv >= (ec ? 390 : 381) ? "≈高" : cv >= (ec ? 376 : 374) ? "≈中" : "≈低";
    }

    internal static bool Input(ushort pid, ushort page, ushort usage, int input, int output) => pid == Cw
        ? page == 0x00FF && usage == 1 && input == 65 && output == 65
        : page == 0xFF04 && input == 16;
    internal static bool Output(ushort pid, ushort page, int output) => pid != Cw && page == 0xFF03 && output == 16;

    internal static (Channel Input, Channel Output)? Channels(ushort vid, ushort pid, IReadOnlyList<Channel> channels)
    {
        if (!Matches(vid, pid) || InstanceScope.Current == null) return null;
        var local = channels.Where(c => c.Vid == vid && c.Pid == pid &&
            InstanceScope.MatchesUsbInstance(InstanceScope.Current, c.Path, vid, pid)).ToArray();
        var input = local.Where(c => Input(pid, c.UsagePage, c.Usage, c.Input, c.Output)).ToArray();
        if (input.Length != 1) return null;
        if (pid == Cw) return (input[0], input[0]);
        var output = local.Where(c => Output(pid, c.UsagePage, c.Output)).ToArray();
        return output.Length == 1 && !string.Equals(input[0].Path, output[0].Path, StringComparison.OrdinalIgnoreCase)
            ? (input[0], output[0]) : null;
    }

    private static bool IsQuery(ushort pid, byte command) => (pid, command) is
        (Cw, 3) or (Dw, 0x40 or 0x25 or 0x15) or (0x8020 or 0x8021, 0x55 or 0x53 or 0x15);

    internal static byte[] Request(ushort pid, byte command)
    {
        if (!IsQuery(pid, command)) throw new InvalidDataException("不支持的卓威查询");
        return pid == Cw ? Packet(65, 0, 0xA5, command) : Packet(16, 8, 0xB4, command);
    }

    internal static ExpansionHidRules Rules(ushort pid, bool input) => new(Family,
        c => c.Vid == Vid && c.Pid == pid && (input ? Input(pid, c.UsagePage, c.Usage, c.Input, c.Output) : Output(pid, c.UsagePage, c.Output)),
        (_, m) => Require(pid == Cw ? m.InputIds.SetEquals([0]) && m.OutputIds.SetEquals([0])
            : input ? m.InputIds.SetEquals([9]) : m.OutputIds.SetEquals([8]), "卓威报告号不匹配"),
        Passive: input && pid != Cw, UnnumberedInput: pid == Cw,
        OutputAllowed: frame => (!input || pid == Cw) && frame is { Length: >= 3 } &&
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
                using var output = pid == Cw ? null : new VendorProtocol.ExpansionHidLink(Rules(pid, false), pair.Output, trace);
                return Exchange(pid, input, output ?? input, trace);
            }
            finally { mutex.ReleaseMutex(); }
        }, 2600);
    }

    internal static Reading Exchange(ushort pid, Link input, Link output, BatteryReplay.Trace trace)
    {
        long deadline = input.Now + 2100;
        byte[] Query(byte cmd)
        {
            var request = Request(pid, cmd);
            int drained = 0;
            while (drained < 16 && input.Now < deadline && input.Read(1) is { Length: > 0 }) drained++;
            int left = (int)(deadline - input.Now);
            if (drained == 16 || left <= 0 || !output.Write(request, Math.Min(left, 200))) return null;
            trace?.Add("zowie-request", true, cmd, request, keep: true);
            left = (int)(deadline - input.Now);
            if (left <= 0) return null;
            long end = Math.Min(deadline, input.Now + 900);
            var raw = input.Read(Math.Min(left, 900));
            if (input.Now > end || raw == null)
            {
                trace?.Add("zowie-deadline", false, cmd);
                return null;
            }
            if (!Valid(pid, cmd, raw)) return null;
            // CW 和 EW 只保留已解释的前缀，尾部可能含有与电量无关的信息。
            if (trace != null) trace.Add("zowie-response", true, cmd, raw[..Prefix(pid, cmd)], keep: true);
            return raw;
        }
        var result = Decode(pid, Query);
        if (result.Status == State.Failed) trace?.Add("zowie-response-invalid", false, result: result.Diagnostic);
        return result;
    }

    internal static int Prefix(ushort pid, byte cmd) => pid == Cw ? 4 : pid == Dw ? 16 : cmd == 0x15 ? 6 : 3;
    private static int Big(byte[] r) => r[1] * 256 + r[2];
    internal static bool Valid(ushort pid, byte cmd, byte[] r)
    {
        if (pid == Cw)
            return cmd == 3 && r is { Length: 64 } && r[3] == 0xEC && r[2] <= 100 &&
                r[0] + 256 * r[1] is >= 3000 and <= 4500;
        if (r is not { Length: 16 } || r[0] != 9) return false;
        if (pid == Dw)
        {
            int marker = cmd == 0x25 ? 3 : 4;
            if (r[marker] != 0xC8 || (marker == 4 && r[3] != 0) || r.AsSpan(marker + 1).ContainsAnyExcept((byte)0)) return false;
            return cmd switch
            {
                0x40 => Big(r) is 0x8507 or 0x8511,
                0x25 => Big(r) is 0x2524 or 0x2526,
                0x15 => Big(r) is > 300 and < 500,
                _ => false
            };
        }
        return pid is 0x8020 or 0x8021 && cmd switch
        {
            0x55 => r[2] == 0xC8 && r[1] == 1,
            0x53 => r[2] == 0xC8 && r[1] == 0x22,
            0x15 => r[5] == 0xC8 && Big(r) is >= 300 and <= 500 && r[3] <= 100 && r[4] <= 1,
            _ => false
        };
    }

    // 实时和诊断回放共用顺序及跨帧约束。query 仅返回已通过 Valid 的响应。
    internal static Reading Decode(ushort pid, Func<byte, byte[]> query)
    {
        if (pid == Dw)
        {
            if (query(0x40) == null || query(0x25) is not { } before || query(0x15) is not { } battery ||
                query(0x25) is not { } after || Big(before) != Big(after))
                return Reading.Failed("DW 未确认稳定的鼠标固件和缓存电压");
            int cv = Big(battery);
            return new Reading(-1, false, false, State.Online, $"接收器缓存 {Band(cv, null)} · 非实时百分比", "ZOWIE DW")
            { CachedCentivolts = cv };
        }
        if (pid == Cw)
        {
            if (query(3) is not { } first || query(3) is not { } second || first[2] != second[2])
                return Reading.Failed("EC-CW 两次电量未确认");
            return new(second[2], false, false, State.Online, "EC-CW 设备上报百分比", "ZOWIE EC-CW");
        }
        if (query(0x55) == null || query(0x53) == null || query(0x15) is not { } ew ||
            query(0x55) == null || query(0x53) == null) return Reading.Failed("EW 在线状态、配对型号或电量未确认");
        return new(ew[3], ew[4] == 1, true, ew[4] == 1 ? State.Charging : State.Online, "EW 配对型号 22 与电池状态", EwModel);
    }
}
