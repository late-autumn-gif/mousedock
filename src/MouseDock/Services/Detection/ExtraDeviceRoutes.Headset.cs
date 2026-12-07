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
        if (LogitechAstroA50Protocol.Find(vid, pid) is { } astro)
        {
            route = new(DeviceKind.Headset, astro.Family, "2.4G")
            { Query = LogitechAstroA50Protocol.ReadDevice, LiveSampleName = astro.Model };
            return;
        }
        string family = VendorProtocol.ExtraHeadsetFamily(vid, pid, product);
        if (family == null) return;
        route = new(DeviceKind.Headset, family, family == HeadsetExpansionIkf.V11ProFamily ? "2.4G" : null)
        { Query = VendorProtocol.ReadExtraHeadset };
    }
}
