using MouseDock.Models;

namespace MouseDock.Services.Detection;

internal static partial class ExtraDeviceRoutes
{
    static partial void FindHeadset(ushort vid, ushort pid, string product, ref Route route)
    {
        if (route != null) return;
        if (SonyInzoneH9IiProtocol.IsReceiver(vid, pid))
        {
            route = new(DeviceKind.Headset, SonyInzoneH9IiProtocol.Family, "2.4G")
            { Query = SonyInzoneH9IiProtocol.ReadDevice, LiveSampleName = SonyInzoneH9IiProtocol.Model };
            return;
        }
        if (LogitechAstroA50Protocol.IsBaseStation(vid, pid))
        {
            route = new(DeviceKind.Headset, LogitechAstroA50Protocol.Family, "2.4G")
            { Query = LogitechAstroA50Protocol.ReadDevice, LiveSampleName = LogitechAstroA50Protocol.Model };
            return;
        }
        if (!VendorProtocol.ExtraHeadsetCandidate(vid, pid, product)) return;
        route = new(DeviceKind.Headset, VendorProtocol.ExtraHeadsetFamily(vid, pid, product))
        { Query = VendorProtocol.ReadExtraHeadset };
    }
}
