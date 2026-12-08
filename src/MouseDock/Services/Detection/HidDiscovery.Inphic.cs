using System;
using System.Collections.Generic;
using System.Linq;
using MouseDock.Services;
namespace MouseDock.Services.Detection;
public static partial class HidDiscovery
{

    private static void QueryScopedInphic(Dictionary<string,Bucket> buckets,List<VendorCollectionInfo> collections,bool safe,DevicePreferences preferences)
    {
        foreach(var b in buckets.Values)
        {
            if(!VendorProtocol.IsScopedInphic(b.Vid,b.Pid,b.Product))continue;
            b.HandledBy=HandledBy.Inphic;b.AulaOnline=false;b.AulaModel=null;b.Identity="";b.Battery=-1;b.Charging=false;b.ReadStale=false;
            var channels=collections.Where(c=>c.Vid==b.Vid && c.Pid==b.Pid && InstanceScope.ForPath(c.Path,"")==b.InstanceId &&
                (!ValkyrieGet10Protocol.IsPort(c.Vid, c.Pid) || InstanceScope.MatchesUsbInstance(b.InstanceId, c.Path, c.Vid, c.Pid)) &&
                VendorProtocol.IsScopedInphicChannel(c.Vid,c.Pid,c.Product,c.Path,c.UsagePage,c.Usage,c.Input,c.Output)).GroupBy(c=>c.Path,StringComparer.OrdinalIgnoreCase).Select(g=>g.First()).ToList();
            string why=safe?"安全模式未查询设备":!(preferences?.CanRead(b.InstanceId,null)??true)||!(preferences?.CanRead($"hid-{b.Vid:X4}-{b.Pid:X4}",null)??true)?"识别已停用":channels.Count!=1?"本实例身份查询集合不唯一/缺失":null;
            var scan = BatteryReplay.Current;
            string protocol = VendorProtocol.IsInphicSplitReceiver(b.Vid, b.Pid) ? "InphicIn9Pro" :
                ValkyrieGet10Protocol.IsPort(b.Vid, b.Pid) ? ValkyrieGet10Protocol.ReplayReader : "InphicIn9";

            if (why != null)
            {
                scan?.AddQuery(b.InstanceId, null, protocol, safe ? "safe-mode" :
                    channels.Count != 1 ? "collection-missing-or-ambiguous" : "recognition-disabled", null);
                b.BatteryFailures.Add(why);
                continue;
            }
            using var scope=InstanceScope.Enter(b.InstanceId);
            string path = channels[0].Path;
            var wakePaths = collections.Where(c => InstanceScope.ForPath(c.Path, "") == b.InstanceId &&
                VendorProtocol.IsInphicWakeCollection(c.Vid, c.Pid, c.Product, c.UsagePage, c.Usage, c.Feature) &&
                VendorProtocol.IsInphicWakeSibling(path, c.Path))
                .Select(c => c.Path).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToList();
            var trace = scan == null ? null : new BatteryReplay.Trace();
            var r = VendorProtocol.ReadScopedInphic(path, b.Vid, b.Pid, wakePaths.Count == 1 ? wakePaths[0] : null, trace);
            scan?.AddQuery(b.InstanceId, path, protocol, r.Status.ToString(), r.Model, r.Level, trace);
            if (r.Level >= 0 && r.Model != null)
            {

                if (ValkyrieGet10Protocol.IsIdentity(r.Identity)) b.Kind = Models.DeviceKind.Mouse;
                b.AulaModel = r.Model; b.AulaOnline = true; b.Battery = r.Level;
                b.Charging = r.Charging; b.BatterySource = r.Diagnostic;
            }
            else b.BatteryFailures.Add(r.Diagnostic);
            LastDiagnostics.Add($"{b.InstanceId} 身份查询 状态={r.Status} 型号={r.Model} 电量={r.Level} {r.Diagnostic}");
        }
    }
}

