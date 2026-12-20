using System.IO;
using MouseDock.Services.Detection;
using MouseDock.Services;
using MouseDock.Models;
using State = MouseDock.Services.Detection.ReferenceBatteryProtocol.State;
internal static class ModernMouseRegression
{
    private sealed class Link : ReferenceBatteryProtocol.ILink
    {
        public long Now{get;private set;}public int Writes;public Queue<byte[]> Input=new();public Func<int,byte[][]> Reply=_=>Array.Empty<byte[]>();
        public byte[]? Read(int timeout){Now+=Math.Max(1,timeout);return Input.Count>0?Input.Dequeue():null;}
        public Func<byte[],byte[][]>? ReplyTo;
        public bool Write(byte[] tx,int timeout){Writes++;foreach(var frame in ReplyTo?.Invoke(tx) ?? Reply(Writes))Input.Enqueue(frame);return true;}
        public bool SetFeature(byte[] b)=>throw new Exception();public byte[] GetFeature(byte id,int n)=>throw new Exception();
        public void Delay(int ms){Now+=ms;}
    }
    private static byte[] Frame(ushort pid,int level,int ch)
    {
        var r=new byte[64];r[0]=0x4D;r[1]=1;r[2]=1;r[3]=14;r[5]=9;r[8]=0x37;r[9]=0x38;r[10]=(byte)pid;r[11]=(byte)(pid>>8);r[18]=2;r[19]=(byte)ch;r[20]=(byte)level;CheckSum(r);return r;
    }
    private static void CheckSum(byte[] r){byte c=0;for(int i=2;i<8+r[3];i++)c^=r[i];r[8+r[3]]=c;}

    private static Link DpiLink(ushort pid, bool separateAxes = false, bool ignoreSelection = false, int maxDpi = 42000, int? custom = null, bool corruptNeighbor = false, bool wiredReply = false)
    {
        byte[] data = [0, 0, 6, 2, separateAxes ? (byte)1 : (byte)0, 0x90, 1, 0x20, 3,
            0x40, 6, 0x80, 12, 0, 25, (byte)maxDpi, (byte)(maxDpi >> 8)];
        return new Link
        {
            ReplyTo = request => (request[4] | request[5] << 8) switch
            {
                0x0900 => [IdentityReply()],
                0x0002 => [ModernMouseDpi.BuildRequest(2, new byte[9])],
                0x0003 => [ModernMouseDpi.BuildRequest(3, data)],
                0x0103 => Select(request),
                _ => throw new InvalidOperationException("Unexpected DPI request")
            }
        };

        byte[] IdentityReply()
        {
            var reply = Frame(pid, 76, 0);
            if (wiredReply) { reply[18] = 1; CheckSum(reply); }
            return reply;
        }
        byte[][] Select(byte[] request)
        {
            byte[] wanted = data[5..];
            if (custom is int value)
            {
                wanted[4] = (byte)value;
                wanted[5] = (byte)(value >> 8);
            }
            if (!ModernMouseDpi.TryPayload(request, 0x0103, 17, out var payload) ||
                payload[0] != 0 || payload[1] != 0 || payload[2] != 0 || payload[3] != 6 ||
                !payload[5..17].SequenceEqual(wanted))
                throw new InvalidOperationException("Selecting a slot must preserve the DPI table");
            if (!ignoreSelection)
            {
                data[3] = payload[4];
                payload[5..17].CopyTo(data.AsSpan(5));
                if (corruptNeighbor) data[5]++;
            }
            return [ModernMouseDpi.BuildRequest(0x0103, [0])];
        }
    }
    // Voltide #64 公开的 2.4G 满电实机回复。保留原始校验字节，不用待测编码器构造正例。
    private static byte[] V7Full()
    {
        var frame = new byte[64];
        Convert.FromHexString("4D0101100009000037383E400300005000000102640000005D").CopyTo(frame, 0);
        return frame;
    }

    private static void VerifyV7Wireless(Action<bool, string> check)
    {
        const string name = "MCHOSE V7 Pro";
        // 除原样满电帧外均为合成变体。链路 01 在此固件上并不等于 USB 直连。
        foreach (var (charge, level, expected) in new[] { (0, 42, State.Online), (1, 63, State.Charging),
            (0, 100, State.Online), (2, 100, State.Full) })
        {
            var frame = V7Full();
            frame[19] = (byte)charge;
            frame[20] = (byte)level;
            CheckSum(frame);
            check(VendorProtocol.TryModernScopedFrame(frame, name, out int percent, out var state, 2) &&
                percent == level && state == expected, "V7 Pro keeps online, charging and full distinct");
        }

        foreach (var (offset, value) in new[] { (5, 8), (8, 0), (10, 0x29), (18, 0), (18, 3), (19, 3),
            (20, 99), (20, 101), (25, 1), (63, 1) })
        {
            var bad = V7Full();
            bad[offset] = (byte)value;
            CheckSum(bad);
            check(!VendorProtocol.TryModernScopedFrame(bad, name, out _, out _, 2), $"invalid V7 Pro field {offset}");
        }
        var invalid = V7Full();
        invalid[24] ^= 1;
        check(!VendorProtocol.TryModernScopedFrame(invalid, name, out _, out _, 2) &&
            !VendorProtocol.TryModernScopedFrame(V7Full(), name, out _, out _, 1) &&
            !VendorProtocol.TryModernScopedFrame(V7Full(), name, out _, out _) &&
            !VendorProtocol.TryModernScopedFrame(V7Full(), "MCHOSE G3 V3", out _, out _, 2),
            "V7 Pro full exception requires receiver scope, exact product, body and checksum");
        var zero = V7Full();
        zero[19] = zero[20] = 0;
        CheckSum(zero);
        check(!VendorProtocol.TryModernScopedFrame(zero, name, out _, out _, 2) &&
            VendorProtocol.TryModernScopedFrame(zero, name, out int wired, out _, 1) && wired == 0,
            "link 01 cannot turn a wireless disconnect marker into a wired zero");
        var g3 = V7Full();
        g3[10] = 0x29;
        g3[19] = 0;
        CheckSum(g3);
        check(!VendorProtocol.TryModernScopedFrame(g3, "MCHOSE G3 V3", out _, out _, 2),
            "101D G3 V3 cannot inherit the V7 Pro link exception");

        byte[] busy = ModernMouseDpi.BuildRequest(0x0900, [0xFF]);
        var link = new Link { Reply = n => n is 1 or 3 ? [busy] : [V7Full()] };
        var trace = new BatteryReplay.Trace();
        var result = VendorProtocol.ReadModernMouseExchange(link, name, 2, trace);
        check(result is { Level: 100, Charging: false, Status: State.Full } && link.Writes == 4 &&
            link.Now >= 460 && link.Now < 3000, "busy retries still require two fresh replies within deadline");
        var collection = new BatteryReplay.Collection("v7", 2, 0x3837, 0x101D, name, 0xFF01, 1, 64, 64, 64,
            false, true, InterfaceLabel: "MI_02", ReportIds: "IN[4D] OUT[4D] FEATURE[4D]");
        var query = new BatteryReplay.Query("v7", 2, "MchoseModern", "Full", name, 10, trace.Snapshot());
        check(BatteryReplay.Replay(query, [collection]) is { Percent: 100, Status: "Full", Charging: false } &&
            query.Samples.Where(s => s.Stage == "battery-response").All(s =>
                Convert.FromHexString(s.Hex!).AsSpan(12, 6).SequenceEqual(new byte[6])),
            "sanitized V7 Pro replies retain protocol length and full state without firmware fields");
        check(BatteryReplay.Replay(query with { Status = "Online" }, [collection]).Percent == null &&
            BatteryReplay.Replay(query, [collection with { Pid = 0x403E }]).Percent == null,
            "a different status or transport cannot replay the full reading");
        link = new() { Reply = _ => [busy] };
        check(VendorProtocol.ReadModernMouseExchange(link, name, 2).Level < 0 && link.Writes == 3 && link.Now < 1100,
            "a persistently busy receiver is bounded and cannot identify a mouse");
        link = new() { Reply = n => n == 1 ? [V7Full()] : [] };
        trace = new();
        check(VendorProtocol.ReadModernMouseExchange(link, name, 2, trace).Level < 0 && link.Writes == 2 &&
            trace.Snapshot().Last().Stage == "battery-deadline",
            "a single 101D full response cannot confirm the mouse");
        link = new() { Reply = _ => [busy] };
        check(VendorProtocol.ReadModernMouseExchange(link, "MCHOSE G3 S", 2).Level < 0 && link.Writes == 1,
            "no retry on other models");
        busy[9] ^= 1;
        link = new() { Reply = _ => [busy] };
        trace = new();
        check(VendorProtocol.ReadModernMouseExchange(link, name, 2, trace).Level < 0 && link.Writes == 1 &&
            trace.Snapshot().Last() is { Stage: "battery-response-invalid", Hex: null },
            "no retry or capture of unverified input on invalid busy checksum");
    }

    private static void VerifyV7Discovery(Action<bool, string> check)
    {
        // 用户旧诊断只提供 V7 Pro 的描述符。其他设备和普通电量、DPI 回包为模拟。
        const string name = "MCHOSE V7 Pro";
        InstanceScope.BeginScan();
        string instance = InstanceScope.Register("v7-main", [(@"USB\VID_3837&PID_101D\TEST", "usbccgp")]);
        InstanceScope.Register("v7-aux", [(@"USB\VID_3837&PID_101D\TEST", "usbccgp")]);
        var bucket = new HidDiscovery.Bucket { Vid = 0x3837, Pid = 0x101D, Product = name,
            Kind = DeviceKind.Mouse, InstanceId = instance };
        var buckets = new Dictionary<string, HidDiscovery.Bucket> { [instance] = bucket };
        List<HidDiscovery.VendorCollectionInfo> channels =
        [
            new() { Path = "v7-main", Vid = 0x3837, Pid = 0x101D, Product = name, UsagePage = 0xFF01, Usage = 1,
                Input = 64, Output = 64, Feature = 64 },
            new() { Path = "v7-aux", Vid = 0x3837, Pid = 0x101D, Product = name, UsagePage = 0xFF60, Usage = 0x61,
                Input = 65, Output = 65 }
        ];
        int calls = 0;
        ReferenceBatteryProtocol.Reading Query(string path, ushort vid, ushort pid, string product)
        {
            calls++;
            check(product == name && path == "v7-main" && InstanceScope.Current == instance, "V7 Pro only selects MI_02");
            var link = DpiLink(0x403E);
            return VendorProtocol.ReadModernMouseExchange(link, name, 2) with { Dpi = ModernMouseDpi.ReadSettings(link, null) };
        }
        HidDiscovery.QueryScopedModernMouse(buckets, channels, false, null, Query);
        check(calls == 1 && bucket.ToDevice() is { ConfirmedModel: name, Level: 76, Dpi: 1600, PeripheralConfirmed: true },
            "diagnostic descriptor routes to battery and DPI");
        string a7 = InstanceScope.Register("a7", [(@"USB\VID_3837&PID_100A\A7", "usbccgp")]);
        string v98 = InstanceScope.Register("v98", [(@"USB\VID_320F&PID_5088\V98", "usbccgp")]);
        buckets[a7] = new() { Vid = 0x3837, Pid = 0x100A, Product = "MCHOSE A7 V2 Pro",
            Kind = DeviceKind.Mouse, InstanceId = a7, Battery = 83 };
        buckets[v98] = new() { Vid = 0x320F, Pid = 0x5088, Product = "VGN V98 PRO 2.4G Dongle",
            Kind = DeviceKind.Keyboard, InstanceId = v98, Battery = 56 };
        channels.Add(new() { Path = "a7", Vid = 0x3837, Pid = 0x100A, Product = buckets[a7].Product,
            UsagePage = 0xFF01, Usage = 1, Input = 65, Output = 65, Feature = 65 });
        channels.Add(new() { Path = "v98", Vid = 0x320F, Pid = 0x5088, Product = buckets[v98].Product,
            UsagePage = 0xFF1C, Usage = 0x92, Input = 65, Output = 65 });
        var link = new Link { Reply = _ => [V7Full()] };
        buckets[v98].ExtraRoute = ExtraDeviceRoutes.Primary(0x320F, 0x5088, buckets[v98].Product);
        check(buckets[v98].ExtraRoute?.Kind == DeviceKind.Keyboard &&
            ExtraDeviceRoutes.Primary(0x3837, 0x101D, name) == null, "V98 and V7 use independent routes");
        var legacy = buckets.Where(p => p.Value.ExtraRoute == null).ToDictionary();
        HidDiscovery.QueryScopedModernMouse(legacy, channels, false, null, (path, _, _, product) =>
        {
            check(path == "v7-main" && InstanceScope.Current == instance && product == name, "isolated V7 Pro path");
            return VendorProtocol.ReadModernMouseExchange(link, product, 2);
        });
        var devices = new AutoDetectSource().UpdateFromDetection(buckets.Values.Select(b => b.ToDevice()).OfType<DetectedDevice>().ToList());
        check(devices.Any(d => d.Connected && d.ConfirmedModel == name && d.Level == 100 && !d.Charging && d.ChargeFull &&
            d.PeripheralConfirmed && d.Transport == "2.4G"), "V7 Pro 101D full response missing from device list");
        check(devices.Count == 3 && devices.Any(d => d.Kind == DeviceKind.Mouse && d.Level == 83) &&
            devices.Any(d => d.Kind == DeviceKind.Keyboard && d.Level == 56) && link.Writes == 2,
            "V7 Pro, A7 V2 Pro and V98 Pro coexist without merging or transferring readings");
        HidDiscovery.QueryScopedModernMouse(legacy, channels, false, null, (_, _, _, product) =>
            VendorProtocol.ReadModernMouseExchange(new Link(), product, 2));
        check(bucket.ToDevice() == null && !bucket.ChargeFull && bucket.Battery == -1 && bucket.DpiSettings == null &&
            buckets[a7].Battery == 83 && buckets[v98].Battery == 56,
            "a silent receiver cannot keep the last full reading or remove other devices");
        HidDiscovery.QueryScopedModernMouse(buckets, channels, true, null, Query);
        check(calls == 1 && bucket.ToDevice() == null && bucket.DpiSettings == null && !bucket.ChargeFull,
            "safe mode cannot retain a mouse, charge or DPI");
        InstanceScope.Register("v7-main", [(@"BTHENUM\TEST", ""), (@"USB\VID_3837&PID_101D\TEST", "usbccgp")]);
        HidDiscovery.QueryScopedModernMouse(buckets, channels, false, null, Query);
        check(calls == 1 && bucket.ToDevice() == null, "no Bluetooth fallback");
    }

    // MHUB 4D 实时读取：0900 身份握手 + 0002/0003 档位表；写入必须被拒绝。
    private sealed class ModernBackend : IDpiBackend
    {
        public int Reads, Applies; public string Product = "MCHOSE V7 Pro"; public ushort Pid = 0x101D;
        public Func<Link>? Link;
        public DpiSnapshot Read(string instance, ushort vid, ushort pid, Action guard) => throw new InvalidOperationException("不应走 CompX 读取");
        public DpiSnapshot Apply(DpiSnapshot before, int stage, int? value, Action guard) { Applies++; throw new InvalidOperationException("只读"); }
        public DpiSnapshot ReadModern(string instance, string product, ushort vid, ushort pid, Action guard)
        {
            Reads++; guard();
            var profile = VendorProtocol.ModernMouseProfiles[product];
            var state = ModernMouseDpi.ReadCurrent(Link!(), product, pid == profile.Wired ? (byte)1 : (byte)2, profile.MaxDpi, product);
            if (state == null) throw new InvalidDataException("MHUB 未返回有效的 DPI 档位表");
            return new DpiSnapshot(new DpiProfile(vid, pid, 0xFF01, 1, product, DpiFamily.ModernMhub, WriteApproved: false),
                state.Index, Enumerable.Range(0, state.Count).Select(i => new DpiStage(state.Values[i], state.Values[i])).ToArray(),
                "fixture", 200, profile.MaxDpi, 1, !state.SeparateAxes && state.Count > 1, "只读").Bind(instance, "fixture");
        }
    }

    private static void VerifyModernEditor(Action<bool, string> check)
    {
        bool Fails(Func<DpiSnapshot> action) { try { action(); return false; } catch (Exception) { return true; } }
        bool FailsRead(Func<Task<DpiSnapshot>> action) { try { action().GetAwaiter().GetResult(); return false; } catch (Exception) { return true; } }
        var backend = new ModernBackend { Link = () => DpiLink(0x403E) };
        var service = new DpiService(backend, () => false, () => null, 2000);
        var device = new DeviceInfo { Id = "instance-mhub", Detail = "3837:101D", Kind = DeviceKind.Mouse,
            Name = "MCHOSE V7 Pro", ConfirmedModel = "MCHOSE V7 Pro", PeripheralConfirmed = true,
            DpiSettings = new(0, 2, 6, false, [400, 800, 1600, 3200, 6400, 42000], Identity: "MCHOSE V7 Pro") };
        check(service.Supports(device), "MHUB 确认型号后开放 DPI 窗口");
        var snapshot = service.ReadAsync(device).GetAwaiter().GetResult();
        check(backend.Reads == 1 && snapshot.Family == DpiFamily.ModernMhub && snapshot.Active == 2 &&
            snapshot.Stages.Select(s => s.X).SequenceEqual([400, 800, 1600, 3200, 6400, 42000]) && !snapshot.Writable &&
            snapshot.Maximum == 42000 && snapshot.Active == 2 && !snapshot.ScanOnly && !snapshot.CurrentOnly &&
            snapshot.Note.Contains("只读"), "MHUB 读取档位表为实时只读快照");
        check(Fails(() => snapshot.Target(3, null)) && Fails(() => snapshot.Target(3, 1600)) && backend.Applies == 0,
            "MHUB 只读快照不能切档或写值");
        var stale = new DeviceInfo { Id = "instance-mhub", Detail = "3837:101D", Kind = DeviceKind.Mouse,
            Name = "MCHOSE V7 Pro", ConfirmedModel = "MCHOSE V7 Pro", IsStale = true,
            DpiSettings = device.DpiSettings };
        var unnamed = new DeviceInfo { Id = "instance-mhub", Detail = "3837:101D", Kind = DeviceKind.Mouse,
            Name = "Mouse", ConfirmedModel = "Some Other Mouse", DpiSettings = device.DpiSettings };
        var wrongPid = new DeviceInfo { Id = "instance-mhub", Detail = "3837:1016", Kind = DeviceKind.Mouse,
            Name = "MCHOSE V7 Pro", ConfirmedModel = "MCHOSE V7 Pro", DpiSettings = device.DpiSettings };
        var noTable = new DeviceInfo { Id = "instance-mhub", Detail = "3837:101D", Kind = DeviceKind.Mouse,
            Name = "MCHOSE V7 Pro", ConfirmedModel = "MCHOSE V7 Pro" };
        var otherIdentity = new DeviceInfo { Id = "instance-mhub", Detail = "3837:101D", Kind = DeviceKind.Mouse,
            Name = "MCHOSE G3 V3", ConfirmedModel = "MCHOSE G3 V3",
            DpiSettings = new(0, 0, 6, false, [400, 800, 1600, 3200, 6400, 18000], Identity: "MCHOSE V7 Pro") };
        check(!service.Supports(stale) && !service.Supports(unnamed) && !service.Supports(wrongPid) &&
            !service.Supports(noTable) && !service.Supports(otherIdentity), "MHUB 需要同型号身份证据与精确接收器");
        var silent = new DpiService(new ModernBackend { Link = () => new Link() }, () => false, () => null, 2000);
        check(FailsRead(() => silent.ReadAsync(device)), "MHUB 无回应时读取失败而非沿用旧值");

        // ReadCurrent 的端到端帧序列：0900 x2，随后 0002、0003；拒绝无身份证据、坏校验和、断开标记与超范围表。
        var link = DpiLink(0x403E);
        var current = ModernMouseDpi.ReadCurrent(link, "MCHOSE V7 Pro", 2, 42000, "MCHOSE V7 Pro");
        check(current is { Index: 2, Count: 6 } && current.Values[current.Index] == 1600 && link.Writes == 4,
            "MHUB 实时读取先身份握手再读档位表");
        var over = DpiLink(0x403E, maxDpi: 42001);
        check(ModernMouseDpi.ReadCurrent(over, "MCHOSE V7 Pro", 2, 42000, "MCHOSE V7 Pro") == null && over.Writes == 4,
            "MHUB 超范围档位表被拒绝");
        var wrongModel = DpiLink(0x4029);
        // DpiLink 的 0002/0003 应答不受手机型影响；身份不符时电量握手已失败，DPI 阶段不会发出。
        check(ModernMouseDpi.ReadCurrent(wrongModel, "MCHOSE V7 Pro", 2, 42000, "MCHOSE V7 Pro") == null &&
            wrongModel.Writes == 1, "MHUB 身份不符时不发 DPI 查询");
        var oneShot = new Link { ReplyTo = r => (r[4] | r[5] << 8) == 0x0900 ? [Frame(0x403E, 76, 0)] : [] };
        check(ModernMouseDpi.ReadCurrent(oneShot, "MCHOSE V7 Pro", 2, 42000, "MCHOSE V7 Pro") == null && oneShot.Writes is 2 or 3,
            "MHUB 单次身份回包不足以读取 DPI");
        var wired = new Link { Reply = _ => [V7Full()] };
        check(ModernMouseDpi.ReadCurrent(wired, "MCHOSE V7 Pro", 1, 42000, "MCHOSE V7 Pro") == null && wired.Writes == 1,
            "V7 Pro 的 01 无线在线编码不能当作有线身份");
        var disconnected = new Link { ReplyTo = r => (r[4] | r[5] << 8) == 0x0900 ?
            [Frame(0x403E, 0, 0)] : DpiLink(0x403E).ReplyTo(r) };
        check(ModernMouseDpi.ReadCurrent(disconnected, "MCHOSE V7 Pro", 2, 42000, "MCHOSE V7 Pro") == null &&
            disconnected.Writes == 1, "MHUB 无线断开占位帧不能进入 DPI 读取");
        var noDrain = new Link
        {
            Input = new Queue<byte[]>(Enumerable.Repeat(new byte[64], 24)),
            ReplyTo = DpiLink(0x403E).ReplyTo
        };
        // 24 个旧输入会被身份握手的第二轮排空，剩余预算 23，仍可读取档位表。
        check(ModernMouseDpi.ReadCurrent(noDrain, "MCHOSE V7 Pro", 2, 42000, "MCHOSE V7 Pro") is { Index: 2 },
            "MHUB 旧输入在握手阶段排空后仍可读取");
        var split = ModernMouseDpi.ReadCurrent(DpiLink(0x403E, separateAxes: true), "MCHOSE V7 Pro", 2, 42000, "MCHOSE V7 Pro");
        check(split is { SeparateAxes: true }, "MHUB X/Y 独立配置可读但不可切档");
        check(ModernMouseDpi.CommandOf(ModernMouseDpi.BuildRequest(0x0103, new byte[17])) == 0x0103 &&
            ModernMouseDpi.CommandOf(new byte[64]) == 0, "MHUB 命令字解析");
    }

    private static void VerifyA7V3ProFallback(Action<bool, string> check)
    {
        var backend = new ModernBackend { Link = () => new Link() };
        var service = new DpiService(backend, () => false, () => null, 2000);
        var device = new DeviceInfo
        {
            Id = "instance-a7v3pro", Detail = "3837:1018", Kind = DeviceKind.Mouse,
            Name = "MCHOSE A7 V3 Pro", ConfirmedModel = "MCHOSE A7 V3 Pro",
            PeripheralConfirmed = true, Connected = true, RecognitionEnabled = true,
            Dpi = 1600, DpiCapturedAt = DateTimeOffset.UtcNow,
            DpiSettings = new(0, 2, 6, false, [800, 800, 1600, 3200, 6400, 42000], Identity: "MCHOSE A7 V3 Pro")
        };
        check(service.Supports(device), "A7 V3 Pro keeps a DPI entry when the live stage table is unavailable");
        var snapshot = service.ReadAsync(device).GetAwaiter().GetResult();
        check(snapshot.Family == DpiFamily.MchoseReadOnly && snapshot.CurrentOnly && !snapshot.Writable &&
            snapshot.Current.X == 1600 && snapshot.Note.Contains("最近一次扫描") && backend.Reads == 1,
            "A7 V3 Pro falls back to a disclosed fresh scan reading instead of an empty DPI editor");
        device.DpiSettings = null;
        device.Dpi = -1;
        device.PeripheralConfirmed = false;
        check(service.Supports(device), "A7 with a confirmed model can retry when the scan missed its table");
        device.ConfirmedModel = "";
        check(!service.Supports(device), "An editable label alone cannot enable A7");
        var stale = new DeviceInfo
        {
            Id = "instance-a7v3pro", Detail = "3837:1018", Kind = DeviceKind.Mouse,
            Name = "MCHOSE A7 V3 Pro", ConfirmedModel = "MCHOSE A7 V3 Pro",
            Connected = true, RecognitionEnabled = true, Dpi = 1600,
            DpiCapturedAt = DateTimeOffset.UtcNow.AddMinutes(-3)
        };
        check(!service.Supports(stale), "Expired A7 V3 Pro scan readings do not open the DPI editor");
    }

    internal static int Run()
    {
        int count=0;void Check(bool ok,string why){count++;if(!ok)throw new Exception(why);}
        VerifyA7V3ProFallback(Check);
        const int powerBudget = 200;
        foreach (int charging in new[] { 0, 1, 0 })
        {
            var rapid = new Link { Reply = _ => [Frame(0x4026, 39, charging)] };
            var fast = VendorProtocol.ReadModernMouseExchange(rapid, VendorProtocol.A7V3ProProduct,
                2, requireTransport: true, budgetMs: powerBudget);
            Check(rapid.Writes == 2 && rapid.Now <= powerBudget && fast.Level == 39 && fast.ChargingKnown &&
                fast.Charging == (charging == 1), "A7 power transition without a DPI request");
        }
        var timeout = new Link();
        Check(VendorProtocol.ReadModernMouseExchange(timeout, VendorProtocol.A7V3ProProduct,
            2, requireTransport: true, budgetMs: powerBudget).Level < 0 && timeout.Now <= powerBudget,
            "A7 fast query cannot wait for the regular timeout");
        var wrongTransport = new Link { Reply = _ => [Frame(0x4031, 39, 1)] };
        Check(VendorProtocol.ReadModernMouseExchange(wrongTransport, VendorProtocol.A7V3ProProduct,
            1, requireTransport: true, budgetMs: powerBudget).Level < 0, "Do not trust another A7 transport");
        foreach(var (name,p) in VendorProtocol.ModernMouseProfiles)
        {
            Check(DeviceRoutes.IsKnown(0x3837,p.Wired,name),"Wired exact model admitted");
            foreach(var receiver in p.Receivers)Check(VendorProtocol.IsScopedModernMouse(0x3837,receiver,name),"Official receiver admitted");
            Check(!VendorProtocol.IsScopedModernMouse(0x3837,p.Wired,name+" MAX"),"Suffix cannot expand model");
            for(int level=0;level<=100;level++)for(int ch=0;ch<2;ch++)
            {
                var raw=Frame(p.Wired,level,ch);
                if (p.RequireLink && level == 0) { raw[18] = 1; CheckSum(raw); }
                Check(VendorProtocol.TryModernScopedFrame(raw,name,out int value,out var status)&&value==level&&
                    status==(ch==1 ? State.Charging : State.Online),"Official percentage/charge fields");
            }
            var wrong=Frame(0x1018,76,0);Check(!VendorProtocol.TryModernScopedFrame(wrong,name,out _,out _),"Receiver ID is not paired model proof");
            wrong=Frame(p.Wired,101,0);Check(!VendorProtocol.TryModernScopedFrame(wrong,name,out _,out _),"Out of range");
            wrong=Frame(p.Wired,76,0);wrong[6]=1;CheckSum(wrong);Check(!VendorProtocol.TryModernScopedFrame(wrong,name,out _,out _),"Unexpected business status");
            wrong=Frame(p.Wired,76,0);wrong[7]=1;CheckSum(wrong);Check(!VendorProtocol.TryModernScopedFrame(wrong,name,out _,out _),"Unrelated sequence");
            wrong=Frame(p.Wired,76,0);wrong[20]^=1;Check(!VendorProtocol.TryModernScopedFrame(wrong,name,out _,out _),"Bad XOR");
            Check(!VendorProtocol.IsScopedModernChannel(0x3837,p.Wired,name,0xFF0B,0xC4,61,61,61),"Auxiliary61 collection not queried");
            var link=new Link{Reply=n=>new[]{VendorProtocol.BuildMchoseModernRequest(),Frame(p.Wired,n==1?35:76,0)}};
            Check(VendorProtocol.ReadModernMouseExchange(link,name).Level==76&&link.Writes==2,"Two fresh model-specific transactions");
            link=new Link{Reply=n=>n==1?new[]{Frame(p.Wired,76,0)}:Array.Empty<byte[]>()};
            Check(VendorProtocol.ReadModernMouseExchange(link,name).Level<0,"Missing second reply not promoted");
            var dpiLink = DpiLink(p.Wired, maxDpi: Math.Min(42000, p.MaxDpi));
            Check(VendorProtocol.ReadModernMouseExchange(dpiLink, name).Model == name,
                $"DPI fixture confirms exact model for {name}");
            var dpi = ModernMouseDpi.ReadSettings(dpiLink, null, maxDpi: p.MaxDpi, identity: name);
            Check(dpi is { Index: 2 } && dpi.Values[dpi.Index] == 1600, $"DPI read for {name}");
            var changed = ModernMouseDpi.ReadSettings(dpiLink, new(dpi!, 3), maxDpi: p.MaxDpi, identity: name);
            Check(changed is { Index: 3 } && changed.Values[3] == 3200, $"DPI write and readback for {name}");
        }
        (string Name, ushort Model, ushort Receiver, int Limit)[] modern =
        [
            ("MCHOSE V7 Pro", 0x403E, 0x101D, 42000), ("MCHOSE V7", 0x402A, 0x1016, 26000),
            ("MCHOSE G3 V3", 0x4029, 0x101D, 18000), ("MCHOSE G3 S", 0x4041, 0x101D, 18000)
        ];
        foreach (var (name, model, receiver, limit) in modern)
        {
            var p = VendorProtocol.ModernMouseProfiles[name];
            Check(p.Wired == model && p.RequireLink && p.MaxDpi == limit &&
                DeviceRoutes.Find(0x3837, model, name) is { Reader: "MchoseModernScoped", Transport: "有线" } &&
                DeviceRoutes.Find(0x3837, receiver, name) is { Reader: "MchoseModernScoped", Transport: "2.4G" } &&
                !VendorProtocol.IsScopedModernMouse(0x3837, receiver, "Wireless Receiver"), name + " route");
            Check(!VendorProtocol.TryModernScopedFrame(Frame(model, 0, 0), name, out _, out _, 2),
                "wireless disconnect marker cannot create a mouse");
            var switched = DpiLink(model, maxDpi: limit);
            var seen = ModernMouseDpi.ReadSettings(switched, null, maxDpi: limit, identity: name);
            Check(ModernMouseDpi.ReadSettings(switched, new(seen!, 1), maxDpi: limit, identity: "another model") == null &&
                switched.Writes == 4, "same DPI table on a different model cannot authorize a write");
            var over = DpiLink(model, maxDpi: limit + 1);
            Check(ModernMouseDpi.ReadSettings(over, null, maxDpi: limit) == null && over.Writes == 2,
                name + " invalid table is never selectable");
            foreach (var other in modern.Where(m => m.Model != model))
                Check(!VendorProtocol.TryModernScopedFrame(Frame(other.Model, 49, 0), name, out _, out _, 2),
                    "Shared receiver rejects another body");
            foreach (byte transport in new byte[] { 1, 2 })
            {
                for (int pct = transport == 1 ? 0 : 1; pct <= 100; pct++)
                {
                    var charging = Frame(model, pct, 1);
                    charging[18] = transport;
                    CheckSum(charging);
                    var measured = VendorProtocol.ReadModernMouseExchange(new Link { Reply = _ => [charging] }, name, transport);
                    Check(measured.ChargingKnown && measured.Charging && measured.Level == pct && !measured.IsBatteryEstimated,
                        name + " two charging replies preserve integer percentage");
                }
                var table = DpiLink(model, maxDpi: limit);
                var current = ModernMouseDpi.ReadSettings(table, null, maxDpi: limit, identity: name);
                foreach (int slot in new[] { 0, 1, 2, 3, 4, 5 })
                {
                    current = ModernMouseDpi.ReadSettings(table, new(current!, slot), maxDpi: limit, identity: name);
                    Check(current?.Index == slot && current.Values[slot] == new[] { 400, 800, 1600, 3200, 6400, limit }[slot],
                        name + " DPI stage and exact readback");
                }
                var packet = Frame(model, 47, 1);
                packet[18] = transport;
                packet[12] = 0xAB;
                CheckSum(packet);
                var link = new Link { Reply = _ => [packet] };
                var trace = new BatteryReplay.Trace();
                var sample = VendorProtocol.ReadModernMouseExchange(link, name, transport, trace);
                Check(sample is { Level: 47, Charging: true } && !VendorProtocol.TryModernScopedFrame(packet, name,
                    out _, out _, (byte)(3 - transport)), "transport matches physical path");
                var collection = new BatteryReplay.Collection("r", 7, 0x3837, transport == 2 ? receiver : model,
                    name, 0xFF01, 1, 64, 64, 64, false, true, InterfaceLabel: "MI_02", ReportIds: "IN[4D] OUT[4D] FEATURE[4D]");
                var query = new BatteryReplay.Query("r", 7, "MchoseModern", "Charging", name, 100, trace.Snapshot());
                Check(BatteryReplay.Replay(query, [collection]) is { Percent: 47, Charging: true } &&
                    trace.Snapshot().Where(x => x.Stage == "battery-response").All(x => Convert.FromHexString(x.Hex!)[12] == 0),
                    "replay verifies reduced packets without trusting the summary");
                Check(BatteryReplay.Replay(query, [collection with { ReportIds = "IN[4D] OUT[] FEATURE[]" }]).Percent == null &&
                    BatteryReplay.Replay(query with { Samples = query.Samples[..3] }, [collection]).Percent == null &&
                    BatteryReplay.Replay(query, [collection, collection with { Interface = 8 }]).Percent == null,
                    "incomplete or ambiguous report");
                packet[18] = 0;
                CheckSum(packet);
                Check(!VendorProtocol.TryModernScopedFrame(packet, name, out _, out _, transport), "offline link");
            }
        }
        VerifyV7Discovery(Check);
        VerifyV7Wireless(Check);
        VerifyModernEditor(Check);
        var split = DpiLink(0x4031, separateAxes: true);
        var splitState = ModernMouseDpi.ReadSettings(split, null);
        Check(splitState is { SeparateAxes: true } &&
            ModernMouseDpi.ReadSettings(split, new(splitState, 3)) == null && split.Writes == 4,
            "Separate axes are readable but do not write");
        var unconfirmed = DpiLink(0x4031, ignoreSelection: true);
        var before = ModernMouseDpi.ReadSettings(unconfirmed, null);
        Check(ModernMouseDpi.ReadSettings(unconfirmed, new(before!, 3)) == null,
            "Acknowledgement without changed readback does not confirm selection");
        var changedProfile = before! with { Profile = 1 };
        var fresh = DpiLink(0x4031);
        Check(ModernMouseDpi.ReadSettings(fresh, new(changedProfile, 3)) == null && fresh.Writes == 2,
            "Profile change prevents write");
        var wrongTable = before with { Values = [800, 800, 1600, 3200, 6400, 42000] };
        fresh = DpiLink(0x4031);
        Check(ModernMouseDpi.ReadSettings(fresh, new(wrongTable, 3)) == null && fresh.Writes == 2,
            "DPI table change prevents write");
        var invalid = ModernMouseDpi.BuildRequest(3, [0, 0, 1, 0, 0, 0x20, 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
        invalid[13] ^= 1;
        Check(ModernMouseDpi.ParseSettings(invalid, 0) == null, "DPI bad XOR");
        var display = new AutoDetectSource().UpdateFromDetection([new()
        {
            Id = "dpi", Name = "Mouse", Kind = DeviceKind.Mouse, Dpi = 1600, DpiSettings = before
        }]).Single();
        Check(display.DpiLabel == "1600 DPI" && display.CanChangeDpi, "DPI reaches bound device model");
        Check(!VendorProtocol.IsScopedModernMouse(0x3837,0x1018,"USB Receiver"),
            "Generic receiver cannot enter the name-specific modern mouse reader");
        Check(VendorProtocol.IsScopedModernChannel(0x3837,0x1018,"MCHOSE K5 Ultra",0xFF01,1,64,64,0),
            "K5 Ultra Output/Input collection does not require Feature");
        Check(!VendorProtocol.IsScopedModernChannel(0x3837,0x1018,"MCHOSE K5 Pro",0xFF01,1,64,64,0),
            "Other receivers retain their collection constraints");
        Check(VendorProtocol.AllowsModernReport(new HashSet<byte> { 0x4D, 0x4E }, 2, true) &&
            !VendorProtocol.AllowsModernReport(new HashSet<byte> { 0x4D, 0x4E }, 2, false) &&
            !VendorProtocol.AllowsModernReport(new HashSet<byte> { 0 }, 1, true),
            "K5 Ultra accepts 4D alongside another ID but never guesses 4D");
        const string a7V3Pro = "MCHOSE A7 V3 Pro";
        {
            var collection = new DpiChannel("instance-a7", @"\\?\hid#vid_3837&pid_1018&mi_02&col02#test",
                0x3837, 0x1018, 2, new(0xFF01, 1, 64, 64, 64,
                    new HashSet<byte> { 0x11, 0x13, 0x4D }, new HashSet<byte> { 0x13, 0x4D },
                    new HashSet<byte>(), new Dictionary<byte, int>()));
            var connection = WindowsDpiBackend.ModernConnection(collection, a7V3Pro);
            Check(connection.Main == connection.Output && connection.Output == collection && connection.Profile.WriteApproved,
                "A7 V3 Pro uses the same verified channel for 4D input and output");
            var a7Link = DpiLink(0x4026);
            var a7Table = WindowsDpiBackend.ExchangeModern(connection.Profile, a7Link, null!, -1);
            Check(a7Table.Index == 2 && a7Table.Values[2] == 1600 && a7Link.Writes == 4, "4026 wireless live table");
            foreach (int value in new[] { 200, 1234, 42000 })
            {
                var custom = DpiLink(0x4026, custom: value);
                var edited = WindowsDpiBackend.ExchangeModern(connection.Profile, custom, a7Table, 2, value);
                Check(edited.Index == 2 && edited.Values.SequenceEqual(new[] { 400, 800, value, 3200, 6400, 42000 }) &&
                    a7Table.Values[2] == 1600, "Custom A7 changes only the active slot and keeps the original snapshot");
            }
            foreach (var badEdit in new[] { (199, 2), (42001, 2), (1200, 1) })
            {
                var bad = DpiLink(0x4026);
                bool rejected = false;
                try { WindowsDpiBackend.ExchangeModern(connection.Profile, bad, a7Table, badEdit.Item2, badEdit.Item1); }
                catch (InvalidOperationException) { rejected = true; }
                Check(rejected && bad.Writes == 0, "Reject out of range or inactive custom A7 slot before I/O");
            }
            foreach (var bad in new[] { DpiLink(0x4026, ignoreSelection: true, custom: 1200),
                DpiLink(0x4026, custom: 1200, corruptNeighbor: true), DpiLink(0x4026, separateAxes: true) })
            {
                bool rejected = false;
                try { WindowsDpiBackend.ExchangeModern(connection.Profile, bad, a7Table, 2, 1200); }
                catch (IOException) { rejected = true; }
                Check(rejected, "Reject A7 ACK without new value, adjacent changes, and independent axes");
            }
            var mismatch = DpiLink(0x4031, custom: 1200, wiredReply: true);
            bool wrongLink = false;
            try { WindowsDpiBackend.ExchangeModern(connection.Profile, mismatch, a7Table, 2, 1200); }
            catch (IOException) { wrongLink = true; }
            Check(wrongLink && mismatch.Writes == 1, "A7 custom DPI stops at wired identity on a wireless receiver");
            var a7Next = WindowsDpiBackend.ExchangeModern(connection.Profile, a7Link, a7Table, 3);
            Check(a7Next.Index == 3 && a7Next.Values[3] == 3200 && a7Link.Writes == 11, "A7 selects and verifies a stage");
            bool a7Rejected = false;
            try { WindowsDpiBackend.ExchangeModern(connection.Profile, a7Link, a7Table, 1); }
            catch (IOException) { a7Rejected = true; }
            Check(a7Rejected && a7Link.Writes == 15, "A stale active stage cancels before 0103");
            var a7Drop = DpiLink(0x4026, ignoreSelection: true);
            a7Rejected = false;
            try { WindowsDpiBackend.ExchangeModern(connection.Profile, a7Drop, a7Table, 3); }
            catch (IOException) { a7Rejected = true; }
            Check(a7Rejected, "Unconfirmed stage cannot be shown as applied");
            var wiredRoute = WindowsDpiBackend.ModernConnection(collection with { Pid = 0x4031,
                Path = collection.Path.Replace("1018", "4031") }, a7V3Pro);
            Check(!wiredRoute.Profile.WriteApproved, "A7 direct USB stays read-only");
        }

        HashSet<byte> proInput = [0x11, 0x13, 0x4D];
        HashSet<byte> proOutput = [0x13, 0x4D];
        Check(VendorProtocol.AllowsA7V3ProReports(0x3837, 0x1018, a7V3Pro,
            "MI_02/COL_02", proInput, proOutput), "A7 V3 Pro admits the observed receiver report IDs");
        Check(VendorProtocol.AllowsA7V3ProReports(0x3837, 0x4031, a7V3Pro,
            "MI_02/COL_02", proInput, proOutput), "A7 V3 Pro admits the observed direct USB report IDs");
        Check(!VendorProtocol.AllowsA7V3ProReports(0x3837, 0x1018, "MCHOSE A7 V3 Pro+",
            "MI_02/COL_02", proInput, proOutput), "A7 V3 Pro receiver rule does not match Pro+");
        Check(!VendorProtocol.AllowsA7V3ProReports(0x3837, 0x1014, a7V3Pro,
            "MI_02/COL_02", proInput, proOutput), "A7 V3 Pro receiver rule requires the measured receiver PID");
        Check(!VendorProtocol.AllowsA7V3ProReports(0x3837, 0x1018, a7V3Pro,
            "MI_02/COL_01", proInput, proOutput), "A7 V3 Pro receiver rule rejects the auxiliary collection");
        Check(!VendorProtocol.AllowsA7V3ProReports(0x3837, 0x1018, a7V3Pro,
            "MI_02/COL_02", proInput, new HashSet<byte> { 0x13 }), "A7 V3 Pro receiver rule still requires 4D in both directions");
        var proWireless = Frame(0x4026, 83, 0);
        proWireless[18] = 2;
        CheckSum(proWireless);
        Check(VendorProtocol.TryModernScopedFrame(proWireless, a7V3Pro, out int proLevel, out var proStatus, 2) &&
            proLevel == 83 && proStatus == State.Online, "A7 V3 Pro accepts observed wireless firmware identity in scope");
        Check(!VendorProtocol.TryModernScopedFrame(proWireless, a7V3Pro, out _, out _) &&
            !VendorProtocol.TryModernScopedFrame(proWireless, a7V3Pro, out _, out _, 1) &&
            !VendorProtocol.TryModernScopedFrame(proWireless, "MCHOSE A7 V3 Pro+", out _, out _, 2),
            "Firmware identity requires matching descriptor scope, transport and model");
        var proWired = Frame(0x4026, 96, 1);
        proWired[18] = 1;
        CheckSum(proWired);
        Check(VendorProtocol.TryModernScopedFrame(proWired, a7V3Pro, out proLevel, out proStatus, 1) &&
            proLevel == 96 && proStatus == State.Charging, "A7 V3 Pro accepts observed wired firmware identity and charging flag");
        proWired[20] ^= 1;
        Check(!VendorProtocol.TryModernScopedFrame(proWired, a7V3Pro, out _, out _, 1),
            "Firmware identity does not bypass XOR validation");
        const string nameA="MCHOSE K5 Ultra";InstanceScope.BeginScan();
        string a=InstanceScope.Register("fake#mhub#a",new[]{(@"USB\VID_3837&PID_1018\A","usbccgp")});
        string b=InstanceScope.Register("fake#mhub#b",new[]{(@"USB\VID_3837&PID_1018\B","usbccgp")});
        var bucket=new HidDiscovery.Bucket{Vid=0x3837,Pid=0x1018,Product=nameA,InstanceId=a,Kind=DeviceKind.Mouse};
        var buckets=new Dictionary<string,HidDiscovery.Bucket>{[a]=bucket};
        HidDiscovery.VendorCollectionInfo Channel(string path)=>new(){Vid=0x3837,Pid=0x1018,Product=nameA,Path=path,UsagePage=0xFF01,Usage=1,Input=64,Output=64,Feature=0};
        var channels=new List<HidDiscovery.VendorCollectionInfo>{Channel("fake#mhub#a"),Channel("fake#mhub#a"),Channel("fake#mhub#b")};int calls=0;
        ReferenceBatteryProtocol.Reading Query(string path,ushort vid,ushort pid,string product){calls++;Check(path=="fake#mhub#a"&&InstanceScope.Current!=null,"Scoped path only");return new(76,false,true,ReferenceBatteryProtocol.State.Online,"mock",nameA,nameA);}
        HidDiscovery.QueryScopedModernMouse(buckets,channels,false,null,Query);
        Check(calls==1&&bucket.ToDevice().Level==76&&bucket.ToDevice().ConfirmedModel==nameA&&!bucket.ToDevice().PeripheralConfirmed,"One physical instance, model and RF stages distinct");
        calls=0;HidDiscovery.QueryScopedModernMouse(buckets,channels,true,null,Query);Check(calls==0&&bucket.ToDevice().Level<0,"Safe mode");
        var settings=new AppSettings{DisabledRecognitionDeviceIds=new(){a}};
        HidDiscovery.QueryScopedModernMouse(buckets,channels,false,new DevicePreferences(settings),Query);Check(calls==0,"Disabled device");
        channels.Add(Channel("fake#mhub#duplicate"));InstanceScope.Register("fake#mhub#duplicate",new[]{(@"USB\VID_3837&PID_1018\A","usbccgp")});
        HidDiscovery.QueryScopedModernMouse(buckets,channels,false,null,Query);Check(calls==0,"Multiple matching paths rejected");
        return count;
    }
}

