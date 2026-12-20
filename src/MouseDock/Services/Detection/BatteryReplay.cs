using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MouseDock.Services.Detection;

internal static partial class BatteryReplay
{
    private static readonly string Get10RequestHex = "0010" + new string('0', 62);
    internal const string EntryName = "battery-replay.json";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    [ThreadStatic] internal static Scan Current;

    internal sealed record Collection(string Receiver, int Interface, ushort Vid, ushort Pid, string Product,
        ushort Page, ushort Usage, int Input, int Output, int Feature, bool Excluded, bool Mi02, int OmniReport = 0, string InterfaceLabel = null, ushort? UsbRevision = null,
        int? OpenError = null, string Exclusion = null, string Status = null,
        string ReportIds = null, string Route = null, string QueryPolicy = null);
    internal sealed record Sample(string Stage, bool Ok, byte Sequence = 0, int Length = 0, string Hex = null, DateTimeOffset? At = null, string Result = null, int? NativeError = null);
    internal sealed record Query(string Receiver, int? Interface, string Protocol, string Status, string Model,
        int? ObservedPercent, Sample[] Samples, string FailureStage = null);
    internal sealed record Observation(string Receiver, string Model, string Transport, int? Percent, bool Stale, bool Connected = true, bool? Charging = null, bool? Full = null,
        string Reader = null, bool ReceiverPresent = false, bool PeripheralConfirmed = false, string Product = null,
        string Name = null, string Source = null, string BatteryBand = null, bool IsBatteryEstimated = false);
    internal sealed record DpiObservation(string Receiver, string Model, int? Current, int[] Slots,
        int? Active, string Protocol, bool? Writable, string Status, string Diagnostic,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        int? CurrentY = null);
    internal sealed record Capture(int Schema, string AppVersion, Guid BuildId, string WindowsVersion, string ScanError,
        DateTimeOffset StartedAt, DateTimeOffset FinishedAt,
        Collection[] Collections, Query[] Queries, Observation[] Observations,
        DpiObservation[] DpiObservations = null);
    internal sealed record Result(string Receiver, int? Interface, string Protocol, string Status, string Model,
        int? Percent, bool? Charging, string ValueKind, string BatteryBand = null,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        int? Millivolts = null,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        bool? ZowieChargeMode = null,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        bool? ZowieReceivedPackets = null);

    internal sealed class Trace
    {
        private readonly List<Sample> samples = new();

        internal void Add(string stage, bool ok, byte sequence = 0, byte[] raw = null, bool keep = false, string result = null, int? nativeError = null)
        {
            lock (samples)
            {
                if (samples.Count >= 64) return;
                samples.Add(new(stage, ok, sequence, raw?.Length ?? 0, keep && raw != null ? Convert.ToHexString(raw) : null, DateTimeOffset.UtcNow, result, nativeError));
            }
        }

        internal Sample[] Snapshot() { lock (samples) return samples.ToArray(); }
        internal void Append(IEnumerable<Sample> captured)
        {
            lock (samples) foreach (var sample in captured)
                if (samples.Count < 64) samples.Add(sample);
        }
    }

    internal sealed class Scan
    {
        private readonly DateTimeOffset started = DateTimeOffset.UtcNow;
        private readonly Dictionary<string, string> receivers;
        internal bool? SafeMode { get; }
        internal IReadOnlySet<string> SelectedIds { get; }

        internal Scan(Dictionary<string, string> aliases = null, bool? safeMode = null, IEnumerable<string> selectedIds = null)
        {
            receivers = aliases ?? new(StringComparer.OrdinalIgnoreCase);
            SafeMode = safeMode;
            SelectedIds = selectedIds?.ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        private readonly Dictionary<string, int> interfaces = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<Collection> collections = new();
        private readonly List<Query> queries = new();
        internal Trace Active;
        internal string ScanError;
        internal List<DetectedDevice> Detected = new();

        private string Receiver(string instance) => Alias(receivers, instance);
        internal void BindPeripheral(string peripheral, string receiver) => receivers[peripheral] = Receiver(receiver);

        internal void AddCollection(string instance, string path, ushort vid, ushort pid, string product,
            ushort page, ushort usage, int input, int output, int feature, bool excluded, ushort? usbRevision = null, string exclusion = null,
            int? openError = null, string status = "capabilities-read", string reportIds = null, string route = null, string queryPolicy = null)
        {
            HidInventory.ParsePath(path, out _, out _, out string interfaceLabel);
            int number = collections.Count + 1;
            interfaces[path] = number;
            // 这款接收器可能把序列号放在 HID 产品字符串里。
            string displayProduct = MsiWirelessMouseProtocol.Gm31.MatchesDevice(vid, pid) ? MsiWirelessMouseProtocol.Gm31ReceiverLabel : SafeLabel(product);
            collections.Add(new(Receiver(instance), number, vid, pid, displayProduct, page, usage, input, output, feature, excluded, path.Contains("&mi_02", StringComparison.OrdinalIgnoreCase),
                VendorProtocol.IsRogOmni(vid, pid)
                    ? VendorProtocol.IsRogOmniChannel(path, product, page, usage, input, output, feature, 1) ? 1 :
                        VendorProtocol.IsRogOmniChannel(path, product, page, usage, input, output, feature, 2) ? 2 :
                            VendorProtocol.IsRogOmniChannel(path, product, page, usage, input, output, feature, 3) ? 3 : 0
                    : 0, interfaceLabel, usbRevision, openError, exclusion, status, reportIds, route, queryPolicy));
        }

        internal void AddQuery(string instance, string path, string protocol, string status, string model,
            int level = -1, Trace trace = null) =>
            queries.Add(new(Receiver(instance), path != null && interfaces.TryGetValue(path, out int number) ? number : null,
                protocol, status, SafeLabel(model), level >= 0 ? level : null, trace?.Snapshot() ?? Array.Empty<Sample>(), FailureStage(status, trace)));

        private static string FailureStage(string status, Trace trace)
        {
            if (status is "Online" or "Charging" or "Full") return "completed";
            if (status?.Contains("safe", StringComparison.OrdinalIgnoreCase) == true) return "policy-skipped";
            if (status?.Contains("recognition", StringComparison.OrdinalIgnoreCase) == true) return "recognition-disabled";
            if (status?.Contains("collection", StringComparison.OrdinalIgnoreCase) == true) return "interface-selection";
            if (trace?.Snapshot().Any(sample => sample.Stage.Contains("deadline", StringComparison.OrdinalIgnoreCase)) == true) return "timeout";
            if (trace?.Snapshot().Any(sample => sample.Stage.Contains("response", StringComparison.OrdinalIgnoreCase) && !sample.Ok) == true) return "response-invalid";
            return string.IsNullOrWhiteSpace(status) ? "unknown" : "reader-failed";
        }

        internal Capture Finish(IEnumerable<string> selectedIds)
        {
            var selected = selectedIds?.Where(receivers.ContainsKey).Select(id => receivers[id]).ToHashSet();
            var includedCollections = collections.Where(c => selected == null || selected.Contains(c.Receiver)).ToArray();
            bool HasConfirmedNotCharging(string receiver) => queries.Any(query =>
                query.Receiver == receiver && query.ObservedPercent.HasValue && (query.Protocol switch
                {
                    "ExtraKeyboard:AulaHub" when query.Model == KeyboardExpansionAulaHub.Win60Model =>
                        Replay(query, includedCollections).Charging == false,
                    ZowieProtocol.Reader or "MchoseModern" or "ExtraHeadset:AlienwareAw920H" or "ExtraHeadset:FifineHt6" or
                        "ExtraHeadset:" + HeadsetExpansionSteelSeries.Family or
                        HyperXPulsefireSagaProProtocol.Reader or IoAuroraProtocol.ReceiverReader or IoAuroraProtocol.WiredReader or
                        ValkyrieMouseProtocol.Reader or ValkyrieGet10Protocol.ReplayReader or ArbiterAkitsuProtocol.Reader =>
                        Replay(query, includedCollections).Charging == false,
                    "Sc580Receiver" or "Neon75Feature" or "Zg4" or "ExtraKeyboard:MchoseBy" or KeyboardExpansionK87By.Reader or
                        KeyboardExpansionNotifications.RapooV700Reader or CompxPairedMouseProtocol.AtkReader or MsiWirelessMouseProtocol.Gm31Reader or
                        "ExtraMouse:vxe-r1se-plus" or SprimePm1Battery.Reader or "ExtraMouse:RapooVt3Max" or "ExtraMouse:mchose-g3a" or "ExtraMouse:rapoo-vt7" or
                        ScyroxLegacyProtocol.Reader or VendorProtocol.A7UltraRoute or VendorProtocol.MonsGeekRoute or
                        LogitechAstroA50Protocol.Gen5Reader or LogitechAstroA50Protocol.XReader => true,
                    _ => (AdditionalPeripheralPower.IsReader(query.Protocol) ||
                        HeadsetReceiverPower.FindReader(query.Protocol) != null ||
                        query.Protocol?.StartsWith("ExtraHeadset:", StringComparison.Ordinal) == true &&
                        HeadsetExpansionHyperX.IsFamily(query.Protocol["ExtraHeadset:".Length..])) &&
                        Replay(query, includedCollections).Charging == false
                }));
            return new(1, typeof(BatteryReplay).Assembly.GetName().Version.ToString(),
                typeof(BatteryReplay).Module.ModuleVersionId, Environment.OSVersion.Version.ToString(), ScanError,
                started, DateTimeOffset.UtcNow,
                includedCollections,
                queries.Where(q => selected == null || selected.Contains(q.Receiver)).ToArray(),
                Detected.Where(device => receivers.TryGetValue(device.Id, out string label) &&
                        (selected == null || selected.Contains(label)))
                    .Select(device => new Observation(receivers[device.Id], SafeLabel(device.ConfirmedModel), device.Transport,
                        device.Level is >= 0 and <= 100 ? device.Level : null, device.IsStale,
                        device.Connected, device.IsStale || (!device.Charging && !HasConfirmedNotCharging(receivers[device.Id]))
                            ? null : device.Charging, device.ChargeFull && !device.IsStale ? true : null,
                        device.HandledBy.ToString(), device.ReceiverDiscovered, device.PeripheralConfirmed, SafeLabel(device.RawName),
                        SafeLabel(device.Name), device.Level >= 0 ? (device.IsStale ? "cached" : device.IsBatteryEstimated ? "estimated" : "reader") :
                            device.CachedCentivolts.HasValue ? "receiver-cached-voltage" :
                            device is { IsStale: false, Millivolts: > 3000 and <= 4500, Transport: "USB", HandledBy: HandledBy.ExtraMouse } &&
                            device.Detail?.StartsWith("04A5:", StringComparison.OrdinalIgnoreCase) == true ? "usb-voltage" :
                            !string.IsNullOrEmpty(device.BatteryBand) ? "system-relative" : "unknown", device.BatteryBand, device.IsBatteryEstimated)).ToArray(),
                Detected.Where(device => receivers.TryGetValue(device.Id, out string label) &&
                        (selected == null || selected.Contains(label)))
                    .Select(device => DescribeDpi(receivers[device.Id], device)).ToArray());
        }

        private static DpiObservation DescribeDpi(string receiver, DetectedDevice device)
        {
            var state = device.DpiSettings;
            bool hasCurrent = device.Dpi is >= 50 and <= 50000;
            if (state == null && !hasCurrent)
                return new(receiver, SafeLabel(device.ConfirmedModel), null, Array.Empty<int>(), null,
                    null, null, "unavailable", SafeLabel(device.DpiText));

            if (hasCurrent && device.HandledBy == HandledBy.ExtraMouse &&
                device.Detail?.StartsWith("04A5:", StringComparison.OrdinalIgnoreCase) == true)
                return new(receiver, SafeLabel(device.ConfirmedModel), device.Dpi, [], null,
                    "Zowie", false, "captured", "只读当前 DPI",
                    state is { Protocol: MouseDpiProtocol.Zowie, SeparateAxes: true } ? state.CurrentY : null);
            return new(receiver, SafeLabel(device.ConfirmedModel), hasCurrent ? device.Dpi : null,
                state?.Values?.ToArray() ?? device.DpiSlots ?? Array.Empty<int>(), state?.Index,
                state?.Protocol.ToString(), state?.Writable, "captured", SafeLabel(device.DpiText));
        }
    }

    internal static string Alias(Dictionary<string, string> aliases, string instance)
    {
        if (!aliases.TryGetValue(instance, out string label))
        {
            // 显示快照先于 HID 查询生成，两处必须为同一配对接收器分配同一个报告编号。
            label = CompxPairedMouseProtocol.TryIdentifyChild(instance, out string receiver, out _)
                ? Alias(aliases, receiver) : "receiver-" + (aliases.Count + 1);
            aliases[instance] = label;
        }
        return label;
    }

    internal static string SafeLabel(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return value;
        string label = Regex.Replace(value, @"(?i)(?:[0-9a-f]{2}[:-]){5}[0-9a-f]{2}|\b[0-9a-f]{12,}\b", "[ID]");
        return label.Contains('\\') || label.Contains('/') ? "[名称已隐藏]" : label;
    }

    internal static string Serialize(Capture capture) => JsonSerializer.Serialize(capture, Json);

    internal static string ReplayFile(string path)
    {
        if (string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase))
        {
            using var file = File.OpenRead(path);
            return ReplayStream(file, file.Length);
        }

        using var zip = ZipFile.OpenRead(path);
        var first = zip.GetEntry(EntryName) ?? throw new InvalidDataException("报告缺少 " + EntryName);
        var additional = new[] { zip.GetEntry("samples/02.json"), zip.GetEntry("samples/03.json") }
            .Where(entry => entry != null).ToArray();
        string ReplayEntry(ZipArchiveEntry entry)
        {
            using var stream = entry.Open();
            return ReplayStream(stream, entry.Length);
        }
        if (additional.Length == 0) return ReplayEntry(first);
        var rounds = new List<JsonElement>();
        foreach (var entry in new[] { first }.Concat(additional))
        {
            using var json = JsonDocument.Parse(ReplayEntry(entry));
            rounds.Add(json.RootElement.Clone());
        }
        return JsonSerializer.Serialize(new { Rounds = rounds }, Json);
    }

    private static string ReplayStream(Stream stream, long length)
    {
        if (length > 4 * 1024 * 1024) throw new InvalidDataException("重放数据超出大小限制");
        var capture = JsonSerializer.Deserialize<Capture>(stream);
        if (capture?.Schema != 1 || capture.Queries == null || capture.Collections == null)
            throw new InvalidDataException("不支持的重放格式");
        return JsonSerializer.Serialize(new
        {
            capture.AppVersion, capture.BuildId, capture.WindowsVersion, capture.ScanError, capture.StartedAt, capture.FinishedAt,
            Note = "离线重放只验证采集时的应答。无有效样本时保持未知。",
            capture.Collections, capture.Observations, capture.DpiObservations,
            Results = capture.Queries.Select(query => Replay(query, capture.Collections)).ToArray()
        }, Json);
    }

    private static bool MatchesChannel(string protocol, Collection channel, Collection[] collections)
    {
        if (protocol == M137FeatureProtocol.Reader)
            return IsM137FeatureChannel(channel) && collections.Count(c => c.Receiver == channel.Receiver &&
                !c.Excluded && M137FeatureProtocol.MatchesChannel(c.Vid, c.Pid, c.Page, c.Usage,
                    c.Input, c.Output, c.Feature)) == 1;
        if (protocol is VendorProtocol.A7UltraRoute or VendorProtocol.MonsGeekRoute or VendorProtocol.MonsGeekStatusRoute)
            return VendorProtocol.MatchesReportedReceiverChannel(protocol, channel.Vid, channel.Pid, channel.Product,
                channel.InterfaceLabel, channel.Page, channel.Usage, channel.Input, channel.Output, channel.Feature);
        if (protocol == RazerBlackSharkProtocol.Protocol)
            return RazerBlackSharkProtocol.MatchesChannel(channel.Vid, channel.Pid, channel.Page, channel.Usage,
                channel.Input, channel.Output, channel.Feature) &&
                channel.ReportIds == "IN[02] OUT[02] FEATURE[02]" &&
                collections.Count(c => c.Receiver == channel.Receiver && !c.Excluded &&
                    RazerBlackSharkProtocol.MatchesChannel(c.Vid, c.Pid, c.Page, c.Usage,
                        c.Input, c.Output, c.Feature)) == 1;
        if (protocol == "Zg4")
            return VendorProtocol.IsZg4Channel(channel.Vid, channel.Pid, channel.Product,
                channel.Page, channel.Input, channel.Output);
        if (protocol == "Neon75Feature")
            return VendorProtocol.IsNeon75StatusChannel(channel.Vid, channel.Pid, channel.Page, channel.Usage, channel.Feature);
        if (protocol == "RogScopeRxOmni")
            return VendorProtocol.IsRogOmni(channel.Vid, channel.Pid) && channel.OmniReport == 2 &&
                VendorProtocol.IsRogOmniReport(channel.Page, channel.Usage, channel.Input, channel.Output, 2) &&
                collections.Count(c => c.Receiver == channel.Receiver && !c.Excluded && c.OmniReport == 1 &&
                    VendorProtocol.IsRogOmni(c.Vid, c.Pid) &&
                    VendorProtocol.IsRogOmniReport(c.Page, c.Usage, c.Input, c.Output, 1)) == 1;
        if (protocol == RogOmniMouseProtocol.Protocol)
            return VendorProtocol.IsRogOmni(channel.Vid, channel.Pid) && channel.OmniReport == 3 &&
                channel.Feature == 0 && channel.Mi02 && channel.Product == "ROG OMNI RECEIVER" &&
                VendorProtocol.IsRogOmniReport(channel.Page, channel.Usage, channel.Input, channel.Output, 3) &&
                collections.Count(c => c.Receiver == channel.Receiver && !c.Excluded && c.OmniReport == 1 &&
                    VendorProtocol.IsRogOmni(c.Vid, c.Pid) &&
                    VendorProtocol.IsRogOmniReport(c.Page, c.Usage, c.Input, c.Output, 1)) == 1;

        if (protocol is "Sc580Receiver" or "Sc630Pro")
        {
            string instanceProduct = collections.FirstOrDefault(c => c.Receiver == channel.Receiver &&
                !c.Excluded && c.Vid == channel.Vid && c.Pid == channel.Pid && VendorProtocol.IsAulaSc630(c.Product))?.Product;
            var route = AulaBatteryProtocol.Match(channel.Vid, channel.Pid,
                AulaBatteryProtocol.CollectionProduct(channel.Product, instanceProduct),
                channel.Page, channel.Usage, channel.Input, channel.Output, channel.Feature);
            return route?.ToString() == protocol;
        }
        return protocol is "InphicIn9" or "InphicIn9Pro" or "SharedReceiverGet10" &&
            (protocol != ValkyrieGet10Protocol.ReplayReader || ValkyrieGet10Protocol.IsPort(channel.Vid, channel.Pid)) &&
            VendorProtocol.IsInphicSplitReceiver(channel.Vid, channel.Pid) == (protocol == "InphicIn9Pro") &&
            VendorProtocol.IsScopedInphicChannel(channel.Vid, channel.Pid, channel.Product,
                channel.Mi02 ? "&mi_02" : "", channel.Page, channel.Usage, channel.Input, channel.Output);
    }

    private static Result ReplayRogScope(Query query)
    {
        byte[] paired = null;
        int? percent = null;
        bool? charging = null;
        bool afterSeen = false;
        bool unchanged = false;
        foreach (var sample in query.Samples ?? Array.Empty<Sample>())
        {
            if (sample.Stage == "omni-paired-after") afterSeen = true;
            if (!sample.Ok || sample.Hex?.Length != 128 || sample.Length != 64) continue;
            byte[] raw;
            try { raw = Convert.FromHexString(sample.Hex); }
            catch (FormatException) { continue; }
            if (sample.Stage == "omni-paired" &&
                (VendorProtocol.RogOmniHasScopeRx(raw) || RogOmniMouseProtocol.IsPaired(raw))) paired = raw;
            if (paired != null && VendorProtocol.RogOmniHasScopeRx(paired) && sample.Stage == "omni-battery" &&
                VendorProtocol.TryReadRogOmniKeyboardPower(paired, raw, out int level, out bool? charge))
            {
                percent = level;
                charging = charge;
            }
            if (percent != null && sample.Stage == "omni-paired-after")
                unchanged = VendorProtocol.RogOmniPairingUnchanged(paired, raw);
        }

        // Reports from older builds lacked the second pairing response.
        bool verified = percent != null && (query.Status is "Online" or "Charging") && (!afterSeen || unchanged);
        return new(query.Receiver, query.Interface, query.Protocol, query.Status,
            paired != null && (!afterSeen || unchanged) ? VendorProtocol.RogPairedModel(paired, out _) ??
                (RogOmniMouseProtocol.IsPaired(paired) ? RogOmniMouseProtocol.Model : null) : null,
            verified ? percent : null, verified ? charging : null,
            verified ? (unchanged ? "captured" : "captured-without-pairing-recheck") : "unavailable");
    }

    private static Result ReplayRogMouse(Query query)
    {
        int position = 0;
        byte[] Next(string stage)
        {
            var samples = query.Samples ?? Array.Empty<Sample>();
            if (position >= samples.Length) return null;
            var sample = samples[position++];
            if (sample.Stage != stage || !sample.Ok || sample.Length != 64 || sample.Hex?.Length != 128) return null;
            try { return Convert.FromHexString(sample.Hex); }
            catch (FormatException) { return null; }
        }
        var paired = Next("omni-paired");
        var reading = RogOmniMouseProtocol.Read(paired, (report, subcommand, _) =>
            Next(report == 1 ? "omni-paired-after" : subcommand == 0 ? "omni-mouse-present" : "omni-mouse-battery"));
        bool verified = reading.Level >= 0 && query.Status is "Online" or "Charging";
        return new(query.Receiver, query.Interface, query.Protocol, query.Status, reading.Model,
            verified ? reading.Level : null, verified ? reading.Charging : null, verified ? "captured" : "unavailable");
    }

    internal static Result Replay(Query query, Collection[] collections)
    {
        if (query.Protocol == "ExtraKeyboard:AulaHub" && query.Model == KeyboardExpansionAulaHub.Win60Model)
        {
            var ports = collections.Where(c => c.Receiver == query.Receiver && !c.Excluded &&
                KeyboardExpansionAulaHub.IsWin60(c.Vid, c.Pid, c.Product) && c.InterfaceLabel == "MI_02" &&
                c.Mi02 && c.Page == 0xFF80 && c.Usage == 1 && c.Input == 33 && c.Output == 33 && c.Feature == 0).ToArray();
            var values = (query.Samples ?? []).Where(s => s.Stage == "win60-power").ToArray();
            // 仅核对已脱敏的两字节摘要，不能据此宣称回放过原始设备身份。
            if (ports.Length == 1 && (query.Interface == null || query.Interface == ports[0].Interface) &&
                values is [{ Ok: true, Length: 2, Hex: { Length: 4 } hex }] &&
                ushort.TryParse(hex, System.Globalization.NumberStyles.AllowHexSpecifier, null, out var pair) &&
                (pair >> 8) <= 100 && query.ObservedPercent == (pair >> 8) &&
                (pair & 255, query.Status) is (0, "Online") or (1, "Charging"))
                return new(query.Receiver, ports[0].Interface, query.Protocol, query.Status, query.Model,
                    query.ObservedPercent, (pair & 255) == 1, "validated-summary");
            return new(query.Receiver, null, query.Protocol, query.Status, query.Model, null, null, "unavailable");
        }
        if (query.Protocol == ZowieProtocol.Reader) return ReplayZowie(query, collections);
        if (query.Protocol == "MchoseModern") return ReplayModernMouse(query, collections);
        if (query.Protocol == "WindowsGameController") return ReplaySystemController(query);
        if (query.Protocol == "XInputBatteryDiagnostics") return ReplayXInputBattery(query);
        if (query.Protocol == KeyboardExpansionK87By.Reader) return ReplayK87By(query, collections);
        if (query.Protocol == KeyboardExpansionNotifications.RapooV700Reader) return ReplayRapooV700(query, collections);
        if (query.Protocol == ValkyrieRongyuanProtocol.Reader) return ReplayValkyrieRongyuan(query, collections);
        if (query.Protocol == ValkyrieMouseProtocol.Reader) return ReplayValkyrieMouse(query, collections);
        if (query.Protocol == ArbiterAkitsuProtocol.Reader) return ReplayArbiterAkitsu(query, collections);
        if (AdditionalPeripheralPower.IsReader(query.Protocol)) return ReplayAdditionalPeripheralPower(query, collections);
        if (query.Protocol == "ExtraHeadset:" + HeadsetExpansionSteelSeries.Family)
            return ReplayArctisStatus(query, collections);
        if (query.Protocol == RapooVt3SeProtocol.Reader) return ReplayRapooVt3Se(query, collections);
        if (RapooMouseStatusProtocol.FindReader(query.Protocol) is { } rapoo) return ReplayRapooMouseStatus(query, collections, rapoo);
        if (query.Protocol == SonyInzoneH9IiProtocol.Reader) return ReplaySonyInzoneH9Ii(query, collections);
        if (LogitechAstroA50Protocol.FindReader(query.Protocol) is { } astro) return ReplayLogitechAstroA50(query, collections, astro);
        if (query.Protocol == FnaticBoltProtocol.Reader) return ReplayFnaticBolt(query, collections);
        if (MsiWirelessMouseProtocol.FindReader(query.Protocol) is { } msi) return ReplayMsiWirelessMouse(query, collections, msi);
        if (query.Protocol == BeitongKp70Protocol.Reader) return ReplayBeitongKp70(query, collections);
        if (query.Protocol == HyperXPulsefireSagaProProtocol.Reader) return ReplayHyperXPulsefireSagaPro(query, collections);
        if (query.Protocol == "ExtraHeadset:BarracudaPa" && query.Model == Barracuda24Model)
            return ReplayBarracuda24(query, collections);
        if (HeadsetReceiverPower.FindReader(query.Protocol) is { } headset)
            return ReplayHeadsetReceiverPower(query, collections, headset);
        const string headsetPrefix = "ExtraHeadset:";
        if (query.Protocol?.StartsWith(headsetPrefix, StringComparison.Ordinal) == true &&
            HeadsetExpansionHyperX.IsFamily(query.Protocol[headsetPrefix.Length..]))
            return ReplayHyperXHeadset(query, collections, query.Protocol[headsetPrefix.Length..]);
        if (query.Protocol is IoAuroraProtocol.ReceiverReader or IoAuroraProtocol.WiredReader)
            return ReplayIoAurora(query, collections);
        if (CompxPairedMouseProtocol.FindReader(query.Protocol) is { } paired) return ReplayCompxPairedMouse(query, collections, paired);
        if (query.Protocol == ScyroxLegacyProtocol.Reader) return ReplayScyroxLegacy(query,collections);
        if (query.Protocol is "ExtraMouse:mchose-g3a" or "ExtraMouse:rapoo-vt7")
            return ReplayG3AVt7(query, collections);
        if (query.Protocol is "ExtraMouse:RapooVt3Max" or "ExtraHeadset:V9Pro" or "ExtraKeyboard:MchoseBy")
            return ReplayReportedTrio(query, collections);
        var channel = collections.FirstOrDefault(c => c.Interface == query.Interface &&
            c.Receiver == query.Receiver && !c.Excluded);
        if (query.Protocol == VendorProtocol.Zg4Protocol)
        {
            bool matches = query.Interface == null ||
                (channel is { Vid: 0x3654, Pid: 0x5055 } && VendorMap.IsZhuAudioZg4(channel.Product));
            return new(query.Receiver, query.Interface, query.Protocol,
                matches ? query.Status : "collection-mismatch", null, null, null, "unavailable");
        }
        if (channel == null || !MatchesChannel(query.Protocol, channel, collections))
            return new(query.Receiver, query.Interface, query.Protocol,
                query.Interface == null ? query.Status : "collection-mismatch", query.Model, null, null, "unavailable");
        if (query.Protocol == M137FeatureProtocol.Reader) return ReplayM137Feature(query);
        if (query.Protocol is VendorProtocol.A7UltraRoute or VendorProtocol.MonsGeekRoute)
            return ReplayReportedReceiver(query);
        if (query.Protocol == VendorProtocol.MonsGeekStatusRoute)
            return ReplayMonsGeekStatus(query);
        if (query.Protocol == "RogScopeRxOmni") return ReplayRogScope(query);
        if (query.Protocol == RogOmniMouseProtocol.Protocol) return ReplayRogMouse(query);
        if (query.Protocol == RazerBlackSharkProtocol.Protocol) return ReplayRazerBlackShark(query, channel.Pid);
        if (query.Protocol == "Zg4") return ReplayZg4(query, collections);
        if (query.Protocol == "Neon75Feature")
        {
            var replies = new VendorProtocol.Neon75Replies();
            var samples = query.Samples ?? Array.Empty<Sample>();
            string request = Convert.ToHexString(VendorProtocol.BuildNeon75StatusRequest());
            int level = -1;
            bool charging = false, neonVerified = false;
            for (int i = 0; i < samples.Length; i++)
            {
                if (samples[i] is not { Stage: "set-feature", Ok: true, Length: 65 } sent ||
                    sent.Hex != request || i + 1 >= samples.Length ||
                    samples[i + 1] is not { Stage: "get-feature", Ok: true, Length: 65, Hex.Length: 130 } reply)
                {
                    replies.Interrupted();
                    continue;
                }
                i++;
                try
                {
                    if (VendorProtocol.TryParseNeon75Status(Convert.FromHexString(reply.Hex), out level, out charging))
                    {
                        if (!replies.Confirm(level, charging)) continue;
                        neonVerified = i == samples.Length - 1 && query.ObservedPercent == level &&
                            query.Status == (charging ? "Charging" : "Online");
                        break;
                    }
                }
                catch (FormatException) { }
                replies.Interrupted();
            }
            return new(query.Receiver, query.Interface, query.Protocol, query.Status, query.Model,
                neonVerified ? level : null, neonVerified ? charging : null, neonVerified ? "captured" : "unavailable");
        }

        ReferenceBatteryProtocol.Reading last = null;
        int count = 0;
        bool mismatch = false;
        bool requestPending = query.Protocol == "InphicIn9Pro";
        byte sequence = 0;
        foreach (var sample in query.Samples ?? Array.Empty<Sample>())
        {
            if (sample.Stage is "write-identify" or "write-identity" or "set-feature")
            {
                requestPending = sample.Ok && (query.Protocol != "SharedReceiverGet10" ||
                    (sample.Stage == "write-identity" && sample.Length == 33 && sample.Hex == Get10RequestHex)) &&
                    (query.Protocol != "Sc580Receiver" ||
                    sample.Hex == Convert.ToHexString(AulaBatteryProtocol.IdentifyRequest()));
                sequence = sample.Sequence;
                continue;
            }
            if (!requestPending || !sample.Ok || sample.Hex == null || sample.Hex.Length > 82 || (sample.Hex.Length & 1) != 0)
                continue;
            byte[] bytes;
            try { bytes = Convert.FromHexString(sample.Hex); }
            catch (FormatException) { continue; }
            if (bytes.Length != sample.Length) continue;
            ReferenceBatteryProtocol.Reading reading;
            if (query.Protocol == "Sc580Receiver" && sample.Stage == "input" &&
                AulaBatteryProtocol.TryDecodeIdentify(bytes, out reading))
            {
                if (reading.Status == ReferenceBatteryProtocol.State.Sleep)
                { count = 0; last = null; continue; }
            }
            else if (query.Protocol == "Sc630Pro" && sample.Stage == "get-feature" && sequence != 0 && sample.Sequence == sequence &&
                VendorProtocol.TryParseAulaSc630Battery(bytes, sample.Sequence, out int level, out bool charging))
                reading = new(level, charging, true, charging ? ReferenceBatteryProtocol.State.Charging :
                    ReferenceBatteryProtocol.State.Online, "", "AULA SC630 Pro");
            else if (query.Protocol is "InphicIn9" or "InphicIn9Pro" or "SharedReceiverGet10" && sample.Stage == "input" &&
                VendorProtocol.TryScopedInphicFrame(bytes, query.Protocol == "InphicIn9Pro", out reading, channel.Vid, channel.Pid)) { }
            else continue;

            if (last != null && last.Identity != reading.Identity) { mismatch = true; break; }
            last = reading;
            count++;
            requestPending = query.Protocol == "InphicIn9Pro";
        }
        bool completed = query.Status is "Online" or "Charging";
        bool verified = completed && !mismatch && count >= 2;
        string model = !mismatch && (completed || (count >= 1 && query.Protocol is "InphicIn9" or "InphicIn9Pro"))
            ? last?.Model ?? query.Model : query.Model;
        return new(query.Receiver, query.Interface, query.Protocol, query.Status, model,
            verified ? last.Level : null, verified && last.ChargingKnown ? last.Charging : null,
            verified ? "captured" : "unavailable");
    }

    private static Result ReplayMonsGeekStatus(Query query)
    {
        bool opened = false, pending = false;
        int previous = -1, verified = -1;
        string request = Convert.ToHexString(VendorProtocol.BuildMonsGeekStatusRequest());
        foreach (var sample in query.Samples ?? Array.Empty<Sample>())
        {
            if (sample.Stage == "open")
            {
                opened = sample.Ok;
                pending = false;
                previous = -1;
                continue;
            }
            if (!opened) continue;
            if (sample.Stage == "status-set-feature")
            {
                if (pending || !sample.Ok) previous = -1;
                pending = sample.Ok && sample.Length == 65 && sample.Hex == request;
                continue;
            }
            if (sample.Stage != "status-get-feature") continue;

            bool expected = pending && sample.Ok && sample.Length == 10 && sample.Hex?.Length == 20;
            pending = false;
            int level = -1;
            if (expected)
            {
                try { VendorProtocol.TryParseMonsGeekStatus(Convert.FromHexString(sample.Hex), out level, out _); }
                catch (FormatException) { }
            }
            if (level >= 0 && level == previous) { verified = level; break; }
            previous = level;
        }
        bool valid = verified >= 0 && query.Status == "Cached" && query.ObservedPercent == verified;
        return new(query.Receiver, query.Interface, query.Protocol, query.Status, null,
            valid ? verified : null, null, valid ? "captured-cache" : "unavailable");
    }

    private static Result ReplayReportedReceiver(Query query)
    {
        bool mouse = query.Protocol == VendorProtocol.A7UltraRoute;
        bool opened = false, pending = false;
        int level = -1;
        bool charging = false;
        foreach (var sample in query.Samples ?? Array.Empty<Sample>())
        {
            if (sample.Stage == "open") { opened = sample.Ok; pending = false; continue; }
            if (!opened) continue;
            if (mouse && sample.Stage == "set-feature")
            {
                pending = sample.Ok && sample.Length == 21 &&
                    sample.Hex == Convert.ToHexString(VendorProtocol.BuildMchoseA7V2Request());
                continue;
            }
            if (mouse ? !pending || sample.Stage != "get-feature" : sample.Stage != "battery-event") continue;
            pending = false;
            int length = mouse ? 21 : 6;
            if (!sample.Ok || sample.Length != length || sample.Hex?.Length != length * 2) continue;
            byte[] frame;
            try { frame = Convert.FromHexString(sample.Hex); }
            catch (FormatException) { continue; }
            bool parsed = mouse ? VendorProtocol.TryParseA7UltraBattery(frame, out level, out charging)
                : VendorProtocol.TryParseMonsGeekBatteryEvent(frame, out level, out charging);
            if (parsed) break;
        }
        bool valid = level >= 0 && query.Status == (charging ? "Charging" : "Online") && query.ObservedPercent == level;
        return new(query.Receiver, query.Interface, query.Protocol, query.Status,
            valid && mouse ? VendorProtocol.A7UltraName : null, valid ? level : null,
            valid ? charging : null, valid ? "captured" : "unavailable");
    }

    private static Result ReplayZg4(Query query, Collection[] collections)
    {
        bool opened = false, onlineSent = false, identitySent = false, batterySent = false, online = false, identified = false;
        byte inputId = 0, sequence = 0;
        var inputIds = new HashSet<byte>();
        int level = -1;
        bool charging = false;
        foreach (var sample in query.Samples ?? Array.Empty<Sample>())
        {
            if (sample.Stage == "zg4-open")
            {
                opened = sample.Ok;
                inputId = sample.Sequence;
                inputIds.Clear();
                if (opened) inputIds.Add(inputId);
                onlineSent = identitySent = batterySent = online = identified = false;
                level = -1;
                charging = false;
                continue;
            }
            if (sample.Stage == "zg4-input-open" && opened && sample.Ok && sample.Result != null)
            {
                var candidates = collections.Where(c => c.Receiver == query.Receiver && !c.Excluded &&
                    c.Interface != query.Interface &&
                    string.Equals(c.InterfaceLabel, sample.Result, StringComparison.OrdinalIgnoreCase) &&
                    VendorProtocol.IsZg4Channel(c.Vid, c.Pid, c.Product, c.Page, c.Input, c.Output)).ToArray();
                if (candidates.Length == 1 && candidates[0].ReportIds != null)
                {
                    var match = Regex.Match(candidates[0].ReportIds, @"^IN\[([0-9A-F]{2})\](?: |$)",
                        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                    if (match.Success && Convert.ToByte(match.Groups[1].Value, 16) == sample.Sequence)
                        inputIds.Add(sample.Sequence);
                }
                continue;
            }
            if (sample.Stage == "zg4-online-write") onlineSent = opened && sample.Ok;
            if (sample.Stage == "zg4-identity-write") identitySent = online && sample.Ok;
            if (sample.Stage == "zg4-battery-write")
            {
                batterySent = identified && sample.Ok;
                sequence = sample.Sequence;
            }
            if (!sample.Ok || sample.Hex == null || sample.Hex.Length is < 2 or > 130 ||
                (sample.Hex.Length & 1) != 0) continue;
            byte[] raw;
            try { raw = Convert.FromHexString(sample.Hex); }
            catch (FormatException) { continue; }
            if (raw.Length != sample.Length) continue;
            if (sample.Stage == "zg4-online" && onlineSent && VendorProtocol.IsZg4Online(raw, inputId))
                online = true;
            if (sample.Stage == "zg4-identity" && identitySent && VendorProtocol.IsZg4Identity(raw, inputId))
                identified = true;
            if (sample.Stage == "zg4-battery" && batterySent && sample.Sequence == sequence &&
                raw.Length > 0 && inputIds.Contains(raw[0]))
                level = VendorProtocol.ParseZg4Battery(raw, raw[0], sequence, out charging);
        }
        bool verified = level >= 0 && query.ObservedPercent == level && query.Status is "Online" or "Charging";
        return new(query.Receiver, query.Interface, query.Protocol, query.Status,
            identified ? "ZhuAudio ZG4" : null, verified ? level : null, verified ? charging : null,
            verified ? "captured" : "unavailable");
    }
}
