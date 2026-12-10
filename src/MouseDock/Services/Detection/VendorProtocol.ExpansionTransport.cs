using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using static MouseDock.Services.Detection.ExpansionFacts;

namespace MouseDock.Services.Detection;

internal static partial class VendorProtocol
{
    internal sealed class ExpansionHidLink : ReferenceBatteryProtocol.ILink, IExpansionOutputReport, IExpansionInputReport, IDisposable
    {
        private IntPtr handle, signal;
        internal readonly HidDiscovery.VendorCollectionInfo Channel;
        internal readonly ExpansionHidMetadata Metadata;
        private readonly ExpansionHidRules rules;
        private readonly BatteryReplay.Trace trace;
        internal bool Passive => rules.Passive;

        internal ExpansionHidLink(ExpansionHidRules rules, HidDiscovery.VendorCollectionInfo channel,
            BatteryReplay.Trace trace)
        {
            this.rules = rules; Channel = channel; this.trace = trace;
            handle = CreateFile(channel.Path, rules.FeatureOnly ? 0u : rules.Passive ? GENERIC_READ : GENERIC_READ | GENERIC_WRITE,
                FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
            if (handle == IntPtr.Zero || handle == new IntPtr(-1))
            { handle = IntPtr.Zero; throw new IOException("Device interface open failed"); }
            try
            {
                var a = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf<HIDD_ATTRIBUTES>() };
                var caps = Caps(handle);
                Require(HidD_GetAttributes(handle, ref a) && a.VendorID == channel.Vid && a.ProductID == channel.Pid,
                    "Opened device VID/PID changed");
                var opened = new HidDiscovery.VendorCollectionInfo
                {
                    Path = channel.Path, Vid = a.VendorID, Pid = a.ProductID,
                    Product = HidDiscovery.ReadHidProduct(handle, channel.Path),
                    UsagePage = caps.UsagePage, Usage = caps.Usage, Input = caps.InputReportByteLength,
                    Output = caps.OutputReportByteLength, Feature = caps.FeatureReportByteLength
                };
                Require(rules.Matches(opened) && Name(opened.Product) == Name(channel.Product) &&
                    opened.UsagePage == channel.UsagePage && opened.Usage == channel.Usage &&
                    opened.Input == channel.Input && opened.Output == channel.Output && opened.Feature == channel.Feature,
                    "Opened device product or collection metadata changed");
                Require(HidD_GetPreparsedData(handle, out IntPtr prep), "Device descriptor unavailable");
                try
                {
                    Metadata = new()
                    {
                        Revision = a.VersionNumber,
                        ConstantOnlyOutput = caps.OutputReportByteLength != 0 &&
                            caps.NumberOutputValueCaps == 0 && caps.NumberOutputButtonCaps == 0,
                        InputIds = ReadDescriptorReportIds(prep, 0, caps.NumberInputValueCaps, caps.NumberInputButtonCaps),
                        OutputIds = ReadDescriptorReportIds(prep, 1, caps.NumberOutputValueCaps, caps.NumberOutputButtonCaps),
                        FeatureIds = ReadDescriptorReportIds(prep, 2, caps.NumberFeatureValueCaps, caps.NumberFeatureButtonCaps),
                        InputSizes = new(), OutputSizes = new(), FeatureSizes = new()
                    };
                    Metadata.InputSizes = ExpansionReportSizes(Metadata.InputIds, caps.InputReportByteLength);
                    Metadata.OutputSizes = ExpansionReportSizes(Metadata.OutputIds, caps.OutputReportByteLength);
                    Metadata.FeatureSizes = ExpansionReportSizes(Metadata.FeatureIds, caps.FeatureReportByteLength);
                    if (rules.NumberedByteArrays)
                    {
                        AddProvenByteArraySizes(prep, 0, caps.InputReportByteLength, caps.NumberInputValueCaps,
                            caps.NumberInputButtonCaps, Metadata.InputSizes, Metadata.InputIds);
                        AddProvenByteArraySizes(prep, 1, caps.OutputReportByteLength, caps.NumberOutputValueCaps,
                            caps.NumberOutputButtonCaps, Metadata.OutputSizes, Metadata.OutputIds, rules.PaddedOutput);
                    }
                    rules.Validate(opened, Metadata);
                    trace?.Add("expansion-descriptor", true, result:
                        $"family={rules.Family};revision={Metadata.Revision:X4};input={string.Join(",", Metadata.InputIds)};" +
                        $"output={string.Join(",", Metadata.OutputIds)};feature={string.Join(",", Metadata.FeatureIds)}");
                }
                finally { HidD_FreePreparsedData(prep); }
                if (!rules.FeatureOnly)
                {
                    signal = CreateEvent(IntPtr.Zero, true, false, IntPtr.Zero);
                    Require(signal != IntPtr.Zero, "Device event creation failed");
                }
                trace?.Add("expansion-open", true);
            }
            catch { Dispose(); throw; }
        }
        internal ExpansionWire Wire(int budget = 10000) => new(this,
            rules.UnnumberedInput || Metadata.UnnumberedInput ? Channel.Input - 1 : Channel.Input,
            Channel.Output, Channel.Feature, Metadata.Revision, Metadata, trace, budget);
        public long Now => Environment.TickCount64;
        public byte[] Read(int timeoutMs)
        {
            if (rules.FeatureOnly || Channel.Input <= 0) return null;
            var b = new byte[Channel.Input];
            if (!Transfer(handle, signal, b, false, Math.Max(1, timeoutMs), out int count) || count <= 0) return null;
            if (rules.UnnumberedInput || Metadata.UnnumberedInput)
            {
                if (count != b.Length || b[0] != 0) return null;
                return b.AsSpan(1, count - 1).ToArray();
            }
            return b.AsSpan(0, count).ToArray();
        }
        public bool Write(byte[] packet, int timeoutMs) =>
            !rules.Passive && !rules.FeatureOnly && packet?.Length == Channel.Output && Channel.Output > 0 &&
            (rules.OutputAllowed?.Invoke(packet) ?? true) &&
            Transfer(handle, signal, packet, true, Math.Max(1, timeoutMs), out int count) && count == packet.Length;
        public byte[] GetInputReport(byte reportId)
        {
            if (rules.Passive || rules.FeatureOnly || Channel.Input == 0 || !Metadata.InputIds.Contains(reportId))
                return null;
            var packet = new byte[Channel.Input];
            packet[0] = reportId;
            return MouseExpansionGetInputReport(handle, packet, packet.Length) ? packet : null;
        }
        internal byte[] GetRapooCurrentInput()
        {
            Require(rules.Passive && rules.Family == "RapooVt3Max", "Current input request requires VT3 MAX read-only route");
            RapooVt3MaxProtocol.Validate(Channel, Metadata);
            var b = new byte[19]; b[0] = 7;
            bool ok = MouseExpansionGetInputReport(handle, b, b.Length);
            int error = ok ? 0 : Marshal.GetLastWin32Error();
            trace?.Add("vt3-get-input-result", ok, result: $"report=07;win32={error}");
            return ok ? b : null;
        }
        public bool SetOutputReport(byte[] packet) => !rules.Passive && !rules.FeatureOnly && packet?.Length == Channel.Output &&
            (rules.OutputAllowed?.Invoke(packet) ?? true) &&
            Channel.Output > 0 && Metadata.OutputIds.Contains(packet[0]) && HidD_SetOutputReport(handle, packet, packet.Length);
        public bool SetFeature(byte[] packet) => !rules.Passive && packet?.Length == Channel.Feature &&
            Channel.Feature > 0 && Metadata.FeatureIds.Contains(packet[0]) && HidD_SetFeature(handle, packet, packet.Length);
        public byte[] GetFeature(byte reportId, int length)
        {
            if (rules.Passive || length != Channel.Feature || length == 0 || !Metadata.FeatureIds.Contains(reportId)) return null;
            var b = new byte[length]; b[0] = reportId;
            return HidD_GetFeature(handle, b, length) ? b : null;
        }
        public void Delay(int milliseconds) => Thread.Sleep(milliseconds);
        public void Dispose()
        {
            if (signal != IntPtr.Zero) { CloseHandle(signal); signal = IntPtr.Zero; }
            if (handle != IntPtr.Zero) { CloseHandle(handle); handle = IntPtr.Zero; }
        }
    }

    private static void AddProvenByteArraySizes(IntPtr prep, int type, int nativeLength, ushort count, ushort buttons,
        Dictionary<byte, int> sizes, IReadOnlySet<byte> ids, bool padded = false)
    {
        // 多报告集合中的 Windows 缓冲区长度仅表示最大报告。只接受可从单个值能力证明长度的报告。
        if (ids.Count <= 1 || count is 0 or > 128 || buttons != 0) return;
        ushort actual = count;
        var caps = new byte[count * HidpValueCapsStride];
        if (HidP_GetValueCaps(type, caps, ref actual, prep) != 0x110000 || actual is 0 || actual > count) return;
        foreach (var (id, length) in NumberedByteArraySizes(caps, actual, nativeLength, padded))
            if (ids.Contains(id)) sizes[id] = length;
    }

    internal static Dictionary<byte, int> NumberedByteArraySizes(byte[] caps, int count, int nativeLength, bool padded = false)
    {
        var sizes = new Dictionary<byte, int>();
        if (caps == null || count <= 0 || count > caps.Length / HidpValueCapsStride) return sizes;
        var duplicate = new HashSet<byte>();
        for (int i = 0; i < count; i++)
        {
            int at = i * HidpValueCapsStride;
            byte id = caps[at + HidpValueCapsReportIdOffset];
            if (!duplicate.Add(id)) { sizes.Remove(id); continue; }
            int size = 1 + (caps[at + 20] | caps[at + 21] << 8);
            if (id != 0 && caps[at + 3] == 0 && (caps[at + 4] & 7) == 2 && caps[at + 12] == 0 &&
                caps[at + 18] == 8 && caps[at + 19] == 0 && size > 1 && (size == nativeLength || padded && size < nativeLength))
                sizes[id] = size;
        }
        return sizes;
    }

    private static Dictionary<byte, int> ExpansionReportSizes(HashSet<byte> ids, int nativeLength)
    {
        var result = new Dictionary<byte, int>();
        if (ids.Count == 1 && nativeLength > 0)
        { byte id = ids.Single(); result[id] = nativeLength - (id == 0 ? 1 : 0); }
        return result;
    }
}
