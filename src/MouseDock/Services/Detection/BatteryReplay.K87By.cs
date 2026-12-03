using System;
using System.IO;
using System.Linq;

namespace MouseDock.Services.Detection;

internal static partial class BatteryReplay
{
    private static Result ReplayK87By(Query query, Collection[] collections)
    {
        Result Missing(string status) =>
            new(query.Receiver, query.Interface, query.Protocol, status, null, null, null, "unavailable");

        if (query.Status is not ("Online" or "Charging")) return Missing(query.Status);
        var receiver = collections.Where(c => c.Receiver == query.Receiver && !c.Excluded &&
            c.Vid == 0x05AC && c.Pid == 0x024F && c.Usage == 2 &&
            c.UsbRevision == KeyboardExpansionK87By.Revision && KeyboardExpansionK87By.MatchesProduct(c.Product)).ToArray();
        var channels = receiver.Where(c => c.InterfaceLabel == "MI_01/COL_01" &&
            c.Page == 0xFF02 && c.Input == 20 && c.Output == 20 && c.Feature == 0 &&
            c.ReportIds == "IN[13] OUT[13] FEATURE[]").ToArray();
        if (channels.Length != 1 || query.Interface.HasValue && query.Interface != channels[0].Interface ||
            receiver.Count(c => c.InterfaceLabel == "MI_01/COL_06" && c.Page == 0xFF04 &&
                c.Input == 0 && c.Output == 0 && c.Feature == 8 && c.ReportIds == "IN[] OUT[] FEATURE[06]") != 1)
            return Missing("collection-mismatch");

        var frames = (query.Samples ?? []).Where(s => s?.Stage is "k87-by-request" or "k87-by-response" or
            KeyboardExpansionK87By.CompactModelMatchStage).ToArray();
        if (frames.Length != 8) return Missing("incomplete-transaction");
        int index = 0;
        static byte[] Bytes(Sample sample, string stage)
        {
            if (sample.Stage != stage || !sample.Ok || sample.Length != 20 || sample.Hex?.Length != 40)
                throw new InvalidDataException("Invalid captured K87 BY frame");
            return Convert.FromHexString(sample.Hex);
        }

        try
        {
            var result = KeyboardExpansionK87By.Read(command =>
            {
                if (!Bytes(frames[index++], "k87-by-request").AsSpan().SequenceEqual(KeyboardExpansionK87By.Request(command)))
                    throw new InvalidDataException("Invalid captured K87 BY request");
                var response = frames[index++];
                // 用已脱敏的型号匹配结果供回放检查，电量仍取自两次原始电量应答。
                if (command == KeyboardExpansionK87By.Identify && response.Ok &&
                    response.Stage == KeyboardExpansionK87By.CompactModelMatchStage && response.Hex == null)
                    return KeyboardExpansionK87By.CompactModelResponse();
                return Bytes(response, "k87-by-response");
            });
            return new(query.Receiver, channels[0].Interface, query.Protocol, query.Status, result.Model,
                result.Level, result.Charging, "captured");
        }
        catch (Exception ex) when (ex is InvalidDataException or FormatException)
        {
            return Missing("invalid-captured-frame");
        }
    }
}
