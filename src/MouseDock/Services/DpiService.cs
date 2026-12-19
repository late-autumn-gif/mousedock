using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MouseDock.Models;
using MouseDock.Services.Detection;

namespace MouseDock.Services;

internal interface IDpiBackend
{
    DpiSnapshot Read(string instance,ushort vid,ushort pid,Action guard);
    DpiSnapshot Apply(DpiSnapshot before,int stage,int? value,Action guard);
    DpiSnapshot ReadModern(string instance,string product,ushort vid,ushort pid,Action guard) =>
        throw new NotSupportedException("MHUB 4D 读取未在此后端实现");
}

internal sealed class WindowsDpiBackend : IDpiBackend
{
    private static DpiConnection Resolve(string instance,ushort vid,ushort pid) =>
        DpiConnection.Resolve(instance,vid,pid,HidDiscovery.EnumerateDpiChannels(vid,pid));
    public DpiSnapshot ReadModern(string instance, string product, ushort vid, ushort pid, Action guard) =>
        HidDiscovery.RunDpiOperation(instance, () => Modern(instance, product, vid, pid, guard));

    private static DpiSnapshot Modern(string instance, string product, ushort vid, ushort pid, Action guard,
        DpiSnapshot before = null, int stage = -1, int? value = null)
    {
        guard();
        if (!VendorProtocol.IsScopedModernMouse(vid, pid, product))
            throw new InvalidOperationException("此型号尚未开放 MHUB DPI 控制");
        product = product.Trim();
        var profile = VendorProtocol.ModernMouseProfiles[product];
        DpiConnection ResolveModern()
        {
            var channels = HidDiscovery.EnumerateDpiChannels(vid, pid).Where(c =>
                string.Equals(c.InstanceId, instance, StringComparison.OrdinalIgnoreCase) &&
                InstanceScope.MatchesUsbInstance(c.InstanceId, c.Path, vid, pid) &&
                VendorProtocol.IsScopedModernChannel(vid, pid, product, c.Signature.Page, c.Signature.Usage,
                    c.Signature.Input, c.Signature.Output, c.Signature.Feature) &&
                c.Signature.InputIds.Contains(0x4D) && c.Signature.OutputIds.Contains(0x4D)).ToArray();
            if (channels.Length != 1) throw new InvalidOperationException("没有唯一的 MHUB 4D 控制接口，请重新扫描");
            return ModernConnection(channels[0], product);
        }
        var connection = ResolveModern();
        if (before != null && (!before.Writable || !connection.Profile.WriteApproved ||
            before.Profile != connection.Profile || before.ConnectionKey != connection.Key || before.CardState == null))
            throw new IOException("DPI 接口或档位信息已变化，请重新读取");

        using var link = new DpiNativeLink(connection, guard);
        var state = ExchangeModern(connection.Profile, link, before?.CardState, stage, value);
        guard();
        if (ResolveModern().Key != connection.Key) throw new IOException("DPI 接口已变化，请重新读取");
        var stages = Enumerable.Range(0, state.Count).Select(i => new DpiStage(state.Values[i], state.Values[i]));
        bool writable = connection.Profile.WriteApproved && !state.SeparateAxes && state.Count > 1;
        return new DpiSnapshot(connection.Profile, state.Index, stages, $"mhub4d|{state.Profile}|{state.Identity}",
            200, writable ? ModernMouseDpi.A7CustomMax : profile.MaxDpi, 1, writable, writable ? "" : "当前连接仅支持读取档位", instance, connection.Key)
            { CardState = state };
    }

    internal static DpiConnection ModernConnection(DpiChannel channel, string product)
    {
        var sign = channel.Signature;
        HidInventory.ParsePath(channel.Path, out _, out _, out string label);
        bool a7 = VendorProtocol.AllowsA7V3ProReports(channel.Vid, channel.Pid, product, label, sign.InputIds, sign.OutputIds);
        if (!a7 && channel.Pid is 0x1018 or 0x4031 &&
            string.Equals(product, VendorProtocol.A7V3ProProduct, StringComparison.OrdinalIgnoreCase))
            throw new IOException("A7 V3 Pro 的接口或报告编号未通过核对");
        if (!a7 && (sign.InputIds.Count != 1 || sign.OutputIds.Count != 1) &&
            !string.Equals(product, "MCHOSE K5 Ultra", StringComparison.OrdinalIgnoreCase))
            throw new IOException("MHUB 报告编号不匹配");
        bool wired = channel.Pid == VendorProtocol.ModernMouseProfiles[product].Wired;
        var profile = new DpiProfile(channel.Vid, channel.Pid, sign.Page, sign.Usage, product,
            DpiFamily.ModernMhub, wired, WriteApproved: a7 && !wired);
        // 4D 在同一集合双向传输，不能寻找第二个 Output 接口。
        return new(profile, channel.InstanceId, channel, channel, null);
    }

    internal static MouseDpiState ExchangeModern(DpiProfile profile, ReferenceBatteryProtocol.ILink link,
        MouseDpiState expected, int stage, int? value = null)
    {
        var model = VendorProtocol.ModernMouseProfiles[profile.Model];
        bool a7 = string.Equals(profile.Model, VendorProtocol.A7V3ProProduct, StringComparison.OrdinalIgnoreCase) &&
            profile.Pid is 0x1018 or 0x4031;
        byte? transport = model.RequireLink || a7 ? profile.Wired ? (byte)1 : (byte)2 : null;
        if (value.HasValue && (!a7 || profile.Vid != 0x3837 || profile.Pid != 0x1018 || profile.Wired ||
            !profile.WriteApproved || expected == null || expected.SeparateAxes || stage != expected.Index ||
            value.Value is < 200 or > ModernMouseDpi.A7CustomMax))
            throw new InvalidOperationException("当前设备或档位不支持此 DPI 数值");
        if (expected == null)
            return ModernMouseDpi.ReadCurrent(link, profile.Model, transport, model.MaxDpi, profile.Model) ??
                throw new InvalidDataException("未取得有效 DPI 档位，请唤醒鼠标后重试");
        if (!profile.WriteApproved || !a7 || profile.Wired ||
            VendorProtocol.ReadModernMouseExchange(link, profile.Model, transport, requireTransport: value.HasValue).Level < 0)
            throw new IOException("未确认 A7 V3 Pro 接收器，已停止切档");
        return ModernMouseDpi.ReadSettings(link, new MouseDpiChange(expected, stage), null, model.MaxDpi, profile.Model, value) ??
            throw new IOException("档位已变化或未能回读确认，请重新读取");
    }

    public DpiSnapshot Read(string instance,ushort vid,ushort pid,Action guard) => HidDiscovery.RunDpiOperation(instance,()=>
    {
        guard();var connection=Resolve(instance,vid,pid);
        using var link=new DpiNativeLink(connection,guard);
        var state=DpiProtocol.Read(connection.Profile,link);guard();
        if(Resolve(instance,vid,pid).Key!=connection.Key)throw new IOException("DPI 接口在读取时变化，请重新读取");
        return state.Bind(instance,connection.Key);
    });
    public DpiSnapshot Apply(DpiSnapshot before,int stage,int? value,Action guard) => HidDiscovery.RunDpiOperation(before.InstanceId,()=>
    {
        if (before.Family == DpiFamily.ModernMhub)
        {
            before.Target(stage, value);
            return Modern(before.InstanceId, before.Model, before.Profile.Vid, before.Profile.Pid, guard, before, stage, value);
        }
        guard();var connection=Resolve(before.InstanceId,before.Profile.Vid,before.Profile.Pid);
        if(connection.Key!=before.ConnectionKey)throw new IOException("接收器或控制接口已变化，请重新读取");
        using var link=new DpiNativeLink(connection,guard);
        var profile = connection.Profile.Family == DpiFamily.VkM3Lite
            ? connection.Profile with { Model = before.Model } : connection.Profile;
        var state=DpiProtocol.Apply(profile,link,before,stage,value,guard);guard();
        if(Resolve(before.InstanceId,before.Profile.Vid,before.Profile.Pid).Key!=connection.Key)
            throw new IOException("设置后的连接已变化，未确认生效；请重新读取");
        return state.Bind(before.InstanceId,connection.Key);
    });
}

/// <summary>Explicit background DPI operations, bound to an enabled physical device and a fresh snapshot.</summary>
public sealed class DpiService
{
    private static readonly object pendingGate=new();
    private static readonly Dictionary<string,Task> pending=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,(DeviceInfo Device,DpiSnapshot Snapshot)> latest=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,long> generations=new(StringComparer.OrdinalIgnoreCase);
    private readonly IDpiBackend backend;
    private readonly Func<bool> safeMode;
    private readonly Func<DevicePreferences> preferences;
    private readonly int timeoutMs;
    public DpiService(Func<bool> safeMode,Func<DevicePreferences> preferences)
        :this(new WindowsDpiBackend(),safeMode,preferences,30000) { }
    internal DpiService(IDpiBackend backend,Func<bool> safeMode,Func<DevicePreferences> preferences,int timeoutMs)
    {this.backend=backend;this.safeMode=safeMode;this.preferences=preferences;this.timeoutMs=timeoutMs;}

    private static bool Identity(DeviceInfo device,out string instance,out ushort vid,out ushort pid)
    {
        instance=device?.Id;vid=pid=0;
        if(device==null||device.Kind!=DeviceKind.Mouse||instance==null||!instance.StartsWith("instance-",StringComparison.OrdinalIgnoreCase))return false;
        string[] pair=(device.Detail??"").Split(':');
        return pair.Length==2&&pair[0].Length==4&&pair[1].Length==4&&
            ushort.TryParse(pair[0],NumberStyles.HexNumber,CultureInfo.InvariantCulture,out vid)&&
            ushort.TryParse(pair[1],NumberStyles.HexNumber,CultureInfo.InvariantCulture,out pid) &&
            MatchesLiveModel(device,vid,pid);
    }
    private static bool MatchesLiveModel(DeviceInfo device,ushort vid,ushort pid)
    {
        if (vid == 0x373B && pid == 0x103F)
            return !device.IsStale && device.PeripheralConfirmed && device.ConfirmedModel == "VXE MAD R";
        if (ValkyrieMouseProtocol.Find(vid, pid) is { } vk)
            return !device.IsStale && (vk.Wired || device.PeripheralConfirmed && device.ConfirmedModel == vk.Model);
        if (ValkyrieRongyuanProtocol.Find(vid, pid) is { } vkHub)
            return !device.IsStale && device.PeripheralConfirmed && device.ConfirmedModel == vkHub.Model.Name;
        if (ArbiterAkitsuProtocol.Find(vid, pid) is { } akitsu)
            return device.PeripheralConfirmed && !device.IsStale && device.ConfirmedModel == akitsu.Model;
        if (ValkyrieGet10Protocol.IsPort(vid, pid))
            return device.PeripheralConfirmed && !device.IsStale &&
                ValkyrieGet10Protocol.SupportsModel(vid, pid, device.ConfirmedModel);
        if (vid == 0x046D && pid == 0xC53F) return !device.IsStale && OriginalGpwProtocol.IsG304DpiName(device.Name);
        if (vid == 0x046D && pid == 0xC547)
            return device.PeripheralConfirmed && !device.IsStale && OriginalGpwProtocol.IsG304XDpiName(device.ConfirmedModel);
        return vid != 0x089D || pid != 0x062F || device.PeripheralConfirmed && !device.IsStale &&
            device.ConfirmedModel == AulaSc580Dpi.Model;
    }
    private static bool FreshScan(DateTimeOffset capturedAt) =>
        capturedAt!=default&&capturedAt<=DateTimeOffset.UtcNow&&DateTimeOffset.UtcNow-capturedAt<=TimeSpan.FromSeconds(90);
    private static bool ReadOnlyScan(DeviceInfo device,ushort vid,ushort pid) =>
        !device.IsStale && device.Dpi >= 50 && device.Dpi <= ScanMaximum(vid, pid) && FreshScan(device.DpiCapturedAt) &&
        (VendorProtocol.IsMchoseA7V2(vid,pid) && (!VendorProtocol.IsMchoseA7V2Wired(vid,pid) ||
            device.PeripheralConfirmed && device.RawName == VendorProtocol.MchoseA7V2ModelName(pid)) ||
         VendorProtocol.IsMchoseG7(vid,pid,device.RawName) ||
         ZeroRainyProtocol.FindBitMouse(vid, pid) is { } bit && device.ConfirmedModel == bit.Model);
    private static int ScanMaximum(ushort vid, ushort pid) =>
        vid == 0x3837 && pid == 0x100A ? 26000 :
        vid == 0x3837 && pid is 0x100B or 0x4021 || ZeroRainyProtocol.FindBitMouse(vid, pid) != null ? 42000 : 32000;
    private static bool ReadOnlyRapoo(DeviceInfo device) => device.Dpi > 0 && FreshScan(device.DpiCapturedAt) &&
        !device.IsStale && device.DpiSettings is { Protocol: MouseDpiProtocol.RapooStatus, Writable: false };
    // MHUB 4D 型号由产品串精确限定；要求电量扫描已经拿到该型号的身份证据，
    // 接收器脱离配对或型号变化时不再开放。
    private static bool ModernMhub(DeviceInfo device, ushort vid, ushort pid, out string product)
    {
        product = null;
        if (vid != 0x3837 || device.IsStale || string.IsNullOrWhiteSpace(device.ConfirmedModel) ||
            !VendorProtocol.ModernMouseProfiles.TryGetValue(device.ConfirmedModel.Trim(), out var profile) ||
            (pid != profile.Wired && !profile.Receivers.Contains(pid))) return false;
        bool retryA7 = device.DpiSettings == null && device.Dpi <= 0 && pid is 0x1018 or 0x4031 &&
            string.Equals(device.ConfirmedModel.Trim(), VendorProtocol.A7V3ProProduct, StringComparison.OrdinalIgnoreCase);
        if (!retryA7 && (device.DpiSettings is not { Protocol: MouseDpiProtocol.Mhub } settings ||
            !string.Equals(settings.Identity, device.ConfirmedModel.Trim(), StringComparison.OrdinalIgnoreCase)))
            return false;
        product = device.ConfirmedModel.Trim();
        return true;
    }
    // A current scan reading is usable evidence even when the live MHUB stage table
    // is temporarily unavailable (for example after a firmware/driver update).
    private static bool MchoseModernScan(DeviceInfo device, ushort vid, ushort pid) =>
        vid == 0x3837 && !device.IsStale && device.Dpi >= 200 && FreshScan(device.DpiCapturedAt) &&
        VendorProtocol.ModernMouseProfiles.TryGetValue((device.ConfirmedModel ?? "").Trim(), out var profile) &&
        (pid == profile.Wired || profile.Receivers.Contains(pid)) && device.Dpi <= profile.MaxDpi;

    public bool Supports(DeviceInfo device) => Identity(device,out _,out ushort vid,out ushort pid)&&
        (DpiProfiles.Native(vid,pid)!=null||ReadOnlyScan(device,vid,pid)||ReadOnlyRapoo(device)||
         ModernMhub(device,vid,pid,out _)||MchoseModernScan(device,vid,pid));
    public void Invalidate(string instanceId)
    {
        instanceId??="";
        lock(latest){latest.Remove(instanceId);generations[instanceId]=generations.GetValueOrDefault(instanceId)+1;}
    }

    private static DpiSnapshot ScanFallback(DeviceInfo device, ushort vid, ushort pid, string note)
    {
        var profile = new DpiProfile(vid, pid, 0, 0, (device.ConfirmedModel ?? device.Name ?? "").Trim(),
            DpiFamily.MchoseReadOnly, WriteApproved: false);
        return new DpiSnapshot(profile, 0, new[] { new DpiStage(device.Dpi, device.Dpi) }, "scan-fallback",
            50, 50000, 1, false, note, instanceId: device.Id, connectionKey: "scan-fallback",
            capturedAt: device.DpiCapturedAt);
    }

    public Task<DpiSnapshot> ReadAsync(DeviceInfo device,CancellationToken cancellationToken=default)
    {
        if(!Identity(device,out string instance,out ushort vid,out ushort pid)||
            DpiProfiles.Native(vid,pid)==null&&!ReadOnlyScan(device,vid,pid)&&!ReadOnlyRapoo(device)&&
            !ModernMhub(device,vid,pid,out _)&&!MchoseModernScan(device,vid,pid))
            throw new InvalidOperationException("此设备或连接方式尚未适配 DPI");
        if(DpiProfiles.Native(vid,pid)==null&&ModernMhub(device,vid,pid,out string modernProduct))return Run(device,instance,vid,pid,guard=>
        {
            try
            {
                var result = backend.ReadModern(instance,modernProduct,vid,pid,guard);
                if (device.IsStale || !string.Equals(device.ConfirmedModel?.Trim(), modernProduct, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("鼠标型号已变化，请重新扫描");
                return result;
            }
            catch (Exception error) when (error is IOException or InvalidDataException or TimeoutException or
                                              InvalidOperationException or NotSupportedException or ArgumentException)
            {
                if (string.Equals(device.ConfirmedModel?.Trim(), modernProduct, StringComparison.OrdinalIgnoreCase) &&
                    MchoseModernScan(device,vid,pid) && device.Connected && device.RecognitionEnabled && !safeMode())
                    return ScanFallback(device,vid,pid,"实时 DPI 档位读取失败，显示最近一次扫描读数；未更改设备设置");
                throw;
            }
        },cancellationToken);
        if(DpiProfiles.Native(vid,pid)==null)return Run(device,instance,vid,pid,guard=>
        {
            guard();
            if (ReadOnlyRapoo(device) && device.DpiSettings is { CurrentY: int y } status)
                return new DpiSnapshot(new(vid,pid,0,0,device.Name,DpiFamily.RapooStatus,WriteApproved:false),
                    0,[new(status.Values[0],y)],"current-only",1,45000,1,false,
                    "设备状态通知提供的当前 X/Y DPI",instanceId:instance,connectionKey:"scan-only",capturedAt:device.DpiCapturedAt);
            if(!ReadOnlyScan(device,vid,pid))throw new InvalidOperationException("最近扫描未提供有效的只读 DPI");
            int value=device.Dpi;var capturedAt=device.DpiCapturedAt;
            var family = ZeroRainyProtocol.FindBitMouse(vid, pid) != null ? DpiFamily.BitMouseReadOnly : DpiFamily.MchoseReadOnly;
            return new DpiSnapshot(new DpiProfile(vid,pid,0,0,device.Name,family,WriteApproved:false),
                0,new[]{new DpiStage(value,value)},"current-only",50,ScanMaximum(vid, pid),1,false,
                "电量扫描提供的只读 DPI；尚未取得可修改的档位配置",instanceId:instance,
                connectionKey:"scan-only",capturedAt:capturedAt);
        },cancellationToken);
        string expectedModel = device.ConfirmedModel;
        return Run(device, instance, vid, pid, guard =>
        {
            var state = backend.Read(instance, vid, pid, guard);
            if (state.Family == DpiFamily.VkM3Lite && (state.Model != expectedModel || device.ConfirmedModel != expectedModel))
                throw new IOException("接收器背后的鼠标型号已变化，请重新扫描");
            return state;
        }, cancellationToken);
    }
    public Task<DpiSnapshot> ApplyAsync(DpiSnapshot before,int stage,int? value,CancellationToken cancellationToken=default)
    {
        DeviceInfo device;
        lock(latest)
        {
            if(before==null||!latest.TryGetValue(before.InstanceId,out var saved)||!ReferenceEquals(saved.Snapshot,before))
                throw new InvalidOperationException("DPI 读数已失效，请重新读取");
            device=saved.Device;
        }
        if(DateTimeOffset.UtcNow-before.CapturedAt>TimeSpan.FromSeconds(90))throw new InvalidOperationException("DPI 读数已过期，请重新读取");
        before.Target(stage,value);
        return Run(device,before.InstanceId,before.Profile.Vid,before.Profile.Pid,
            guard=>backend.Apply(before,stage,value,guard),cancellationToken,before);
    }
    private async Task<DpiSnapshot> Run(DeviceInfo device,string instance,ushort vid,ushort pid,
        Func<Action,DpiSnapshot> operation,CancellationToken cancellationToken,DpiSnapshot required=null)
    {
        var stop=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);var token=stop.Token;
        var prefs=preferences();int policyGeneration=prefs?.Generation??0;
        long generation=0;
        string[] keys=DevicePreferences.Keys(device).Append($"hid-{vid:X4}-{pid:X4}").ToArray();
        void Guard()
        {
            token.ThrowIfCancellationRequested();
            lock(latest)if(generations.GetValueOrDefault(instance)!=generation)
                throw new InvalidOperationException("DPI 操作已失效，请重新读取");
            if(safeMode()||!device.Connected||!device.RecognitionEnabled||device.Id!=instance||
                !MatchesLiveModel(device,vid,pid) ||
                (required?.Family == DpiFamily.ModernMhub && (device.IsStale ||
                    !string.Equals(required.Model, device.ConfirmedModel?.Trim(), StringComparison.OrdinalIgnoreCase))) ||
                (required?.Family == DpiFamily.VkM3Lite && required.Model != device.ConfirmedModel) ||
                preferences()!=prefs||(prefs?.Generation??0)!=policyGeneration||!(prefs?.CanRead(keys)??true))
                throw new InvalidOperationException("设备连接或识别设置已变化，DPI 操作已停止");
        }
        Task<DpiSnapshot> worker;
        lock(pendingGate)
        {
            if(pending.TryGetValue(instance,out var old)&&!old.IsCompleted)
            {stop.Dispose();throw new InvalidOperationException("上一项 DPI 通信尚未结束，请稍后重新读取");}
            foreach(string key in pending.Where(p=>p.Value.IsCompleted).Select(p=>p.Key).ToArray())pending.Remove(key);
            if(pending.Count>=4){stop.Dispose();throw new InvalidOperationException("DPI 通信正在等待，请稍后重新读取");}
            lock(latest)
            {
                if(required!=null&&(!latest.TryGetValue(instance,out var saved)||!ReferenceEquals(saved.Snapshot,required)))
                {stop.Dispose();throw new InvalidOperationException("DPI 读数已失效，请重新读取");}
                generation=generations.GetValueOrDefault(instance)+1;generations[instance]=generation;
                latest.Remove(instance);
            }
            worker=Task.Factory.StartNew(()=>{Guard();var result=operation(Guard);Guard();return result;},
                CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
            pending[instance]=worker;
        }
        _=worker.ContinueWith(done=>
        {
            _=done.Exception;
            lock(pendingGate)if(pending.TryGetValue(instance,out var current)&&ReferenceEquals(current,worker))pending.Remove(instance);
            stop.Dispose();
        },CancellationToken.None,TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
        try
        {
            if(await Task.WhenAny(worker,Task.Delay(timeoutMs,cancellationToken)).ConfigureAwait(false)!=worker)
            {
                try {stop.Cancel();}catch(ObjectDisposedException) { }
                throw new TimeoutException("DPI 通信超时或已取消；未确认设置，请稍后重新读取");
            }
            var result=await worker.ConfigureAwait(false);
            Guard();
            lock(latest)
            {
                if(generations.GetValueOrDefault(instance)!=generation)throw new InvalidOperationException("DPI 结果已失效，请重新读取");
                latest[instance]=(device,result);
            }
            return result;
        }
        catch
        {
            lock(latest)if(generations.GetValueOrDefault(instance)==generation)latest.Remove(instance);
            throw;
        }
    }
}
