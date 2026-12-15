using System;
using System.Collections.Generic;
using System.Linq;
using MouseDock.Models;
using MouseDock.Services;
namespace MouseDock.Services.Detection;
public static partial class HidDiscovery
{
    internal static void QueryZeroRainy(Dictionary<string,Bucket> buckets,List<VendorCollectionInfo> collections,bool safe,DevicePreferences preferences,
        Func<string,ushort,ushort,ReferenceBatteryProtocol.Reading> query)
    {
        foreach(var b in buckets.Values)
        {
            if(!ZeroRainyProtocol.Candidate(b.Vid,b.Pid,b.Product))continue;
            var bitMouse = ZeroRainyProtocol.FindBitMouse(b.Vid, b.Pid);
            b.HandledBy=HandledBy.ZeroRainy;b.ZeroRainyModel=null;b.Battery=-1;b.IsBatteryEstimated=false;
            b.Millivolts = null;
            b.Dpi = -1;
            b.DpiSettings = null;
            b.Charging=b.ChargeFull=false;b.ReadStale=false;b.Identity="";b.BatterySource="";b.RainyIdentified=false;
            var channels=collections.Where(c=>c.Vid==b.Vid && c.Pid==b.Pid && InstanceScope.ForPath(c.Path,"")==b.InstanceId &&
                (bitMouse?.Wired != true || InstanceScope.MatchesUsbInstance(b.InstanceId, c.Path, c.Vid, c.Pid)) &&
                ZeroRainyProtocol.Channel(c.Path,c.Vid,c.Pid,c.Product,c.UsagePage,c.Usage,c.Input,c.Output,c.Feature)).GroupBy(c=>c.Path,StringComparer.OrdinalIgnoreCase).Select(g=>g.First()).ToList();
            if(channels.Count==1 && ZeroRainyProtocol.RainyName(b.Product))b.ZeroRainyModel="WOBKEY Rainy 75";
            string why=safe?"安全模式未查询ZERO/Rainy":!(preferences?.CanRead(b.InstanceId,null)??true)||!(preferences?.CanRead($"hid-{b.Vid:X4}-{b.Pid:X4}",null)??true)?"此实例识别已停用":channels.Count!=1?"本实例ZERO/Rainy精确集合不唯一/缺失":null;
            var scan = bitMouse != null ? BatteryReplay.Current : null;
            if (why != null)
            {
                scan?.AddQuery(b.InstanceId, null, bitMouse.Reader, why, null);
                b.BatteryFailures.Add(why);
                LastDiagnostics.Add($"{b.InstanceId} ZERO/Rainy边界：{why}");
                continue;
            }
            string path = channels[0].Path;
            ReferenceBatteryProtocol.Reading r;
            using (InstanceScope.Enter(b.InstanceId))
            {
                try { r = query(path, b.Vid, b.Pid); }
                catch (Exception ex)
                {
                    scan?.AddQuery(b.InstanceId, path, bitMouse.Reader, ex.GetType().Name, null);
                    r = ReferenceBatteryProtocol.Reading.Failed(ex.GetType().Name);
                }
            }
            r??=ReferenceBatteryProtocol.Reading.Failed("读取器未返回结果");
            if(r.Model!=null)b.ZeroRainyModel=r.Model;
            if (bitMouse != null && r.Model == bitMouse.Model &&
                r.Status is ReferenceBatteryProtocol.State.Online or ReferenceBatteryProtocol.State.Charging)
            {
                b.Millivolts = r.Millivolts;
                b.Dpi = r.DpiValue;
            }
            if(r.Level is >=0 and <=100 && r.Status is ReferenceBatteryProtocol.State.Online or ReferenceBatteryProtocol.State.Charging)
            {
                b.Battery = r.Level;
                b.IsBatteryEstimated = r.IsBatteryEstimated;
                b.Charging = r.ChargingKnown && r.Charging;
                b.BatterySource = r.Diagnostic;
            }
            else
            {
                b.Charging = bitMouse != null &&
                    r.Model == bitMouse.Model && r.Status == ReferenceBatteryProtocol.State.Charging &&
                    r.ChargingKnown && r.Charging;
                b.BatteryFailures.Add(r.Diagnostic);
            }
            if (r.Dpi is { } dpi)
            {
                b.DpiSettings = dpi;
                b.Dpi = dpi.Values[dpi.Index];
            }
            LastDiagnostics.Add($"{b.InstanceId} ZERO/Rainy专用 型号={b.ZeroRainyModel} 电量={r.Level} {r.Diagnostic}");
        }
    }
}

