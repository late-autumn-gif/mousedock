using System;
using System.IO;
using System.Security.Cryptography;

namespace MouseDock.Services.Detection;

/// <summary>
/// VGN 蜻蜓 F1 系列（3554:F503，产品串 "VGN Mouse 2.4G Receiver"）。
///
/// 协议来源：用户提供的 1.1.1+bac923f 构建里 <c>VgnF1Protocol</c> 的反编译结果，
/// 该构建已在真机上跑通这款鼠标的电量。DPI 另按 VGN HUB 网页驱动核对。
///
/// 帧：17 字节，<c>[0]=0x08</c>、<c>[1]=命令</c>，<c>[16] = 0x55 - sum([0..15])</c>。
/// 命令 1 = 身份（[5]=8，[6..9] 随机，应答 [10],[11] 是 CID/MID），
/// 命令 3 = 在线状态、命令 4 = 电量；应答 <c>[6]</c> 分别给状态与百分比，<c>[7]</c> 是充电位。
/// </summary>
internal static class VgnF1Protocol
{
    internal const string Model = "VGN F1 MOBA";
    internal const string Product = "VGN Mouse 2.4G Receiver";

    internal static bool IsCandidate(ushort vid, ushort pid, string product) =>
        vid == 0x3554 && pid == 0xF503 &&
        string.Equals(product?.Trim(), Product, StringComparison.OrdinalIgnoreCase);

    internal static bool MatchesChannel(ushort vid, ushort pid, string product, ushort page, ushort usage,
        int input, int output, int feature) =>
        IsCandidate(vid, pid, product) && MatchesSignature(page, usage, input, output, feature);

    /// <summary>只校验集合签名，不校验产品串（读取阶段拿不到产品名）。</summary>
    internal static bool MatchesSignature(ushort page, ushort usage, int input, int output, int feature) =>
        page == 0xFF02 && usage == 2 && input == 17 && output == 17 && feature == 0;

    /// <summary>身份应答里 [10],[11] 拼出的 CID/MID；这三个值才确认是 MOBA。</summary>
    internal static bool IsMobaIdentity(string identity) => identity is "2,5" or "2,6" or "2,33";

    // 同一接收器可配对不同鼠标。型号取自 VGN HUB 的 F1 MID 表。
    internal static string ModelForIdentity(string identity) => identity switch
    {
        "2,1" or "2,2" or "2,23" or "2,24" => "VGN F1 Pro",
        "2,3" or "2,4" or "2,25" or "2,26" => "VGN F1 Pro Max",
        "2,48" => "VGN F1 Pro Max Elden",
        "2,52" => "VGN F1 Pro Max JOJO",
        "2,19" or "2,20" or "2,21" or "2,22" => "VGN F1 S",
        _ => IsMobaIdentity(identity) ? Model : null
    };

    private static byte[] Command(byte command)
    {
        if (command is not (3 or 4)) throw new ArgumentOutOfRangeException(nameof(command));
        var frame = new byte[17];
        frame[0] = 8;
        frame[1] = command;
        SetChecksum(frame);
        return frame;
    }

    private static byte[] IdentityCommand()
    {
        var frame = new byte[17];
        frame[0] = 8;
        frame[1] = 1;
        frame[5] = 8;
        RandomNumberGenerator.Fill(frame.AsSpan(6, 4));
        SetChecksum(frame);
        return frame;
    }

    internal static void SetChecksum(byte[] frame)
    {
        int sum = 0;
        for (int i = 0; i < 16; i++) sum += frame[i];
        frame[16] = (byte)(85 - sum);
    }

    internal static bool ValidReply(ReadOnlySpan<byte> reply, byte[] request) =>
        ValidEnvelope(reply, request) && reply[3] == 0 && reply[4] == 0;

    internal static bool ValidEnvelope(ReadOnlySpan<byte> reply, byte[] request)
    {
        if (reply.Length != 17 || reply[0] != 8 || reply[1] != request[1] ||
            reply[2] != 0 || reply.SequenceEqual(request)) return false;
        int sum = 0;
        for (int i = 0; i < reply.Length; i++) sum += reply[i];
        return (sum & 0xFF) == 85;
    }

    private static byte[] Exchange(ReferenceBatteryProtocol.ILink link, byte[] request, long deadline, int timeoutMs,
        Func<byte[], byte[], bool> matches = null)
    {
        long until = Math.Min(deadline, link.Now + timeoutMs);
        bool drained = false;
        for (int i = 0; i < 32; i++)
        {
            if (link.Now >= until) break;
            byte[] stale = link.Read(1);
            if (stale == null || stale.Length <= 0)
            {
                drained = true;
                break;
            }
        }
        if (!drained) throw new IOException("旧输入队列未清空");
        if (link.Now >= until || !link.Write(request, (int)Math.Min(300L, until - link.Now)))
            throw new IOException("请求未完整发送");
        for (int i = 0; i < 128; i++)
        {
            if (link.Now >= until) break;
            byte[] reply = link.Read((int)Math.Max(1L, Math.Min(100L, until - link.Now)));
            if (reply != null && (matches?.Invoke(reply, request) ?? ValidReply(reply, request))) return reply;
        }
        return null;
    }

    internal static DpiSnapshot ReadF2Dpi(DpiProfile profile, IDpiLink link)
    {
        const int maximum = 36000;
        long deadline = link.Now + 5000;
        // FB3D/FB3E 也是其它 VGN 鼠标的入口。实际车型取自握手的 CID/MID。
        bool IsF2ProMax(byte[] frame) => frame is { Length: 17 } && frame[5] >= 7 &&
            frame[10] == 118 && frame[11] is >= 9 and <= 12 &&
            (profile.Wired ? frame[12] is 2 or 3 : frame[12] is 0 or 1 or 4 or 5);
        var identity = Exchange(link, IdentityCommand(), deadline, 650);
        if (!IsF2ProMax(identity)) throw new InvalidDataException("VGN 握手未确认 F2 Pro Max");
        var online = Exchange(link, Command(3), deadline, 650);
        if (online == null || online[5] < 4 || online[6] != 1)
            throw new InvalidDataException("VGN F2 Pro Max 未在线");

        bool StillPaired()
        {
            var current = Exchange(link, IdentityCommand(), deadline, 650);
            var presence = Exchange(link, Command(3), deadline, 650);
            return IsF2ProMax(current) && current.AsSpan(10, 3).SequenceEqual(identity.AsSpan(10, 3)) &&
                presence != null && presence[5] >= 4 && presence[6] == 1 &&
                presence.AsSpan(7, 3).SequenceEqual(online.AsSpan(7, 3));
        }

        var dpi = VgnF1Dpi.ReadOrChange(null, "F2 Pro Max",
            request => Exchange(link, request, deadline, 350, VgnF1Dpi.MatchesResponse), StillPaired, maximum);
        if (dpi?.CurrentY is not int y) throw new InvalidDataException("VGN F2 Pro Max 当前 DPI 未确认");
        return new(profile, 0, [new(dpi.Values[dpi.Index], y)], "current-only", 50, maximum, 50, false,
            $"VGN F2 Pro Max · 第 {dpi.Index + 1} 档 · 只读");
    }

    internal static ReferenceBatteryProtocol.Reading Read(ReferenceBatteryProtocol.ILink link,
        bool readDpi = false, MouseDpiChange change = null)
    {
        try
        {
            long deadline = link.Now + 3500;
            string identity = null;
            string model = null;
            byte[] hello = Exchange(link, IdentityCommand(), deadline, 650);
            if (hello != null && hello[5] == 8 && hello[12] <= 5)
            {
                identity = hello[10] + "," + hello[11];
                model = ModelForIdentity(identity);
            }
            byte[] online = Exchange(link, Command(3), deadline, 800);
            if (online == null || online[6] != 1)
                return ReferenceBatteryProtocol.Reading.Failed("VGN F1 未取得本轮在线响应，未读取电量");
            byte[] battery = Exchange(link, Command(4), deadline, 800);
            if (battery == null || battery[6] > 100)
                return ReferenceBatteryProtocol.Reading.Failed("VGN F1 电量响应无效或超时");
            byte[] confirm = Exchange(link, Command(3), deadline, 800);
            if (confirm == null || confirm[6] != 1 || !online.AsSpan(7, 3).SequenceEqual(confirm.AsSpan(7, 3)))
                return ReferenceBatteryProtocol.Reading.Failed("VGN F1 电量查询前后在线状态或配对地址不一致");
            bool charging = battery[7] == 1;
            string diagnostic = "VGN F1 本轮在线/电量/在线响应，配对地址一致；CID/MID=" + (identity ?? "未取得") +
                "；RX=" + Convert.ToHexString(online) + "/" + Convert.ToHexString(battery) + "/" + Convert.ToHexString(confirm);
            var reading = new ReferenceBatteryProtocol.Reading(battery[6], charging, true,
                charging ? ReferenceBatteryProtocol.State.Charging : ReferenceBatteryProtocol.State.Online,
                diagnostic, model, identity);
            if (!readDpi || model == null || (change != null && change.Expected.Protocol != MouseDpiProtocol.VgnF1Moba)) return reading;

            try
            {
                deadline = link.Now + (change == null ? 3700 : 7500);
                bool StillPaired()
                {
                    var current = Exchange(link, IdentityCommand(), deadline, 450);
                    var presence = Exchange(link, Command(3), deadline, 450);
                    return current != null && current[5] == 8 && current[12] <= 5 &&
                        current.AsSpan(10, 2).SequenceEqual(hello.AsSpan(10, 2)) && presence != null && presence[6] == 1 &&
                        presence.AsSpan(7, 3).SequenceEqual(online.AsSpan(7, 3));
                }
                string paired = $"{identity}/{Convert.ToHexString(online.AsSpan(7, 3))}";
                var dpi = VgnF1Dpi.ReadOrChange(change, paired,
                    request => Exchange(link, request, deadline, 350, VgnF1Dpi.MatchesResponse), StillPaired);
                return reading with { Dpi = dpi };
            }
            catch (IOException) { return reading; }
        }
        catch (Exception ex)
        {
            return ReferenceBatteryProtocol.Reading.Failed("VGN F1 查询失败：" + ex.Message);
        }
    }
}

