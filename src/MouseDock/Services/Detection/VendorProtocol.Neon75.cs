using System;
using System.Collections.Generic;
using System.Threading;
using System.Runtime.InteropServices;

namespace MouseDock.Services.Detection
{
    internal static partial class VendorProtocol
    {
        // 每个接口、每轮查询单独计数。普通读数允许小幅变化，100% 必须连续两次一致。
        internal struct Neon75Replies
        {
            private int _valid;
            private bool _previousFull;
            private bool _previousCharge;
            private bool _lowerSeen;
            private int _sleepFrames;

            internal void Interrupted()
            {
                _previousFull = false;
                _sleepFrames = 0;
            }

            // 仅主动请求的连续两帧明确休眠才算休眠，超时、忙及被动缓存均不算。
            internal bool ConfirmSleep(ReadOnlySpan<byte> frame)
            {
                bool asleep = frame.Length == 65 && frame[0] == 0 && frame[1] == 0 &&
                    frame[2] <= 100 && frame[4] == 1 && frame[10] <= 1;
                _previousFull = false;
                if (!asleep) { _sleepFrames = 0; return false; }
                _valid = 0;
                return ++_sleepFrames >= 2;
            }

            internal bool Confirm(int level, bool charging)
            {
                _sleepFrames = 0;
                _valid++;
                _lowerSeen |= level < 99;
                bool confirmed = level == 100
                    ? _previousFull && _previousCharge == charging && !_lowerSeen
                    : _valid >= 2;
                _previousFull = level == 100;
                _previousCharge = charging;
                return confirmed;
            }
        }

        internal sealed class Neon75BatteryHistory
        {
            private const int SuspiciousRise = 15;
            private static readonly TimeSpan RecentWindow = TimeSpan.FromMinutes(3);
            private long _acceptedAt;
            private bool _holdingJump;
            private long? _lastRejectedFull;
            internal int Level { get; private set; } = -1;

            internal bool TryAccept(int reportedLevel, long now)
            {
                if (reportedLevel is < 1 or > 100) return false;
                // 插线可让 86/87% 直接跳至 100%，低于通用的 15 点阈值。
                // 连续偏高不算新证据。长时间没有观测后允许重新建立基线。
                if (reportedLevel == 100 && Level is >= 0 and < 99 &&
                    (_holdingJump || now - (_lastRejectedFull ?? _acceptedAt) <= RecentWindow.TotalMilliseconds))
                {
                    _lastRejectedFull = now;
                    return false;
                }
                // Two valid F7 frames can agree on the same cable-induced jump.
                // Repeating that value cannot independently confirm it.
                if (Level >= 0 && reportedLevel - Level >= SuspiciousRise &&
                    (_holdingJump || now - _acceptedAt <= RecentWindow.TotalMilliseconds))
                {
                    _holdingJump = true;
                    return false;
                }
                Level = reportedLevel;
                _acceptedAt = now;
                _lastRejectedFull = null;
                _holdingJump = false;
                return true;
            }
        }

        private static readonly Dictionary<string, Neon75BatteryHistory> Neon75History = new(StringComparer.OrdinalIgnoreCase);

        // 旧版通用缓存中的 100 可能来自未验证的历史数据，只信任新版独立键。
        private static string Neon75CacheKey(string key) => key + ":neon75-f7-v2";

        internal static int Neon75CachedLevel(IReadOnlyDictionary<string, int> cache, string key)
        {
            if (cache.TryGetValue(Neon75CacheKey(key), out int current) && current is >= 1 and <= 100)
                return current;
            return cache.TryGetValue(key, out int legacy) && legacy is >= 1 and < 100 ? legacy : -1;
        }

        internal static bool IsNeon75Air(ushort vid, ushort pid) => vid == 0x391D && pid == 0x2A05;
        internal static bool IsNeon75StatusChannel(ushort vid, ushort pid, int page, int usage, int featureLength) =>
            IsNeon75Air(vid, pid) && page == 0xFFFF && usage == 2 && featureLength == 65;

        internal static byte[] BuildNeon75StatusRequest()
        {
            // Official V HUB RyServe.setStatus(): 64-byte Feature payload,
            // F7 + six zeros + (255 - sum(header) % 256), report ID zero.
            var frame = new byte[65];
            frame[1] = 0xF7;
            frame[8] = 0x08;
            return frame;
        }

        internal static bool TryParseNeon75Status(ReadOnlySpan<byte> frame, out int level, out bool charging)
        {
            level = -1; charging = false;
            if (frame.Length != 65 || frame[0] != 0) return false;
            var body = frame[1..];
            // Captured on the exact receiver after F7: 00 52 00 00 01 01 01...
            // Official fields: battery[1], sleep[3], charging[9]. An empty
            // response is NOT 100%, even though the vendor UI defaults to 100.
            if (body[0] != 0 || body[1] < 1 || body[1] > 100 || body[3] != 0 || body[9] > 1) return false;
            level = body[1]; charging = body[9] == 1;
            return true;
        }

        public static int TryReadNeon75(ushort vid, ushort pid, bool allowQuery, out bool charging, out bool stale,
            out bool sleeping, string path)
        {
            charging = false; stale = false; sleeping = false;
            if (!IsNeon75Air(vid, pid) || string.IsNullOrEmpty(path)) return -1;
            string key = InstanceScope.Current ?? $"{vid:X4}:{pid:X4}";
            var scan = BatteryReplay.Current;
            bool persistentCache = InstanceScope.Current != null && scan == null;
            if (persistentCache) LoadBatteryCache();
            if (!Neon75History.TryGetValue(key, out var history))
                Neon75History[key] = history = new Neon75BatteryHistory();
            var trace = scan == null ? null : new BatteryReplay.Trace();
            string instance = InstanceScope.Current;
            string channel = null;
            void Record(string status, int level = -1) =>
                scan?.AddQuery(instance ?? key, channel, "Neon75Feature", status, "VGN Neon75 Air", level, trace);
            IntPtr h = CreateFile(path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
                IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
            if (h == IntPtr.Zero || h == new IntPtr(-1))
            {
                trace?.Add("open", false, nativeError: Marshal.GetLastWin32Error());
                return Unavailable(out stale);
            }
            try
            {
                var attributes = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf<HIDD_ATTRIBUTES>() };
                if (!HidD_GetAttributes(h, ref attributes) || attributes.VendorID != vid || attributes.ProductID != pid) return Unavailable(out stale);
                var caps = Caps(h);
                if (!IsNeon75StatusChannel(vid, pid, caps.UsagePage, caps.Usage, caps.FeatureReportByteLength)) return Unavailable(out stale);
                channel = path;
                var replies = new Neon75Replies();
                for (int attempt = 0; attempt < (allowQuery ? 3 : 1); attempt++)
                {
                    if (allowQuery)
                    {
                        var request = BuildNeon75StatusRequest();
                        bool sent = HidD_SetFeature(h, request, request.Length);
                        trace?.Add("set-feature", sent, raw: request, keep: true,
                            nativeError: sent ? null : Marshal.GetLastWin32Error());
                        if (!sent) { replies.Interrupted(); continue; }
                        Thread.Sleep(attempt == 2 ? 20 : 5);
                    }
                    var response = new byte[65];
                    bool received = HidD_GetFeature(h, response, response.Length);
                    int? error = received ? null : Marshal.GetLastWin32Error();
                    int level = -1;
                    bool charge = false;
                    bool valid = received && TryParseNeon75Status(response, out level, out charge);
                    if (trace != null)
                    {
                        var evidence = received ? new byte[response.Length] : null;
                        if (received)
                            foreach (int index in new[] { 0, 1, 2, 4, 10 }) evidence[index] = response[index];
                        trace.Add("get-feature", valid, raw: evidence, keep: received,
                            result: !received ? "read-failed" : valid ? "accepted" :
                                response[4] != 0 ? "asleep-or-not-ready" : "invalid-status-frame",
                            nativeError: error);
                    }
                    if (!valid)
                    {
                        if (!received || !allowQuery) replies.Interrupted();
                        else if (replies.ConfirmSleep(response))
                        {
                            sleeping = true;
                            int last = PreviousLevel();
                            stale = last >= 0;
                            Record("Sleeping");
                            return last;
                        }
                        continue;
                    }
                    if (!allowQuery)
                    {
                        int cached = history.Level >= 0 ? history.Level : level == 100 ? PreviousLevel() : level;
                        stale = cached >= 0;
                        Record("Cached");
                        return cached;
                    }
                    if (!replies.Confirm(level, charge)) continue;
                    // 显示接收器上报值。百分比本身不代表充电中或已充满。
                    if (!history.TryAccept(level, Environment.TickCount64))
                    {
                        Record(level == 100 ? "Reported100Unverified" : "ReportedJumpUnverified", level);
                        int previous = PreviousLevel();
                        stale = previous >= 0;
                        return previous;
                    }
                    charging = charge;
                    if (persistentCache && (!_lastGood.TryGetValue(Neon75CacheKey(key), out int saved) || saved != level))
                    {
                        _lastGood.Remove(key);
                        _lastGood[Neon75CacheKey(key)] = level;
                        SaveBatteryCache();
                    }
                    Record(charge ? "Charging" : "Online", level);
                    return level;
                }
            }
            catch (Exception ex) { trace?.Add("exception", false, result: ex.GetType().Name); }
            finally { CloseHandle(h); }
            return Unavailable(out stale);

            int Unavailable(out bool cached)
            {
                Record(channel == null ? "NoMatchingChannel" : "NoValidatedReply");
                int last = PreviousLevel();
                cached = last >= 0;
                return last;
            }

            int PreviousLevel()
            {
                if (history.Level >= 0) return history.Level;
                return persistentCache ? Neon75CachedLevel(_lastGood, key) : -1;
            }
        }
    }
}
