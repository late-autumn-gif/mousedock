using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using MouseDock.Models;
using MouseDock.Services;

namespace MouseDock.Services.Detection;

public static partial class HidDiscovery
{
    internal static void QueryExtraDevices(Dictionary<string, Bucket> buckets, List<VendorCollectionInfo> collections,
        bool safeMode, DevicePreferences preferences,
        Func<ExtraDeviceRoutes.Route, ushort, ushort, string, IReadOnlyList<VendorCollectionInfo>,
            BatteryReplay.Trace, ReferenceBatteryProtocol.Reading> query)
    {
        foreach (var bucket in buckets.Values.ToArray())
        {
            var route = ExtraDeviceRoutes.Find(bucket.Vid, bucket.Pid, bucket.Product);
            if (route == null) continue;
            bool primaryFound = QueryRoute(bucket, route);
            if (ExtraDeviceRoutes.Rog8kMouse(bucket.Vid, bucket.Pid) is { } mouseRoute &&
                QueryRoute(bucket, mouseRoute) && !primaryFound)
                buckets.Remove(bucket.InstanceId);
        }

        bool QueryRoute(Bucket bucket, ExtraDeviceRoutes.Route route)
        {
            if (!route.SharedReceiver)
            {
                bucket.ExtraRoute = route;
                bucket.Kind = route.DiscoveredKind;
                bucket.HandledBy = route.Kind switch
                {
                    DeviceKind.Mouse => HandledBy.ExtraMouse,
                    DeviceKind.Controller => HandledBy.ExtraController,
                    DeviceKind.Headset => HandledBy.ExtraHeadset,
                    _ => HandledBy.ExtraKeyboard
                };
                bucket.Battery = -1; bucket.IsBatteryEstimated = false; bucket.Charging = bucket.ChargeFull = bucket.ReadStale = false;
                bucket.BatterySource = ""; bucket.ExtraModel = null;
                bucket.CachedCentivolts = null;
                bucket.ZowieMouseFirmware = null;
                bucket.ZowieReceivedPackets = false;
                bucket.ZowieChargeMode = null;
                if (route.Family == ZowieProtocol.Family)
                {
                    bucket.StandardBattery = false;
                    bucket.ZowieMouseKey = null;
                    bucket.Dpi = -1;
                    bucket.DpiSettings = null;
                }
                bucket.Millivolts = null;
            }
            var trace = new BatteryReplay.Trace();
            string instance = bucket.InstanceId;
            string legacy = $"hid-{bucket.Vid:X4}-{bucket.Pid:X4}";
            bool mouseChild = route.SharedReceiver && route.Kind == DeviceKind.Mouse;
            var pairedCompx = route.PairedCompx;
            string childPrefix = pairedCompx != null ? pairedCompx.ChildPrefix(instance) :
                instance + (mouseChild ? "-mouse-" : "-keyboard-");
            Bucket Child(string child) => new()
            {
                InstanceId = child, Vid = bucket.Vid, Pid = bucket.Pid, Path = bucket.Path,
                Product = bucket.Product, Kind = route.Kind, ExtraRoute = route,
                HandledBy = mouseChild ? HandledBy.ExtraMouse : HandledBy.ExtraKeyboard
            };
            void Record(string status, string model = null, int level = -1) =>
                BatteryReplay.Current?.AddQuery(instance, null, route.Reader, status, model, level, trace);
            var disabledChildren = route.SharedReceiver
                ? preferences?.DisabledDescendants(childPrefix) : null;
            if (disabledChildren?.Length > 0)
            {
                foreach (string child in disabledChildren)
                {
                    var disabled = Child(child);
                    // 用停用项记录的机型留在设置页，不能把接收器名称当成恢复入口。
                    if (pairedCompx != null)
                    {
                        if (!pairedCompx.TryIdentifyChild(child, out _, out string model)) continue;
                        disabled.ExtraModel = model;
                        BatteryReplay.Current?.BindPeripheral(child, instance);
                    }
                    buckets[child] = disabled;
                }
                Record("RecognitionDisabled");
                return mouseChild;
            }
            if (string.IsNullOrEmpty(instance) || safeMode ||
                !(preferences?.CanRead(instance, legacy, VendorMap.PhysicalKeyFromName(bucket.Product)) ?? true))
            {
                // 保留用户明确停用的实例以供重新识别。旧的 VID/PID 停用记录不能证明曾识别本实例。
                if ((route.LiveSampleName != null || route.Family == ZowieProtocol.Family) && !string.IsNullOrEmpty(instance) &&
                    preferences?.CanRead(instance) == false)
                    bucket.Kind = route.Kind;
                bucket.BatteryFailures.Add(safeMode ? "安全模式已跳过扩展协议" : "此实例识别已停用");
                Record(safeMode ? "SafeMode" : "RecognitionDisabled");
                return false;
            }
            var selected = collections.Where(c => c.Vid == bucket.Vid && c.Pid == bucket.Pid &&
                InstanceScope.ForPath(c.Path, "") == instance &&
                (!mouseChild || route.RequiresPairedIdentity || VendorProtocol.MouseExpansionChannel(route.Family, c)))
                .GroupBy(c => c.Path, StringComparer.OrdinalIgnoreCase).Select(group => group.First()).ToArray();
            if (selected.Length == 0)
            {
                bucket.BatteryFailures.Add(route.Reader + " · 未找到本实例的可用集合");
                Record("MissingChannel");
                return false;
            }
            ReferenceBatteryProtocol.Reading reading;
            using (InstanceScope.Enter(instance))
            {
                try { reading = query(route, bucket.Vid, bucket.Pid, bucket.Product, selected, trace); }
                catch (Exception ex) { reading = ReferenceBatteryProtocol.Reading.Failed(ex.GetType().Name); }
            }
            reading ??= ReferenceBatteryProtocol.Reading.Failed("读取器未返回结果");
            bool active = reading.Status is ReferenceBatteryProtocol.State.Online or
                ReferenceBatteryProtocol.State.Charging or ReferenceBatteryProtocol.State.Full;
            bool valid = reading.Level is >= 0 and <= 100 && active;
            trace.Add("reader-result", active, result: BatteryReplay.SafeLabel(reading.Diagnostic));
            Record(reading.Status.ToString(), reading.Model, valid && !reading.IsBatteryEstimated ? reading.Level : -1);
            bool zowieCache = route.Family == ZowieProtocol.Family && ZowieProtocol.CachedReceiver(bucket.Pid) &&
                reading.CachedCentivolts is > 300 and <= 450;
            bool wiredVoltage = route.Family == ZowieProtocol.Family && ZowieProtocol.VoltageUsb(bucket.Pid) &&
                reading.Millivolts is > 3000 and <= 4500 && !string.IsNullOrEmpty(reading.Model);
            bool confirmedIdentity = zowieCache || wiredVoltage || (route.MouseIdentityName != null && reading.MouseTypeConfirmed &&
                reading.Model == route.MouseIdentityName);
            if (active && (valid || reading.ChargingKnown || confirmedIdentity))
            {
                var destination = bucket;
                if (route.SharedReceiver)
                {
                    if (string.IsNullOrWhiteSpace(reading.Identity) ||
                        (route.RequiresPairedIdentity && string.IsNullOrWhiteSpace(reading.Model))) return false;
                    string child = pairedCompx != null ? pairedCompx.ChildId(instance, reading.Identity) :
                        childPrefix + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(reading.Identity)))[..12];
                    destination = Child(child);
                    if (route.RequiresPairedIdentity)
                        BatteryReplay.Current?.BindPeripheral(child, instance);
                    buckets[child] = destination;
                }
                if (route.RequiresLiveSample && (valid && (!route.DynamicModel || !string.IsNullOrEmpty(reading.Model)) || confirmedIdentity ||
                    route.Kind == DeviceKind.Headset && reading.Model == route.LiveSampleName &&
                    reading.ChargingKnown && reading.Charging)) destination.Kind = route.Kind;
                destination.Battery = valid ? reading.Level : -1;
                destination.Millivolts = reading.Millivolts;
                if (route.Family == ZowieProtocol.Family && reading.DpiValue <= 0 && BatteryReplay.Current == null)
                    destination.ZowieMouseKey = ZowieProtocol.MouseKey(instance, bucket.Pid, selected);
                destination.ZowieChargeMode = wiredVoltage ? reading.ZowieChargeMode : null;
                destination.IsBatteryEstimated = valid && reading.IsBatteryEstimated;
                destination.Charging = reading.ChargingKnown && reading.Charging;
                destination.ChargeFull = reading.Status == ReferenceBatteryProtocol.State.Full;
                destination.BatterySource = route.Reader + " · " + reading.Diagnostic;
                destination.ExtraModel = reading.Model;
                if (zowieCache)
                {
                    destination.ReadStale = true;
                    destination.CachedCentivolts = reading.CachedCentivolts;
                    destination.ZowieMouseFirmware = reading.ZowieMouseFirmware;
                    destination.ZowieReceivedPackets = reading.ZowieReceivedPackets;
                }
                if (reading.DpiValue > 0)
                {
                    destination.Dpi = reading.DpiValue;
                    destination.DpiSettings = reading.Dpi;
                }
            }
            else bucket.BatteryFailures.Add(route.Reader + " · " + reading.Diagnostic);
            LastDiagnostics.Add($"{instance} {route.Reader}: {reading.Status}, {(reading.IsBatteryEstimated ? "≈" : "")}{reading.Level}, {reading.Diagnostic}");
            return active && (valid || reading.ChargingKnown || confirmedIdentity);
        }
    }
}
