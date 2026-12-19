using System;
using System.Collections.Generic;
using System.Linq;

namespace MouseDock.Services.Detection;

public enum DpiFamily { Atk, Z7, Scyrox, Rapoo, Sora, Catalog, Pulsar, MchoseReadOnly, Razer, VkM3Lite, AulaSc580, LogitechG304, RapooStatus, KeychronM5, VgnF2, LogitechG304X, SoraV3, RazerV4Stages, ValkyrieLegacy64, ValkyrieRongyuan, ArbiterAkitsu, BitMouseReadOnly, ModernMhub }

public readonly record struct DpiStage(int X, int Y)
{
    public string Label => X == Y ? $"{X} DPI" : $"X {X} / Y {Y} DPI";
}

/// <summary>A validated device snapshot; editing creates a new value and never changes this snapshot.</summary>
public sealed class DpiSnapshot
{
    internal DpiProfile Profile { get; }
    // MHUB 保留未启用槽位供切档前比对，VK 保留当前 X/Y 供卡片显示。
    internal MouseDpiState CardState { get; init; }
    internal string Context { get; }
    internal string ConnectionKey { get; }
    public string InstanceId { get; }
    public DateTimeOffset CapturedAt { get; }
    public DpiFamily Family => Profile.Family;
    public string Model => Profile.Model;
    public int Active { get; }
    public IReadOnlyList<DpiStage> Stages { get; }
    public DpiStage Current => Stages[Active];
    internal bool ScanOnly => Family is DpiFamily.MchoseReadOnly or DpiFamily.RapooStatus or DpiFamily.BitMouseReadOnly;
    internal bool CurrentOnly => ScanOnly || Profile.RazerCurrent != null ||
        Family is DpiFamily.LogitechG304 or DpiFamily.KeychronM5 or DpiFamily.VgnF2 or DpiFamily.LogitechG304X;
    public bool Writable { get; }
    internal bool CanEditValue => Writable && (Family != DpiFamily.ModernMhub ||
        (Profile is { Vid: 0x3837, Pid: 0x1018, Wired: false } &&
         string.Equals(Model, VendorProtocol.A7V3ProProduct, StringComparison.OrdinalIgnoreCase) &&
         CardState is { SeparateAxes: false, Writable: true, Protocol: MouseDpiProtocol.Mhub }));
    public int Minimum { get; }
    public int Maximum { get; }
    public int Step { get; }
    public string Note { get; }

    internal DpiSnapshot(DpiProfile profile, int active, IEnumerable<DpiStage> stages, string context,
        int minimum, int maximum, int step, bool writable = true, string note = "",
        string instanceId = "", string connectionKey = "", DateTimeOffset? capturedAt = null)
    {
        var rows = stages.ToArray();
        if (rows.Length is < 1 or > 8 || active < 0 || active >= rows.Length)
            throw new InvalidOperationException("DPI 档位数据无效");
        Profile = profile; Active = active; Stages = Array.AsReadOnly(rows); Context = context;
        Minimum = minimum; Maximum = maximum; Step = step; Writable = writable && profile.WriteApproved;
        Note = note; InstanceId = instanceId; ConnectionKey = connectionKey;
        CapturedAt = capturedAt ?? DateTimeOffset.UtcNow;
    }

    internal DpiSnapshot Bind(string instanceId, string connectionKey) =>
        new(Profile, Active, Stages, Context, Minimum, Maximum, Step, Writable, Note, instanceId, connectionKey) { CardState = CardState };

    internal DpiSnapshot Target(int stage, int? value)
    {
        if (!Writable) throw new InvalidOperationException(Note.Length > 0 ? Note : "此连接方式只支持 DPI 读取");
        if (value.HasValue && !CanEditValue) throw new InvalidOperationException("仅支持切换已有 DPI 档位");
        if (value.HasValue && Family == DpiFamily.ModernMhub &&
            (stage != Active || value.Value is < 200 or > ModernMouseDpi.A7CustomMax))
            throw new InvalidOperationException("只能修改当前档位，范围为 200–42000 DPI");
        if (CurrentOnly && !value.HasValue) throw new InvalidOperationException("此设备只支持修改当前 DPI");
        if (stage < 0 || stage >= Stages.Count) throw new ArgumentOutOfRangeException(nameof(stage), "请选择有效档位");
        var rows = Stages.ToArray();
        if (value.HasValue)
        {
            if (value.Value < Minimum || value.Value > Maximum || value.Value % Step != 0)
                throw new ArgumentException($"DPI 应为 {Minimum}–{Maximum} 内的 {Step} 的倍数");
            DpiProtocol.ValidateValue(this, value.Value);
            rows[stage] = new(value.Value, value.Value);
        }
        int active = value.HasValue && Family != DpiFamily.ValkyrieLegacy64 ? Active : stage;
        return new(Profile, active, rows, Context,
            Minimum, Maximum, Step, Writable, Note, InstanceId, ConnectionKey, CapturedAt);
    }

    internal bool SameSettings(DpiSnapshot other) => other != null &&
        Profile == other.Profile && Active == other.Active && Context == other.Context &&
        Writable == other.Writable && Stages.SequenceEqual(other.Stages);
}

internal interface IDpiLink : ReferenceBatteryProtocol.ILink { }
