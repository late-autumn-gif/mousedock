using System;
using System.Collections.Generic;
using System.Linq;
using MouseDock.Services;
namespace MouseDock.Services.Detection;
public static partial class HidDiscovery
{
    internal static void QueryScopedModernMouse(Dictionary<string, Bucket> buckets, List<VendorCollectionInfo> collections,
        bool safe, DevicePreferences preferences,
        Func<string, ushort, ushort, string, ReferenceBatteryProtocol.Reading> query, bool rememberPower = false)
    {
        foreach (var b in buckets.Values)
        {
            if (!VendorProtocol.IsScopedModernMouse(b.Vid, b.Pid, b.Product)) continue;
            b.HandledBy = HandledBy.MchoseModern;
            b.ModernModel = null;
            b.Battery = b.Dpi = -1;
            b.Charging = b.ChargeFull = b.ReadStale = false;
            b.Identity = b.BatterySource = "";
            b.DpiSettings = null;
            var profile = VendorProtocol.ModernMouseProfiles[b.Product.Trim()];
            var channels = collections.Where(c => c.Vid == b.Vid && c.Pid == b.Pid &&
                string.Equals(c.Product?.Trim(), b.Product.Trim(), StringComparison.OrdinalIgnoreCase) &&
                (profile.RequireLink ? InstanceScope.MatchesUsbInstance(b.InstanceId, c.Path, b.Vid, b.Pid)
                    : InstanceScope.ForPath(c.Path, "") == b.InstanceId) &&
                VendorProtocol.IsScopedModernChannel(c.Vid, c.Pid, c.Product, c.UsagePage, c.Usage, c.Input, c.Output, c.Feature))
                .DistinctBy(c => c.Path, StringComparer.OrdinalIgnoreCase).Take(2).ToList();

            string why = safe ? "安全模式未查询 MHUB" :
                preferences?.CanRead(b.InstanceId, null) == false ||
                preferences?.CanRead($"hid-{b.Vid:X4}-{b.Pid:X4}", VendorMap.PhysicalKeyFromName(b.Product)) == false
                    ? "此实例识别已停用" : channels.Count != 1 ? "本实例 MHUB 精确集合不唯一或缺失" : null;
            if (why != null)
            {
                b.BatteryFailures.Add(why);
                LastDiagnostics.Add($"{b.InstanceId} MHUB {why}");
                continue;
            }
            var scan = BatteryReplay.Current;
            var trace = scan == null ? null : new BatteryReplay.Trace();
            var previous = scan?.Active;
            ReferenceBatteryProtocol.Reading r;
            using (InstanceScope.Enter(b.InstanceId))
            {
                if (scan != null) scan.Active = trace;
                try { r = query(channels[0].Path, b.Vid, b.Pid, b.Product); }
                catch (Exception ex) { r = ReferenceBatteryProtocol.Reading.Failed(ex.GetType().Name); }
                finally { if (scan != null) scan.Active = previous; }
            }
            r ??= ReferenceBatteryProtocol.Reading.Failed("读取器未返回结果");
            if (r.Level is >= 0 and <= 100 && r.Status is ReferenceBatteryProtocol.State.Online or ReferenceBatteryProtocol.State.Charging or ReferenceBatteryProtocol.State.Full &&
                string.Equals(r.Model, b.Product.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                b.Battery = r.Level;
                b.Charging = r.ChargingKnown && r.Charging;
                b.ChargeFull = r.Status == ReferenceBatteryProtocol.State.Full;
                b.BatterySource = r.Diagnostic;
                b.ModernModel = r.Model;
                if (rememberPower && b.Pid is 0x1018 or 0x4031 &&
                    string.Equals(r.Model, VendorProtocol.A7V3ProProduct, StringComparison.OrdinalIgnoreCase) &&
                    InstanceScope.MatchesUsbInstance(b.InstanceId, channels[0].Path, b.Vid, b.Pid))
                    PowerRoutes[b.InstanceId] = (b.InstanceId, channels[0].Path, b.Pid);
                if (r.Dpi is { } dpi)
                {
                    b.DpiSettings = dpi;
                    b.Dpi = dpi.Values[dpi.Index];
                }
            }
            else b.BatteryFailures.Add(r.Diagnostic);
            scan?.AddQuery(b.InstanceId, channels[0].Path, "MchoseModern", r.Status.ToString(), b.Product, b.Battery, trace);
            LastDiagnostics.Add($"{b.InstanceId} MHUB专用 型号={b.ModernModel} 电量={b.Battery} {r.Diagnostic}");
        }
    }
}
