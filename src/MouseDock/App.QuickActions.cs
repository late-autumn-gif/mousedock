using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using MouseDock.Services;
using MouseDock.Views;
using Forms = System.Windows.Forms;

namespace MouseDock;

public partial class App
{
    internal static ContextMenu CreateThemedMenu(FrameworkElement target, bool themeBackground = false)
    {
        var menu = new ContextMenu { PlacementTarget = target, Placement = PlacementMode.MousePoint };
        menu.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/MouseDock;component/Views/DesktopPetMenu.xaml", UriKind.Relative)
        });
        ApplyCompactMenuTheme(menu, themeBackground);
        return menu;
    }

    internal static MenuItem MenuAction(string title, Action action)
    {
        var item = new MenuItem { Header = title };
        item.Click += (_, _) => action();
        return item;
    }

    private static readonly (string Mode, string Label)[] AppearanceModes =
    [
        ("light", "浅色（日间）"), ("dark", "深色（夜间）"), ("theme", "跟随主题")
    ];

    internal static void SetAppearanceMode(string mode)
    {
        mode = Palette.NormalizeThemeMode(mode);
        if (Settings.AppearanceMode == mode) return;
        Settings.AppearanceMode = mode;
        ApplyAppearanceChange();
    }

    internal static void SetAppearanceMix(bool mixed)
    {
        if (Settings.MixAppearanceWithTheme == mixed) return;
        Settings.MixAppearanceWithTheme = mixed;
        ApplyAppearanceChange();
    }

    private static void ApplyAppearanceChange()
    {
        RefreshTheme();
        SettingsView?.SyncThemeOptions();
        SaveSettings();
    }

    internal static MenuItem CreateAppearanceMenu()
    {
        var menu = new MenuItem { Header = "外观模式" };
        var selected = Palette.NormalizeThemeMode(Settings.AppearanceMode);
        foreach (var (mode, label) in AppearanceModes)
        {
            var item = MenuAction(label, () => SetAppearanceMode(mode));
            item.IsChecked = selected == mode;
            menu.Items.Add(item);
        }
        return menu;
    }

    private static Forms.ToolStripMenuItem CreateTrayAppearanceMenu()
    {
        var menu = new TraySubmenuItem("外观模式");
        foreach (var (mode, label) in AppearanceModes)
        {
            var item = new Forms.ToolStripMenuItem(label) { Tag = mode };
            item.Click += (_, _) => SetAppearanceMode(mode);
            menu.DropDownItems.Add(item);
        }
        menu.DropDownOpening += (_, _) =>
        {
            var selected = Palette.NormalizeThemeMode(Settings.AppearanceMode);
            foreach (Forms.ToolStripMenuItem item in menu.DropDownItems)
                item.Checked = Equals(item.Tag, selected);
        };
        return menu;
    }

    internal static void RescanDevices()
    {
        // AutoDetectSource enumerates current HID, system and Bluetooth endpoints on
        // every poll. Use that pipeline (including the in-flight scan queue) without
        // touching selection, cached readings or the hotplug debounce.
        Battery?.Poll();
    }

    internal static MenuItem CreateRescanAction()
    {
        var scan = MenuAction("刷新设备", RescanDevices);
        scan.ToolTip = "重新扫描当前连接的设备，保留显示与识别设置";
        return scan;
    }

    internal static void ShowDeviceName(Models.DeviceInfo device, BatteryService battery, Window owner = null)
    {
        if (device == null || battery == null) return;
        var window = new DeviceNameWindow(device, name => battery.SetDisplayName(device, name));
        if (owner?.IsVisible == true)
        {
            window.Owner = owner;
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        window.ShowDialog();
    }

    internal static void ApplyCharacterEdit(CharacterEditorWindow editor)
    {
        editor.ApplyTo(Settings);
        if (editor.SurfaceMode == "icon") Icon?.ApplyStyle(Settings.IconStyle, false);
        if (editor.ShowAfterApply) SetSurface(editor.SurfaceMode);
        RefreshDeviceViews();
        SaveSettings();
        SettingsView?.Reload();
    }

    internal static void SetBatteryRingStyle(bool continuous)
    {
        if (Settings.ContinuousBatteryRing == continuous) return;
        Settings.ContinuousBatteryRing = continuous;
        Icon?.UpdateValue();
        Taskbar?.UpdateDevices();
        Edge?.UpdateDevices();
        SaveSettings();
    }
}
