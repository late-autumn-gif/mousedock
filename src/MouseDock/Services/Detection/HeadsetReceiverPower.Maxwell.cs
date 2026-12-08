using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using static MouseDock.Services.Detection.ExpansionFacts;
using Reading = MouseDock.Services.Detection.ReferenceBatteryProtocol.Reading;

namespace MouseDock.Services.Detection;

internal static partial class HeadsetReceiverPower
{
    private static Reading ReadMaxwell(ExpansionWire wire, Profile profile, byte[] request, BatteryReplay.Trace trace)
    {
        var input = wire.Link as IExpansionInputReport;
        Require(input != null, "Maxwell current input report unavailable");

        ReadOnlySpan<byte> ReadFragment()
        {
            wire.CheckTime();
            var report = input.GetInputReport(0x07);
            wire.CheckTime();
            if (report is not [0x07, <= 59, _, ..] || report.Length != 62) return [];
            // 长度以外可能保留前一次传输的旧字节，不能送入消息解析或诊断。
            return report.AsSpan(3, report[1]);
        }

        bool drained = false;
        for (int i = 0; i < 8; i++)
        {
            if (!ReadFragment().IsEmpty) continue;
            drained = true;
            break;
        }
        Require(drained, "Maxwell input mailbox did not drain");

        wire.Send(request);
        trace?.Add(RequestStage, true, raw: request, keep: true);
        var buffer = new List<byte>(128);
        byte[] ack = null;
        long deadline = wire.Link.Now + 1250;
        for (int poll = 0; poll < 25 && wire.Link.Now < deadline; poll++)
        {
            wire.Link.Delay(50);
            var fragment = ReadFragment();
            if (fragment.IsEmpty) continue;
            foreach (byte value in fragment) buffer.Add(value);
            // 一个报告可含多条消息，一条消息也可跨报告。只重组本轮查询后的完整消息。
            int consumed = 0;
            var data = CollectionsMarshal.AsSpan(buffer);
            while (consumed + 4 <= data.Length)
            {
                if (data[consumed] != 0x05)
                {
                    consumed++;
                    continue;
                }
                int length = 4 + data[consumed + 2] + (data[consumed + 3] << 8);
                if (length > 1024) return Reading.Failed("Invalid Maxwell message length");
                if (length > data.Length - consumed) break;
                var message = data.Slice(consumed, length);
                if (message is [0x05, 0x5B, 0x03, 0, 0xD6, 0x0C, _])
                {
                    if (message[6] != 0) return Offline("Maxwell headset refused the battery query");
                    ack = message.ToArray();
                }
                if (ack != null && message is [0x05, 0x5D, 0x05, 0, 0xD6, 0x0C, _, _, _])
                {
                    byte[] sample = [.. ack, .. message];
                    var reading = Decode(profile, sample);
                    if (reading == null) return Reading.Failed("Invalid Maxwell power response");
                    trace?.Add(ResponseStage, true, raw: sample, keep: true);
                    return reading;
                }
                consumed += length;
            }
            if (consumed > 0) buffer.RemoveRange(0, consumed);
        }
        return Reading.Failed("No fresh Maxwell battery response");
    }
}
