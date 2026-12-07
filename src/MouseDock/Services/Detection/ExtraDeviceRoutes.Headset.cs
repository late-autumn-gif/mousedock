using MouseDock.Models;

namespace MouseDock.Services.Detection;

internal static partial class ExtraDeviceRoutes
{
    static partial void FindHeadset(ushort vid, ushort pid, string product, ref Route route)
    {
        if (route != null) return;
        string family = VendorProtocol.ExtraHeadsetFamily(vid, pid, product);
        if (family == null) return;
        route = new(DeviceKind.Headset, family, family == HeadsetExpansionIkf.V11ProFamily ? "2.4G" : null)
        { Query = VendorProtocol.ReadExtraHeadset };
    }
}
