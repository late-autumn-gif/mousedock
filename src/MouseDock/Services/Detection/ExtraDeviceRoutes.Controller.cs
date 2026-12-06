using System.Collections.Generic;
using System;
using System.Linq;
using MouseDock.Models;

namespace MouseDock.Services.Detection;

internal static partial class ExtraDeviceRoutes
{
    static partial void FindController(ushort vid, ushort pid, string product, ref Route route)
    {
        if (route != null) return;
        if (BeitongKp70Protocol.IsReceiver(vid, pid))
        {
            route = new(DeviceKind.Controller, BeitongKp70Protocol.Family, "2.4G")
            { Query = BeitongKp70Protocol.ReadDevice, LiveSampleName = BeitongKp70Protocol.Model };
            return;
        }
        if (!VendorProtocol.ExtraControllerCandidate(vid, pid, product)) return;
        route = new(DeviceKind.Controller, VendorProtocol.ExtraControllerFamily(vid, pid, product))
        { Query = VendorProtocol.ReadExtraController };
    }

    static partial void AppendSystemControllers(List<DetectedDevice> devices, DevicePreferences preferences, bool safeMode) =>
        MergeSystemControllers(devices, VendorProtocol.ReadSystemControllers(preferences, safeMode, devices));

    internal static void MergeSystemControllers(List<DetectedDevice> devices, IEnumerable<DetectedDevice> supplemental)
    {
        foreach (var item in supplemental)
        {
            var existing = devices.FirstOrDefault(d => string.Equals(d.Id, item.Id, StringComparison.OrdinalIgnoreCase));
            if (existing == null) { devices.Add(item); continue; }
            if (existing.Kind != DeviceKind.Controller || !existing.Connected || !item.Connected) continue;
            // Exact physical ID only; system wireless metadata does not depend on a percentage being available.
            if (!string.IsNullOrEmpty(item.Transport)) existing.Transport = item.Transport;
            if (existing.Level >= 0 && (!existing.IsBatteryEstimated || item.Level < 0 || item.IsBatteryEstimated)) continue;
            if (item.Level < 0 && string.IsNullOrEmpty(item.BatteryBand)) continue;
            existing.Level = item.Level;
            existing.IsBatteryEstimated = item.IsBatteryEstimated;
            existing.BatteryBand = item.BatteryBand;
            existing.HandledBy = HandledBy.SystemController;
            existing.Charging = item.Charging;
            existing.ChargeFull = item.ChargeFull;
            existing.IsStale = false;
            existing.Note = item.Note;
            existing.Detail = item.Detail;
        }
    }
}
