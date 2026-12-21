using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using NAudio.CoreAudioApi;

namespace MouseDock.Services;

internal static partial class WindowsAudioRouting
{
    internal sealed record Endpoint(string Id, string Name)
    {
        internal string FriendlyName { get; init; } = Name;
        internal int FormFactor { get; init; } = -1;
        internal Guid Container { get; init; }
        internal string Adapter { get; init; } = "";
        internal bool IsOnboardSpeaker { get; init; }
        internal string ModelName => ExtractModel(FriendlyName);
    }
    internal sealed record Snapshot(Endpoint[] Devices, string DefaultId, string Error = null);
    internal const string UnpairedInputMessage = "未找到唯一配对的麦克风，已保留原输入。";
    private static readonly object SwitchGate = new();
    private static readonly PropertyKey ContainerKey = new(new Guid("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"), 2);
    private static readonly Guid SystemContainer = new("00000000-0000-0000-ffff-ffffffffffff");
    private static readonly DataFlow[] PairFlows = [DataFlow.Render, DataFlow.Capture];
    private static readonly Role[] PairRoles = [Role.Multimedia, Role.Console, Role.Communications];

    internal static Snapshot List(DataFlow flow)
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            string current = ReadDefault(enumerator, flow, Role.Multimedia);
            var endpoints = new List<Endpoint>();
            foreach (var device in enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active))
            {
                using (device)
                {
                    try
                    {
                        string name = device.FriendlyName;
                        int form = -1;
                        string adapter = "";
                        Guid container = Guid.Empty;
                        try { form = Convert.ToInt32(device.Properties[PropertyKeys.PKEY_AudioEndpoint_FormFactor]?.Value ?? -1); }
                        catch { }
                        try { adapter = device.DeviceFriendlyName?.Trim() ?? ""; }
                        catch { }
                        try { Guid.TryParse(device.Properties[ContainerKey]?.Value?.ToString(), out container); }
                        catch { }
                        endpoints.Add(new(device.ID, string.IsNullOrWhiteSpace(name) ? "未命名音频设备" : name)
                        {
                            FormFactor = form, Adapter = adapter, Container = container,
                            IsOnboardSpeaker = flow == DataFlow.Render && form == 1 &&
                                container == SystemContainer && HasOnboardAudioAdapter(device)
                        });
                    }
                    catch (COMException) { /* Endpoint disappeared between enumeration and read. */ }
                }
            }
            return new(MenuOrder(endpoints, current), current);
        }
        catch { return new([], null, "无法读取 Windows 音频设备"); }
    }

    private static bool HasOnboardAudioAdapter(MMDevice device)
    {
        try
        {
            var topology = device.DeviceTopology;
            return topology.ConnectorCount > 0 && IsOnboardAudioInterface(topology.GetConnector(0).ConnectedToDeviceId);
        }
        catch (Exception error) when (error is COMException or InvalidOperationException or NotSupportedException)
        {
            return false;
        }
    }

    internal static bool IsOnboardAudioInterface(string adapterId)
    {
        // 拓扑可能返回带前缀的接口路径。只识别已知内建音频总线，设备名相似不足以证明归属。
        const string interfacePrefix = @"\\?\";
        int start = adapterId?.IndexOf(interfacePrefix, StringComparison.Ordinal) ?? -1;
        if (start < 0) return false;
        var path = adapterId.AsSpan(start + interfacePrefix.Length);
        return path.StartsWith("HDAUDIO#", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("INTELAUDIO#", StringComparison.OrdinalIgnoreCase);
    }

    internal static Endpoint[] MenuOrder(IEnumerable<Endpoint> endpoints, string current)
    {
        return endpoints.DistinctBy(e => e.Id, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(e => IsSame(e.Id, current))
            .ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(e => e.Id, StringComparer.OrdinalIgnoreCase)
            .GroupBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)
            .SelectMany(group => group.Select((endpoint, index) => index == 0 ? endpoint :
                endpoint with { Name = $"{endpoint.Name}（{index + 1}）" }))
            .ToArray();
    }

    internal sealed record EndpointPair(Endpoint Output, Endpoint Input);

    internal sealed record AudioInventory(Snapshot Output, Snapshot Input);

    // 菜单会把默认项排到第一位。循环时要恢复稳定的顺序，否则三台以上设备只能在前两台之间切换。
    internal static AudioActionResult Cycle(DataFlow flow, Func<DataFlow, Snapshot> list = null,
        Func<DataFlow, Endpoint, AudioActionResult> apply = null)
    {
        if (flow is not (DataFlow.Render or DataFlow.Capture)) return new(false, "无效的音频设备类型。");
        lock (SwitchGate)
        {
            var snapshot = (list ?? List)(flow);
            if (snapshot.Error != null) return new(false, snapshot.Error);
            var devices = MenuOrder(snapshot.Devices.Select(d => d with { Name = d.FriendlyName }), null);
            var kind = flow == DataFlow.Capture ? "输入" : "输出";
            if (devices.Length == 0) return new(false, $"没有可用的{kind}设备。");
            int current = Array.FindIndex(devices, d => IsSame(d.Id, snapshot.DefaultId));
            if (current == 0 && devices.Length == 1) return new(false, $"只有一个可用的{kind}设备。");
            var next = devices[(current + 1) % devices.Length];
            var result = (apply ?? SwitchEndpoint)(flow, next);
            return result.Success ? new(true, $"默认{kind}已切换到 {next.Name}") : result;
        }
    }

    internal static AudioActionResult SwitchEndpoint(DataFlow flow, Endpoint endpoint)
    {
        if (endpoint == null || flow is not (DataFlow.Render or DataFlow.Capture))
            return new(false, "请选择可用的音频设备。");
        lock (SwitchGate)
            return ApplyCardPair(flow == DataFlow.Render ? new(endpoint, null) : new(null, endpoint));
    }

    internal static (AudioActionResult Result, Endpoint Selected) SwitchCardPair(bool useSpeaker, string[] headsetNames,
        AudioInventory inventory, Func<EndpointPair, AudioActionResult> apply = null)
    {
        apply ??= ApplyCardPair;
        lock (SwitchGate)
        {
            var output = inventory.Output;
            if (output.Error != null) return (new(false, output.Error), null);
            var choices = output.Devices.Where(endpoint => MatchesCardOutput(endpoint, useSpeaker, headsetNames)).ToArray();
            var target = choices.FirstOrDefault(endpoint => IsSame(endpoint.Id, output.DefaultId)) ??
                (choices.Length == 1 ? choices[0] : null);
            if (target == null)
                return (new(false, choices.Length > 1 ? "发现多个匹配的播放设备，请在 Windows 声音设置中选择。" :
                    useSpeaker ? "未识别到电脑内建扬声器。" : "未找到这副耳机的播放设备。"), null);

            var input = inventory.Input;
            var microphone = input.Error == null ? FindPairedInput(target, useSpeaker, headsetNames, input) : null;
            var result = apply(new EndpointPair(target, microphone));
            if (!result.Success) return (result, null);
            return (microphone == null ? result with { Message = UnpairedInputMessage } : result, target);
        }
    }

    internal static bool MatchesCardOutput(Endpoint endpoint, bool useSpeaker, string[] names) => useSpeaker
        ? endpoint.IsOnboardSpeaker && endpoint.FormFactor == 1 && !MatchesHeadset(endpoint, names) &&
            !HeadsetAudioPolicy.IsHeadsetOutput(endpoint.FriendlyName, endpoint.FormFactor)
        : MatchesHeadset(endpoint, names);

    private static Endpoint FindPairedInput(Endpoint output, bool useSpeaker, string[] names, Snapshot input)
    {
        bool Physical(Endpoint e) => e.Container != Guid.Empty && e.Container != SystemContainer;
        var candidates = input.Devices.Where(e => !Physical(e) || !Physical(output) || e.Container == output.Container).ToArray();
        var physical = candidates.Where(e => Physical(output) && output.Container == e.Container).ToArray();
        if (physical.Length == 1) return physical[0];
        if (physical.Length > 1) candidates = physical;
        var matched = candidates.Where(e => useSpeaker ? SameAdapter(e, output) : MatchesHeadset(e, names)).ToArray();
        return matched.Length == 1 ? matched[0] : null;
    }

    private static bool SameAdapter(Endpoint left, Endpoint right) =>
        (!string.IsNullOrWhiteSpace(left.Adapter) && IsSame(left.Adapter, right.Adapter)) ||
        (!string.IsNullOrWhiteSpace(left.ModelName) && IsSame(left.ModelName, right.ModelName));

    private static string ExtractModel(string name)
    {
        int start = name.IndexOfAny(['(', '（']);
        int end = name.Length - 1;
        return start >= 0 && end > start && name[end] is ')' or '）' ? name[(start + 1)..end].Trim() : "";
    }

    private static bool MatchesHeadset(Endpoint endpoint, string[] names)
    {
        // Windows 可能在型号前加实例序号。
        var labels = new[] { endpoint.FriendlyName, endpoint.ModelName, endpoint.Adapter }
            .Select(label => Regex.Replace(label.Trim(), @"^\d+\s*-\s*", ""));
        return labels.Any(label => names.Any(model => !string.IsNullOrWhiteSpace(model) && IsSame(label, model.Trim())));
    }

    private static AudioActionResult ApplyCardPair(EndpointPair pair)
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var output = pair.Output == null ? null : enumerator.GetDevice(pair.Output.Id);
            using var input = pair.Input == null ? null : enumerator.GetDevice(pair.Input.Id);
            if ((output != null && (output.DataFlow != DataFlow.Render || output.State != DeviceState.Active)) ||
                (input != null && (input.DataFlow != DataFlow.Capture || input.State != DeviceState.Active)))
                return new(false, "所选音频设备已断开。");

            object client = new PolicyConfigClient();
            try
            {
                var policy = (IPolicyConfig)client;
                return ApplyPairDefaults(output?.ID, input?.ID, (flow, role) => ReadDefault(enumerator, flow, role),
                    (_, role, id) => Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(id, role)));
            }
            finally { Marshal.ReleaseComObject(client); }
        }
        catch { return new(false, "无法切换音频设备，请在 Windows 声音设置中重试。"); }
    }

    internal static AudioActionResult ApplyPairDefaults(string output, string input,
        Func<DataFlow, Role, string> read, Action<DataFlow, Role, string> write)
    {
        var desired = PairFlows.Select(flow => (Flow: flow, Id: flow == DataFlow.Render ? output : input))
            .Where(change => change.Id != null)
            .SelectMany(change => PairRoles.Select(role => (Key: (change.Flow, Role: role), change.Id))).ToArray();
        if (desired.Length == 0) return new(false, "请选择可用的音频设备。");
        string message = output == null ? "已切换默认输入设备" :
            input == null ? "已切换默认播放设备" : "已切换默认播放设备和麦克风";
        return ApplyDefaultChanges(desired, key => read(key.Flow, key.Role),
            (key, id) => write(key.Flow, key.Role, id), message);
    }

    private static AudioActionResult ApplyDefaultChanges<TKey>((TKey Key, string Id)[] desired,
        Func<TKey, string> read, Action<TKey, string> write, string successMessage)
    {
        var previous = desired.ToDictionary(change => change.Key, change => read(change.Key));
        var attempted = new List<(TKey Key, string Id)>();
        try
        {
            foreach (var change in desired)
            {
                if (IsSame(previous[change.Key], change.Id)) continue;
                attempted.Add(change);
                write(change.Key, change.Id);
            }
            if (desired.All(change => IsSame(read(change.Key), change.Id))) return new(true, successMessage);
        }
        catch { /* Restore any role that was already applied before an error. */ }

        bool restored = true;
        foreach (var (key, id) in attempted.AsEnumerable().Reverse())
        {
            try
            {
                string current = read(key);
                if (IsSame(current, previous[key])) continue;
                if (!IsSame(current, id) || previous[key] == null) { restored = false; continue; }
                write(key, previous[key]);
                restored &= IsSame(read(key), previous[key]);
            }
            catch { restored = false; }
        }
        return new(false, restored ? "Windows 未确认切换，已恢复原来的默认设备。" :
            "默认设备可能只切换了一部分，请在 Windows 声音设置中确认");
    }

    private static string ReadDefault(MMDeviceEnumerator enumerator, DataFlow flow, Role role)
    {
        try
        {
            using var current = enumerator.GetDefaultAudioEndpoint(flow, role);
            return current?.ID;
        }
        catch (COMException error) when (error.HResult == unchecked((int)0x80070490)) { return null; }
    }

    internal static bool IsSame(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
    private class PolicyConfigClient { }

    // The unused slots are never invoked. Preserve the IUnknown vtable position.
    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        void GetMixFormat();
        void GetDeviceFormat();
        void ResetDeviceFormat();
        void SetDeviceFormat();
        void GetProcessingPeriod();
        void SetProcessingPeriod();
        void GetShareMode();
        void SetShareMode();
        void GetPropertyValue();
        void SetPropertyValue();
        [PreserveSig]
        int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string endpointId, Role role);
    }
}
