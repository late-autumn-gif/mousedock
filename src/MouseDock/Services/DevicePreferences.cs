using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using MouseDock.Models;
using MouseDock.Services.Detection;

namespace MouseDock.Services
{
    /// <summary>Persistent device choices; readers only see a locked snapshot, never UI collections.</summary>
    public sealed class DevicePreferences
    {
        private readonly AppSettings _settings;
        private readonly object _gate = new object();
        private HashSet<string> _disabled;
        private int _generation;
        internal const int CustomNameLimit = 48;
        public int Generation { get { lock (_gate) return _generation; } }
        internal bool IsFor(AppSettings settings) => ReferenceEquals(_settings, settings);

        public DevicePreferences(AppSettings settings)
        {
            _settings = settings;
            settings.SelectedDeviceIds ??= new List<string>();
            settings.HiddenDeviceIds ??= new List<string>();
            settings.DisabledRecognitionDeviceIds ??= new List<string>();
            settings.DeviceNames ??= new();
            settings.ZowieModels ??= new();
            if (settings.HasDeviceSelection || settings.SelectedDeviceIds.Count > 0) settings.DeviceSelectionInitialized = true;
            _disabled = Set(settings.DisabledRecognitionDeviceIds);
        }

        private static HashSet<string> Set(IEnumerable<string> values) => new HashSet<string>(
            values.Where(v => !string.IsNullOrWhiteSpace(v)), StringComparer.OrdinalIgnoreCase);
        public static string[] Keys(DeviceInfo device) => new[] { device.Id }
            .Concat(device.DetectionIds ?? Array.Empty<string>()).Where(k => !string.IsNullOrWhiteSpace(k))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        public bool CanRead(params string[] keys)
        {
            lock (_gate) return !keys.Any(k => k != null && _disabled.Contains(k));
        }

        internal string[] DisabledDescendants(string prefix)
        {
            lock (_gate)
                return _disabled.Where(id => id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToArray();
        }

        public void Apply(DeviceInfo device)
        {
            string[] keys = Keys(device);
            device.CustomName = _settings.DeviceNames.GetValueOrDefault(device.Id?.ToLowerInvariant() ?? "");
            device.RecognitionEnabled = CanRead(keys);
            if (ZowieProtocol.Choices(device).Length > 0)
            {
                string model = ZowieModel(device);
                device.Name = model != null ? "ZOWIE " + model :
                    device.Detail switch
                    {
                        "04A5:800A" when device.ZowieMouseFirmware == 0x2511 => "ZOWIE ER2-80（右键选型号）",
                        "04A5:800A" => "ZOWIE DW（右键选型号）",
                        "04A5:8009" => "ZOWIE FK-DW（右键选型号）",
                        "04A5:800C" => "ZOWIE ZA-DW（右键选型号）",
                        "04A5:800D" => "ZOWIE EC-DW（右键选型号）",
                        _ => "ZOWIE EC-CW（右键选型号）"
                    };
                if (device.RecognitionEnabled && device.CachedCentivolts is int cv)
                    device.BatteryBand = ZowieProtocol.Band(cv, model);
            }
            device.Hidden = _settings.HiddenDeviceIds.Any(id => keys.Contains(id, StringComparer.OrdinalIgnoreCase));
            device.Selected = device.RecognitionEnabled && !device.Hidden &&
                (!_settings.DeviceSelectionInitialized || _settings.SelectedDeviceIds.Any(id => keys.Contains(id, StringComparer.OrdinalIgnoreCase)));
        }

        internal string ZowieModel(DeviceInfo device)
        {
            var model = _settings.ZowieModels.GetValueOrDefault(device.Id);
            return ZowieProtocol.Choices(device).Contains(model) ? model : null;
        }

        internal bool SetZowieModel(DeviceInfo device, string model)
        {
            var choices = ZowieProtocol.Choices(device);
            if (choices.Length == 0 || (model != null && !choices.Contains(model))) return false;
            var models = _settings.ZowieModels;
            bool existed = models.TryGetValue(device.Id, out string previous);
            if (model == null) models.Remove(device.Id);
            else models[device.Id] = model;
            if (!SettingsStore.TrySave(_settings))
            {
                if (existed) models[device.Id] = previous;
                else models.Remove(device.Id);
                return false;
            }
            Apply(device);
            return true;
        }

        internal string SetDisplayName(DeviceInfo device, string text)
        {
            string name = (text ?? "").Trim();
            if (name.Length > CustomNameLimit || name.Any(char.IsControl))
                return "请输入一行名称，最多 48 个字符。";

            // 只用设备自身的持久 ID。型号和共享接收器键会让同型号设备串名。
            string key = device.Id.ToLowerInvariant();
            var names = _settings.DeviceNames;
            names.TryGetValue(key, out string previous);
            if (name.Length == 0) names.Remove(key);
            else names[key] = name;
            if ((previous ?? "") != name && !SettingsStore.TrySave(_settings))
            {
                if (previous == null) names.Remove(key);
                else names[key] = previous;
                return "保存失败，请检查 MouseDock 数据目录是否可写。";
            }
            device.CustomName = name;
            return null;
        }

        internal bool MigrateLegacyIds(IEnumerable<DeviceInfo> devices)
        {
            bool changed = false;
            lock (_gate)
            {
                foreach (var group in devices.Where(d => d.Connected)
                    .GroupBy(LegacyId, StringComparer.OrdinalIgnoreCase).Where(g => g.Key != null))
                {
                    var ids = group.Select(d => d.Id).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                    foreach (var choices in new[] { _settings.SelectedDeviceIds, _settings.HiddenDeviceIds, _settings.DisabledRecognitionDeviceIds })
                    {
                        // Never guess a display selection; exclusions must stay effective and individually reversible.
                        if (ids.Length != 1 && ReferenceEquals(choices, _settings.SelectedDeviceIds)) continue;
                        if (choices.RemoveAll(id => string.Equals(id, group.Key, StringComparison.OrdinalIgnoreCase)) == 0) continue;
                        foreach (string id in ids)
                            if (!choices.Contains(id, StringComparer.OrdinalIgnoreCase)) choices.Add(id);
                        changed = true;
                    }
                }
                if (changed)
                {
                    _disabled = Set(_settings.DisabledRecognitionDeviceIds);
                    _generation++;
                }
            }
            return changed;
        }

        private static string LegacyId(DeviceInfo device)
        {
            if (!device.Id.StartsWith("instance-", StringComparison.OrdinalIgnoreCase)) return null;
            var parts = (device.Detail ?? "").Split(':');
            if (parts.Length != 2 || parts[0].Length != 4 || parts[1].Length != 4 ||
                !ushort.TryParse(parts[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort vid) ||
                !ushort.TryParse(parts[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort pid))
                return null;
            return $"hid-{vid:X4}-{pid:X4}";
        }

        public void CaptureSelection(IEnumerable<DeviceInfo> devices)
        {
            var selected = Set(_settings.SelectedDeviceIds);
            foreach (var device in devices)
            {
                string[] keys = Keys(device);
                selected.ExceptWith(keys);
                string legacy = LegacyId(device);
                if (legacy != null) selected.Remove(legacy);
                if (device.Selected) selected.UnionWith(keys);
            }
            _settings.SelectedDeviceIds = selected.ToList();
            _settings.DeviceSelectionInitialized = true; // An empty explicit selection stays empty.
        }

        public void Hide(DeviceInfo device)
        {
            var hidden = Set(_settings.HiddenDeviceIds);
            hidden.UnionWith(Keys(device));
            _settings.HiddenDeviceIds = hidden.ToList();
        }

        public void Disable(DeviceInfo device)
        {
            lock (_gate)
            {
                _disabled.UnionWith(Keys(device));
                _settings.DisabledRecognitionDeviceIds = _disabled.ToList();
                _generation++;
            }
        }

        public bool Enable(DeviceInfo device, bool forceRefresh = false)
        {
            string[] keys = Keys(device);
            _settings.HiddenDeviceIds.RemoveAll(k => keys.Contains(k, StringComparer.OrdinalIgnoreCase));
            lock (_gate)
            {
                bool changed = _disabled.RemoveWhere(k => keys.Contains(k, StringComparer.OrdinalIgnoreCase)) > 0;
                _settings.DisabledRecognitionDeviceIds = _disabled.ToList();
                if (changed || forceRefresh) _generation++;
                return changed || forceRefresh;
            }
        }
    }
}
