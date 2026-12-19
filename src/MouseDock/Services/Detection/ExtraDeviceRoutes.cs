using System.Collections.Generic;
using MouseDock.Models;

namespace MouseDock.Services.Detection;

internal static partial class ExtraDeviceRoutes
{
    internal sealed record Route(DeviceKind Kind, string Family, string Transport = null, bool SharedReceiver = false)
    {
        internal string Reader => "Extra" + Kind + ":" + Family;
        internal CompxPairedMouseProtocol.Profile PairedCompx { get; init; }
        internal bool RequiresPairedIdentity => PairedCompx != null;
        internal string LiveSampleName { get; init; }
        internal bool DynamicModel { get; init; }
        internal bool RequiresLiveSample => LiveSampleName != null || DynamicModel;
        internal string MouseIdentityName { get; init; }
        internal DeviceKind DiscoveredKind => RequiresPairedIdentity || RequiresLiveSample ? DeviceKind.Other : Kind;
        internal System.Func<ushort, ushort, string, IReadOnlyList<HidDiscovery.VendorCollectionInfo>,
            BatteryReplay.Trace, ReferenceBatteryProtocol.Reading> Query { get; init; }
    }

    internal static Route Find(ushort vid, ushort pid, string product)
    {
        if (ZowieProtocol.Matches(vid, pid))
            return new(DeviceKind.Mouse, ZowieProtocol.Family, ZowieProtocol.IsUsb(pid) ? "USB" : "2.4G")
            { Query = ZowieProtocol.ReadDevice, DynamicModel = true };
        if (CompxPairedMouseProtocol.Find(vid, pid) is { } paired)
            return new(DeviceKind.Mouse, paired.Family, "2.4G", SharedReceiver: true)
            { Query = CompxPairedMouseProtocol.ReadDevice, PairedCompx = paired };
        if (RapooMouseStatusProtocol.Find(vid, pid) is { } rapoo)
            return new(DeviceKind.Mouse, rapoo.Family, "2.4G")
            { Query = RapooMouseStatusProtocol.ReadDevice, LiveSampleName = rapoo.Model };

        if (ValkyrieMouseProtocol.Find(vid, pid) is { } vk)
            return new(DeviceKind.Mouse, ValkyrieMouseProtocol.Family, vk.Wired ? "USB" : "2.4G")
            { Query = ValkyrieMouseProtocol.ReadDevice, LiveSampleName = vk.Wired ? null : vk.Model, MouseIdentityName = vk.Model };
        if (ValkyrieRongyuanProtocol.Find(vid, pid) is { } vkHub)
            return new(DeviceKind.Mouse, ValkyrieRongyuanProtocol.Family, vkHub.Wired ? "USB" : "2.4G")
            { Query = ValkyrieRongyuanProtocol.ReadDevice, LiveSampleName = vkHub.Wired ? null : vkHub.Model.Name,
                MouseIdentityName = vkHub.Model.Name };

        if (ArbiterAkitsuProtocol.Find(vid, pid) is { } akitsu)
            return new(DeviceKind.Mouse, ArbiterAkitsuProtocol.Family, akitsu.Wired ? "USB" : "2.4G")
            { Query = ArbiterAkitsuProtocol.ReadDevice, LiveSampleName = akitsu.Model, MouseIdentityName = akitsu.Model };

        if (AdditionalPeripheralPower.Find(vid, pid, product) is { } power)
            return new(power.Kind, power.Family, power.Wired ? "USB" : "2.4G")
            {
                Query = AdditionalPeripheralPower.ReadDevice, LiveSampleName = power.Model, DynamicModel = power.Model == null,
                MouseIdentityName = power.Kind == DeviceKind.Mouse ? power.Model : null
            };

        if (FnaticBoltProtocol.IsReceiver(vid, pid))
            return new(DeviceKind.Mouse, FnaticBoltProtocol.Family, "2.4G")
            { Query = FnaticBoltProtocol.ReadDevice, LiveSampleName = FnaticBoltProtocol.Model };

        if (MsiWirelessMouseProtocol.Find(vid, pid) is { } msi)
            return new(DeviceKind.Mouse, msi.Family, "2.4G")
            { Query = MsiWirelessMouseProtocol.ReadDevice, LiveSampleName = msi.Model };

        if (HyperXPulsefireSagaProProtocol.IsReceiver(vid, pid))
            return new(DeviceKind.Mouse, HyperXPulsefireSagaProProtocol.Family, "2.4G")
            { Query = HyperXPulsefireSagaProProtocol.ReadDevice, LiveSampleName = HyperXPulsefireSagaProProtocol.Model };

        if (IoAuroraProtocol.IsDevice(vid, pid, product))
        {
            bool wired = pid == IoAuroraProtocol.WiredPid;
            return new(DeviceKind.Mouse, wired ? IoAuroraProtocol.WiredFamily : IoAuroraProtocol.ReceiverFamily,
                wired ? "USB" : "2.4G")
            { Query = IoAuroraProtocol.ReadDevice, LiveSampleName = IoAuroraProtocol.Model };
        }

        // Existing validated instance readers keep ownership of their devices.
        if (VendorProtocol.ReportedReceiverRoute(vid, pid, product) != null ||
            VgnF1Protocol.IsCandidate(vid, pid, product) || F75Protocol.IsCandidate(vid, pid, product) ||
            M9ProProtocol.IsCandidate(vid, pid, product) || RazerBlackSharkProtocol.IsCandidate(vid, pid) ||
            VendorProtocol.IsRogOmni(vid, pid) ||
            M137FeatureProtocol.IsCandidate(vid, pid, product) ||
            MchoseKeyboardProtocol.IsSupportedDevice(vid, pid, product) ||
            ReferenceProfiles.Find(vid, pid) != null ||
            ZeroRainyProtocol.Candidate(vid, pid, product) ||
            VendorProtocol.IsScopedModernMouse(vid, pid, product) ||
            VendorProtocol.IsScopedG7(vid, pid, product) ||
            VendorProtocol.IsScopedInphic(vid, pid, product) ||
            VendorProtocol.IsReportedX23Se(vid, pid, product) ||
            OriginalGpwProtocol.IsCandidate(vid, pid) ||
            VendorProtocol.IsMchoseA7V2(vid, pid) ||
            AulaBatteryProtocol.IsCandidate(vid, pid, product) ||
            RkKeyboardProtocol.IsCandidate(vid, pid) ||
            VendorProtocol.IsAulaF99(vid, pid, product) ||
            VendorProtocol.IsNeon75Air(vid, pid) ||
            (vid != 0 && pid != 0 && VendorProtocol.IsAulaSc630(product)))
            return null;
        if (HeadsetExpansionCorsair.FindRoute(vid, pid) is { } corsair) return corsair;
        Route route = null;
        FindMouse(vid, pid, product, ref route);
        FindKeyboard(vid, pid, product, ref route);
        FindController(vid, pid, product, ref route);
        FindHeadset(vid, pid, product, ref route);
        route ??= HeadsetExpansionSteelSeries.FindRoute(vid, pid);
        return route;
    }

    internal static Route Primary(ushort vid, ushort pid, string product) =>
        Find(vid, pid, product) is { } route && (!route.SharedReceiver || route.RequiresPairedIdentity) ? route : null;

    internal static ReferenceBatteryProtocol.Reading Read(Route route, ushort vid, ushort pid, string product,
        IReadOnlyList<HidDiscovery.VendorCollectionInfo> channels, BatteryReplay.Trace trace) =>
        route?.Query?.Invoke(vid, pid, product, channels, trace) ??
        ReferenceBatteryProtocol.Reading.Failed("没有已注册的扩展电量读取器");

    internal static void AddSystemDevices(List<DetectedDevice> devices, DevicePreferences preferences, bool safeMode) =>
        AppendSystemControllers(devices, preferences, safeMode);

    static partial void FindMouse(ushort vid, ushort pid, string product, ref Route route);
    static partial void FindKeyboard(ushort vid, ushort pid, string product, ref Route route);
    static partial void FindController(ushort vid, ushort pid, string product, ref Route route);
    static partial void FindHeadset(ushort vid, ushort pid, string product, ref Route route);
    static partial void AppendSystemControllers(List<DetectedDevice> devices, DevicePreferences preferences, bool safeMode);
}
