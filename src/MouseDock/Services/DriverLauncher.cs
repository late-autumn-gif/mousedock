using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using MouseDock.Models;

namespace MouseDock.Services;

// 收藏只保存稳定键。网页目标固定，客户端每次点击时重新核对 Windows 安装记录和主程序。
internal static class DriverLauncher
{
    internal sealed record Entry(string Id, string Name, string Web = null, string Product = null,
        string Exe = null, string Publisher = null, string Fallback = null)
    {
        internal string Source => Web == null ? "桌面版" : "网页版";
        internal string Title => Name + "驱动" + Source;
        // 只对目录中显式配对的桌面版和网页版共用收藏键。
        internal string Key => Fallback ?? Id;
    }

    internal static readonly Entry[] Catalog =
    [
        new("mhub-web", "迈从 M HUB", "https://www.mchose.com.cn/#/home"),
        new("atk-web", "ATK HUB", "https://hub.atkgear.com/"),
        new("vgn-web", "VGN HUB", "https://hub.vgnlab.com/"),
        new("rapoo-web", "雷柏 A HUB", "https://hub.rapoo.cn/"),
        new("aula-hec", "狼蛛 WIN60 HEC", "https://hec.aulacn.com/"),
        new("aula-web", "狼蛛 AULA", "https://hub.aulacn.com/"),
        new("vk-web", "瓦尔基里 VK HUB", "https://vkhub.valkyrie.com.cn/"),
        new("keychron-web", "Keychron Launcher", "https://launcher.keychron.com/"),
        new("razer-web", "雷蛇 Synapse", "https://synapse.razer.com/dashboard/"),
        new("rog-web", "华硕 Gear Link", "https://gearlink.asus.com/"),
        new("ghub", "罗技 G HUB", null, "Logitech G HUB", "lghub.exe", "Logitech"),
        new("gg", "赛睿 GG", null, "SteelSeries GG", "SteelSeriesGG.exe", "SteelSeries ApS"),
        new("mhub", "迈从 M HUB", null, "MCHOSE HUB", "MCHOSE HUB.exe", "迈从科技有限公司", "mhub-web"),
        new("atk", "ATK HUB", null, "ATK HUB", "ATK HUB.exe", "ATK", "atk-web"),
        new("vgn", "VGN VHUB", null, "VGN VHUB", "VGN VHUB.exe", "VGN", "vgn-web"),
        new("rapoo", "雷柏 A HUB 2.0", null, "RAPOO AHUB 2.0", "RAPOO AHUB 2.0.exe", "Rapoo Technology Co., Ltd.", "rapoo-web"),
        new("rapoo-iot", "雷柏 V+IOT", null, "Rapoo V+IOT", "Rapoo V+IOT.exe", "Rapoo, Inc."),
        new("rapoo-game", "RapooGameDev", null, "RapooGameDev", "RapooGameDev.exe", "Rapoo, Inc."),
        new("aula", "狼蛛 AULA HUB", null, "Aula Hub", "Aula Hub.exe", "Aula R&D Department", "aula-web"),
        new("aula-f99", "狼蛛 F99", null, "AULA F99", "OemDrv.exe", "AULA"),
        new("aula-sc580x", "狼蛛 SC580X", null, "AULA SC580X", "CBMouse.exe", "AULA"),
        new("vk", "瓦尔基里 VK", null, "Valkyrie VK", "DeviceDriver.exe", "Valkyrie All, Inc."),
        new("vk-m2", "瓦尔基里 VK M2", null, "Valkyrie VK M2", "Valkyrie VK M2.exe", "Valkyrie VK M2, Inc."),
        new("vk99", "瓦尔基里 VK99 PRO", null, "Valkyrie VK99 PRO Keyboard", "OemDrv.exe", "Valkyrie"),
        new("vk-legacy", "Valkyrie Driver 1.x", null, "Valkyrie Driver", "DeviceDriver.exe", "Valkyrie"),
        new("vk-driver", "Valkyrie Driver", null, "Valkyrie Driver", "Valkyrie Driver.exe", "", "vk-web"),
        new("hyperx", "HyperX NGENUITY", null, "HyperX NGENUITY", "NGENUITY.exe", "NGENUITY")
    ];

    internal static Entry Find(string id) => Catalog.FirstOrDefault(e => e.Id == id);

    // 只有同一驱动的两种入口可以相互替代。同一品牌的专用驱动独立匹配。
    private static readonly Dictionary<string, Entry> ClientForWeb =
        Catalog.Where(e => e.Fallback != null).ToDictionary(e => e.Fallback);

    internal static Entry Preferred(Entry entry, IReadOnlyDictionary<string, string> installed)
    {
        if (entry == null || !ClientForWeb.TryGetValue(entry.Key, out var client)) return entry;
        return installed.ContainsKey(client.Id) ? client : Find(entry.Key);
    }

    internal static IEnumerable<Entry> Favorites(IEnumerable<string> ids, IReadOnlyDictionary<string, string> installed) =>
        ids.Select(Find).OfType<Entry>().DistinctBy(e => e.Key).Select(e => Preferred(e, installed));

    internal static IEnumerable<Entry> OtherWeb(IEnumerable<Candidate> candidates, IReadOnlyDictionary<string, string> installed) =>
        Catalog.Where(e => e.Web != null && Preferred(e, installed) == e && !candidates.Any(c => c.Driver == e));

    internal sealed record Candidate(Entry Driver, string Models, bool Available, bool Favorite);

    internal static List<Candidate> Discover(IEnumerable<DeviceInfo> devices,
        IReadOnlyDictionary<string, string> installed, IReadOnlyCollection<string> favorites)
    {
        var matches = new Dictionary<string, HashSet<string>>();
        foreach (var d in devices)
        {
            if (!d.Connected || !d.RecognitionEnabled || d.IsStale ||
                d.Kind is not (DeviceKind.Mouse or DeviceKind.Keyboard or DeviceKind.Headset)) continue;
            // 设备昵称不参与推断。仅有接收器、无外设身份的记录不能作为型号依据。
            if (d.ReceiverDiscovered && !d.PeripheralConfirmed &&
                (!d.HasLevel || string.IsNullOrWhiteSpace(d.ConfirmedModel))) continue;
            string model = (string.IsNullOrWhiteSpace(d.ConfirmedModel) ? d.Name : d.ConfirmedModel)?.Trim();
            if (string.IsNullOrWhiteSpace(model) || Regex.IsMatch(model, @"(?i)receiver|dongle|接收器|收发器|适配器")) continue;
            if (string.IsNullOrWhiteSpace(d.ConfirmedModel) && !d.PeripheralConfirmed &&
                Regex.IsMatch(model, @"(?i)(?:^|\s)(?:4K|8K|2\.4G)\s*(?:Wireless)?$")) continue;
            foreach (string key in DriversFor(model, d.Kind))
            {
                var id = Preferred(Find(key), installed).Id;
                if (!matches.TryGetValue(id, out var names)) matches[id] = names = new();
                names.Add(d.KindLabel + " · " + model);
            }
        }

        // 未关联型号的本机应用也可以手动收藏。网页仅在命中型号或已收藏时出现。
        var saved = favorites.Select(Find).OfType<Entry>().Select(e => e.Key).ToHashSet();
        var result = new List<Candidate>();
        foreach (var entry in Catalog)
        {
            if (Preferred(entry, installed) != entry) continue;
            bool favorite = saved.Contains(entry.Key);
            bool available = entry.Web != null || installed.ContainsKey(entry.Id);
            matches.TryGetValue(entry.Id, out var models);
            if (!favorite && (!available || entry.Web != null && models == null)) continue;
            result.Add(new(entry, models == null ? "" : string.Join("、", models), available, favorite));
        }
        return result.OrderByDescending(c => c.Models.Length != 0).ThenBy(c => c.Driver.Web != null)
            .ThenByDescending(c => c.Favorite).ToList();
    }

    private static string[] DriversFor(string model, DeviceKind kind)
    {
        string name = Regex.Replace(model.ToUpperInvariant(), @"[\s_\-]+", "");
        // 多套驱动并存时，优先按专用型号区分。其余按系列推荐，最终由用户确认。
        if (kind == DeviceKind.Keyboard && (model == Detection.KeyboardExpansionAulaHub.Win60Model ||
            name is "AULAWIN60" or "狼蛛WIN60" or "AULAMINI60HEMAX" or "狼蛛MINI60HEMAX")) return ["aula-hec"];
        if (kind == DeviceKind.Keyboard && name is "AULAF99" or "狼蛛F99") return ["aula-f99"];
        if (kind == DeviceKind.Mouse && name is "AULASC580X" or "狼蛛SC580X") return ["aula-sc580x"];
        if (name is "AULASC580" or "狼蛛SC580") return []; // M137 不能区分 SC580 和 SC580X。
        if (name is "RAPOOVT9PRO" or "雷柏VT9PRO" or "RAPOOVT9S" or "雷柏VT9S") return ["rapoo-game"];
        if (Regex.IsMatch(name, @"^(LOGITECH|罗技)G(\d|PRO|LIGHTSPEED)")) return ["ghub"];
        if (Regex.IsMatch(name, @"^(STEELSERIES|赛睿)(ARCTIS|APEX|AEROX|RIVAL|PRIME)")) return ["gg"];
        string rog = name.Replace("ASUSROG", "ROG").Replace("华硕ROG", "ROG");
        if (rog is "ROGDELTAII" or "ROGDELTAIIKJP" or "ROGAZOTH" or "ROGAZOTHX" or "ROGAZOTHEXTREME"
            or "ROGFALCATA" or "ROGFALCHION75HE" or "ROGFALCHIONACEHFX" or "ROGSTRIXSCOPEII96WIRELESS"
            or "ROGHARPEACEAIMLABEDITION" or "ROGHARPEACEMINI" or "ROGHARPEACEEXTREME" or "ROGHARPEIIACE"
            or "ROGKERISIIACE" or "ROGKERISIIORIGIN" or "ROGGLADIUSIIICORE") return ["rog-web"];
        if (name.StartsWith("瓦尔基里") || name.StartsWith("VALKYRIE") || name.StartsWith("VK"))
        {
            string vk = name.Replace("瓦尔基里", "").Replace("VALKYRIE", "");
            if (kind == DeviceKind.Keyboard && vk == "VK99PRO") return ["vk99"];
            if (kind != DeviceKind.Mouse) return [];
            return vk switch
            {
                "VKM21K" => ["vk-m2"],
                "VKM1PRO" or "VKM2" or "VKM2PRO" or "VKM3" or "VKM3PRO" or "VKM5PRO" => ["vk"],
                "VKM5LITE" or "VKM5" or "VKM5PRO新版" or "VKM5EVO" or "VKM5SUPER" or "VKM5MAX"
                    or "VKM4" or "VKM5ULTRA" or "VKM7PRO" => ["vk-web"],
                _ => []
            };
        }
        if (kind == DeviceKind.Headset && name.StartsWith("HYPERXCLOUD")) return ["hyperx"];
        if (Regex.IsMatch(name, @"^(MCHOSE|迈从)([A-Z]+\d|ACE|KUN)")) return ["mhub-web"];
        if (Regex.IsMatch(name, @"^(ATK|VXE)([A-Z]+\d|MAD|ZERO|HORIZON|BLAZING|DRAGONFLY)")) return ["atk-web"];
        if (Regex.IsMatch(name, @"^VGN([A-Z]+\d|DRAGONFLY|蜻蜓F1)")) return ["vgn-web"];
        if (Regex.IsMatch(name, @"^(RAPOO|雷柏)VT\d+MAX$")) return ["rapoo-web"];
        if (Regex.IsMatch(name, @"^(AULA|狼蛛)(F|SC|WIN|NEOS)\d")) return ["aula-web"];
        if (kind == DeviceKind.Keyboard && Regex.IsMatch(name, @"^KEYCHRON[KVQBPC]\d")) return ["keychron-web"];
        return [];
    }

    internal static bool Matches(Entry entry, string name, string publisher)
    {
        if (entry.Product == null || !name.StartsWith(entry.Product, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(publisher, entry.Publisher, StringComparison.OrdinalIgnoreCase)) return false;
        string suffix = name[entry.Product.Length..].Trim();
        if (suffix.StartsWith("版本", StringComparison.Ordinal)) suffix = suffix[2..].Trim();
        return suffix.Length == 0 || Version.TryParse(suffix, out _);
    }

    internal static Dictionary<string, string> Installed()
    {
        var found = new Dictionary<string, string>();
        string programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (Path.IsPathFullyQualified(programs))
        {
            foreach (var (id, dir) in new[] { ("ghub", "LGHUB"), ("gg", @"SteelSeries\GG") })
            {
                string path = Path.Combine(programs, dir, Find(id).Exe);
                if (File.Exists(path)) found.Add(id, path);
            }
        }
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var apps = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                if (apps == null) continue;
                foreach (string key in apps.GetSubKeyNames())
                {
                    try
                    {
                        using var app = apps.OpenSubKey(key);
                        if (app?.GetValue("DisplayName") is not string name) continue;
                        var publisher = app.GetValue("Publisher") as string ?? "";
                        foreach (var entry in Catalog)
                        {
                            if (!Matches(entry, name, publisher) || found.ContainsKey(entry.Id)) continue;
                            string icon = app.GetValue("DisplayIcon") as string;
                            if (icon != null)
                            {
                                int comma = icon.LastIndexOf(',');
                                if (comma > 0 && int.TryParse(icon[(comma + 1)..], out _)) icon = icon[..comma];
                            }
                            // DisplayIcon 可能是安装器图标，仅取目录。绝不执行卸载命令、图标参数或任意路径。
                            string[] folders = [Path.GetDirectoryName(icon?.Trim('"')), app.GetValue("InstallLocation") as string];
                            foreach (var folder in folders)
                            {
                                if (string.IsNullOrEmpty(folder) || !Path.IsPathFullyQualified(folder) ||
                                    folder.Length < 3 || folder[1] != ':' || folder.Contains("..")) continue;
                                string path = Path.Combine(folder, entry.Exe);
                                if (!File.Exists(path)) continue;
                                found.TryAdd(entry.Id, path);
                                break;
                            }
                        }
                    }
                    catch (Exception ex) when (ex is IOException or SecurityException or UnauthorizedAccessException or ArgumentException) { }
                }
            }
            catch (Exception ex) when (ex is IOException or SecurityException or UnauthorizedAccessException) { }
        }
        return found;
    }

    internal static ProcessStartInfo Resolve(string id, IReadOnlyDictionary<string, string> installed)
    {
        var entry = Preferred(Find(id), installed);
        if (entry == null) return null;
        if (entry.Exe != null && installed.TryGetValue(entry.Id, out var path) &&
            Path.IsPathFullyQualified(path) &&
            string.Equals(Path.GetFileName(path), entry.Exe, StringComparison.OrdinalIgnoreCase))
            return new(path) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(path) };
        var url = entry.Web;
        return url == null ? null : new(url) { UseShellExecute = true };
    }
}
