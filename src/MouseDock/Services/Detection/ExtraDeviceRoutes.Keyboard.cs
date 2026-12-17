using MouseDock.Models;

namespace MouseDock.Services.Detection;

internal static partial class ExtraDeviceRoutes
{
    static partial void FindKeyboard(ushort vid, ushort pid, string product, ref Route route)
    {
        if (route != null || !VendorProtocol.ExtraKeyboardCandidate(vid, pid, product)) return;
        string family = VendorProtocol.ExtraKeyboardFamily(vid, pid, product);
        bool pmoCable = family == KeyboardExpansionPmo.CableFamily;
        route = new(DeviceKind.Keyboard, family, pmoCable ? "USB" :
            KeyboardExpansionAulaHub.IsWin60(vid, pid, product) ||
            VendorProtocol.IsRog8kReceiver(vid, pid) || family == KeyboardExpansionNotifications.RapooV700Family ? "2.4G" : null,
            SharedReceiver: family == "Logi")
        { Query = VendorProtocol.ReadExtraKeyboard, DynamicModel = pmoCable };
    }
}
