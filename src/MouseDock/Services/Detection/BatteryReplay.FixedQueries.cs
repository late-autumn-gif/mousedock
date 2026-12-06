using System;
using System.Linq;

namespace MouseDock.Services.Detection;

internal static partial class BatteryReplay
{
    // 两条无序号的固定查询必须分别保有完整、按时间排列的请求和响应。
    private static T ReplayTwoFixedQueries<T>(Query query, string requestStage, string responseStage, string requestHex,
        int replyLength, int replyTimeoutMs, Func<byte[], T> decode)
    {
        var frames = (query.Samples ?? []).Where(sample => sample?.Stage == requestStage ||
            sample?.Stage == responseStage).ToArray();
        if (frames.Length != 4) return default;

        T result = default;
        for (int i = 0; i < frames.Length; i += 2)
        {
            var sent = frames[i];
            var reply = frames[i + 1];
            if (sent.Stage != requestStage || reply.Stage != responseStage ||
                sent is not { Ok: true, At: { } start } || sent.Hex != requestHex || sent.Length != requestHex.Length / 2 ||
                reply is not { Ok: true, Hex: { } hex, At: { } end } || reply.Length != replyLength || hex.Length != replyLength * 2 ||
                end < start || end - start > TimeSpan.FromMilliseconds(replyTimeoutMs) ||
                (i > 0 && start < frames[i - 1].At))
                return default;
            try { result = decode(Convert.FromHexString(hex)); }
            catch (FormatException) { return default; }
            if (result is null) return default;
        }
        return result;
    }
}
