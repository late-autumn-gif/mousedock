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
        if (HeadsetReceiverPower.Find(vid, pid) is { } receiver && receiver.MatchesProduct(product))
        {
            route = new(DeviceKind.Headset, receiver.Family, receiver.Transport)
            { Query = HeadsetReceiverPower.ReadDevice, LiveSampleName = receiver.Model };
            return;
        }
        var hyperX = HeadsetExpansionHyperX.Find(vid, pid);
        if (hyperX.Model != null)
        {
            route = new(DeviceKind.Headset, hyperX.Family, "2.4G")
            { Query = VendorProtocol.ReadExtraHeadset, LiveSampleName = hyperX.Model };
            return;
        }
        string family = VendorProtocol.ExtraHeadsetFamily(vid, pid, product);
        if (family == null) return;
        route = new(DeviceKind.Headset, family, family == HeadsetExpansionIkf.V11ProFamily ? "2.4G" : null)
        {
            Query = VendorProtocol.ReadExtraHeadset,
            LiveSampleName = (vid, pid) == (0x1532, 0x053C) ? BatteryReplay.Barracuda24Model : null
        };
    }
}
