using System;
using System.Collections.Generic;
using System.Linq;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Views;

namespace MouseDock;

public partial class App
{
    private static DpiService _dpiService;
    private static readonly Dictionary<string, DpiWindow> _dpiWindows = new(StringComparer.OrdinalIgnoreCase);
    private static DpiService Dpi => _dpiService ??= new DpiService(
        () => Settings.SafeMode, () => Battery?.Preferences);
    internal static DpiService DpiInstance => Dpi;

    public static bool SupportsDpi(DeviceInfo device) => device != null && Dpi.Supports(device);

    public static void ShowDpi(DeviceInfo device)
    {
        if (!SupportsDpi(device) || Battery?.Devices.Contains(device) != true) return;
        if (Dock == null) SetSurface("dock");
        Dock?.ShowInlineDpi(device);
    }

    private static void WatchDpiDevices()
    {
        Battery.Devices.CollectionChanged += (_, _) =>
        {
            foreach (var pair in _dpiWindows.ToArray())
            {
                if (Battery.Devices.Any(device => device.Id == pair.Key)) continue;
                Dpi.Invalidate(pair.Key);
                pair.Value.Close();
            }
            Dock?.PruneInlineDpi();
        };
    }
}
