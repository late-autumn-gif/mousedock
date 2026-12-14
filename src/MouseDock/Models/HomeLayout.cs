using System;
using System.Collections.Generic;
using System.Linq;

namespace MouseDock.Models;

public enum HomeKind { Device, Battery, Overview, Low, Drivers, Mode, Timeline, Audio }
public enum BatteryFace { Line, Ring, Number, Segments, Battery }

public sealed record HomeTile(HomeKind Kind, string DeviceId = "", bool Large = false,
    bool Hidden = false, BatteryFace Face = BatteryFace.Line)
{
    internal bool CanStyle => Kind is HomeKind.Device or HomeKind.Battery;
    internal string Key => Kind == HomeKind.Device ? "device:" + DeviceId : Kind.ToString();
    internal string Title => Kind switch
    {
        HomeKind.Battery => "单设备电量", HomeKind.Overview => "多设备总览",
        HomeKind.Low => "待充电清单", HomeKind.Drivers => "驱动收藏",
        HomeKind.Mode => "窗口模式切换", HomeKind.Timeline => "电量时间线",
        HomeKind.Audio => "声音场景", _ => "设备电量"
    };
}

public sealed record HomeReading(string DeviceId, DateTimeOffset At, string Level, string Status);
public sealed record SoundScene(string Name, string Output, string Input);

public sealed class HomeLayout
{
    public List<HomeTile> Tiles { get; set; } = [];
    public List<string> Drivers { get; set; } = [];
    public List<SoundScene> Scenes { get; set; } = [];
    public List<HomeReading> History { get; set; } = [];

    internal HomeLayout Clone() => new()
    {
        Tiles = [.. Tiles], Drivers = [.. Drivers], Scenes = [.. Scenes], History = [.. History]
    };

    internal void Normalize()
    {
        Tiles = (Tiles ?? []).Where(t => t != null && Enum.IsDefined(t.Kind) &&
                (t.Kind != HomeKind.Device || !string.IsNullOrWhiteSpace(t.DeviceId)))
            .Select(t => t with { Face = Enum.IsDefined(t.Face) ? t.Face : BatteryFace.Line,
                Hidden = t.Kind == HomeKind.Device && t.Hidden, DeviceId = t.DeviceId ?? "" })
            .DistinctBy(t => t.Key, StringComparer.OrdinalIgnoreCase).ToList();
        Drivers = (Drivers ?? []).Where(d => !string.IsNullOrWhiteSpace(d)).Distinct().ToList();
        Scenes = (Scenes ?? []).Where(s => s != null && !string.IsNullOrWhiteSpace(s.Name) &&
            !string.IsNullOrEmpty(s.Output)).DistinctBy(s => s.Name).Take(12).ToList();
        History = (History ?? []).Where(h => h != null && !string.IsNullOrEmpty(h.DeviceId)).Take(120).ToList();
    }

    internal static DeviceInfo Find(IEnumerable<DeviceInfo> devices, string id) =>
        devices.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase));

    // 只在首页调整排列。断开的设备在配置中保留原位，新设备按服务提供的顺序补入。
    internal static List<HomeTile> IncludeDevices(IEnumerable<HomeTile> tiles, IEnumerable<DeviceInfo> devices) =>
        tiles.Concat(devices.Select(d => new HomeTile(HomeKind.Device, d.Id, Face: BatteryFace.Ring)))
            .DistinctBy(t => t.Key, StringComparer.OrdinalIgnoreCase).ToList();

    internal static IEnumerable<DeviceInfo> LowDevices(IEnumerable<DeviceInfo> devices, int threshold) =>
        devices.Where(d => d.Connected && d.HasLevel && !d.IsStale && !d.IsChargingActive &&
            !d.IsFullActive && d.Level <= threshold).OrderBy(d => d.Level);

    internal void Observe(IEnumerable<DeviceInfo> devices, DateTimeOffset at)
    {
        if (!Tiles.Any(t => t.Kind == HomeKind.Timeline)) return;
        foreach (var d in devices)
        {
            if (!d.Connected || d.IsStale || !(d.HasLevel || d.IsChargingActive || d.IsFullActive)) continue;
            var previous = History.FirstOrDefault(h => h.DeviceId == d.Id);
            if (previous?.Level == d.LevelText && previous.Status == d.StatusText) continue;
            History.Insert(0, new(d.Id, at, d.LevelText, d.StatusText));
        }
        if (History.Count > 120) History.RemoveRange(120, History.Count - 120);
    }
}
