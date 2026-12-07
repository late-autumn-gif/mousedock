using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Services.Detection;

/// <summary>雷蛇 class 0x04 的离线回归：报文结构、档位表解析、改档值与切档。</summary>
internal static class RazerDpiRegression
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string why)
        {
            checks++;
            if (!value) throw new Exception("Razer DPI: " + why);
        }
        var profile = DpiProfiles.Find(0x1532, 0x007B)!;
        Check(profile != null && profile.Family == DpiFamily.Razer && profile.Page == 1 && profile.Usage == 2,
            "Viper Ultimate 接收器收录为雷蛇系统鼠标集合");
        Check(DpiProfiles.Find(0x1532, 0x007A)?.Family == DpiFamily.Razer, "同款 USB 直连同样走雷蛇 DPI");
        Check(DpiProfiles.Native(0x1532, 0x0C00) == null, "未收录的雷蛇型号不继承 DPI 权限");

        var link = new Fake();
        var state = DpiProtocol.Read(profile, link);
        Check(state.Active == 2 && state.Stages.Count == 5 &&
              state.Stages.Select(row => row.X).SequenceEqual(new[] { 400, 800, 1200, 2400, 3200 }),
            "档位表按编号顺序还原并使用中档位以索引表示");
        Check(state.Minimum == 100 && state.Maximum == 20000 && state.Writable, "写入范围与可写标记");
        var edited = state.Target(4, 1600);
        Check(state.Stages[4].X == 3200 && edited.Stages[4].X == 1600 && edited.Active == state.Active,
            "改档值不修改原快照且不切换档位");
        Check(state.Target(1, null).Active == 1 && state.Target(1, null).Stages.SequenceEqual(state.Stages),
            "切档只改当前档位编号");

        var applied = DpiProtocol.Apply(profile, link, state, 2, 1600, () => { });
        Check(link.Writes == 1 && applied.Active == 2 && applied.Stages[2].X == 1600 && applied.Current.X == 1600,
            "改使用中档位后当前 DPI 跟随且只写一次档位表");
        Check(link.Query.Length == 91 && link.Query[2] == 0xFF && link.Query[7] == 4 && link.Query[8] == 0x06 &&
              link.Query[9] == 1 && link.Query[10] == 3 && link.Query[11] == 5 &&
              link.Query[89] == Fake.Checksum(link.Query),
            "写档位表使用 class 0x04 / 命令 0x06 / VARSTORE 与事务号 0xFF");

        link = new Fake();
        state = DpiProtocol.Read(profile, link);
        applied = DpiProtocol.Apply(profile, link, state, 1, null, () => { });
        Check(applied.Active == 1 && applied.Current.X == 800 && link.Live == 800,
            "切档写回后实时 DPI 跟随所选档位");

        link = new Fake();
        state = DpiProtocol.Read(profile, link);
        applied = DpiProtocol.Apply(profile, link, state, 0, 500, () => { });
        Check(applied.Active == 2 && applied.Stages[0].X == 500 && applied.Current.X == 1200,
            "改非使用中档位不改变当前 DPI");

        link = new Fake { IgnoreWrites = true };
        state = DpiProtocol.Read(profile, link);
        Check(Throws(() => DpiProtocol.Apply(profile, link, state, 0, 500, () => { })) && link.Writes == 0,
            "设备拒绝写入时不谎报成功");

        link = new Fake { Corrupt = true };
        Check(Throws(() => DpiProtocol.Read(profile, link)) && link.Writes == 0, "校验和错误的回包被拒绝");

        link = new Fake { Live = 1600 };
        state = DpiProtocol.Read(profile, link);
        Check(state.Current.X == 1600 && state.Note.Contains("不一致"),
            "实时 DPI 与档位表不一致时按实时值显示并提示");

        foreach (var (pid, maximum, wired) in new (ushort, int, bool)[]
        {
            (0x00A5, 30000, true), (0x00A6, 30000, false), (0x00A7, 30000, true), (0x00A8, 30000, false),
            (0x00B6, 30000, true), (0x00B7, 30000, false), (0x00B8, 30000, false),
            (0x00C0, 35000, true), (0x00C1, 35000, false)
        })
        {
            var current = DpiProfiles.Native(0x1532, pid)!;
            var ids = new HashSet<byte>();
            var signature = new DpiSignature(1, 2, 9, 0, 91, ids, ids, ids, new Dictionary<byte, int>());
            Check(current.Wired == wired && signature.Main(current, 0) && !signature.Main(current, 1) &&
                !(signature with { Feature = 0 }).Main(current, 0), $"专用接口 {pid:X4}");
            link = new Fake { CurrentOnly = true };
            state = DpiProtocol.Read(current, link);
            Check(state.CurrentOnly && state.Current.X == 1200 && state.Maximum == maximum, $"当前 DPI 与范围 {pid:X4}");
            Check(Throws(() => DpiProtocol.Apply(current, link, state, 0, 801, () => { })) &&
                Throws(() => DpiProtocol.Apply(current, link, state, 0, null, () => { })) &&
                link.Writes == 0, $"禁止非法步进、切档 {pid:X4}");
            applied = DpiProtocol.Apply(current, link, state, 0, 3200, () => { });
            Check(applied.Current.X == 3200 && applied.Current.Y == 3200 &&
                link.Query[2] == 0x1F && link.Query[6] == 7 && link.Query[8] == 0x05 &&
                link.Query[9] == 1 && link.Writes == 1, $"只写当前 DPI 并分别回读两轴 {pid:X4}");
        }
        // 独立列举已核对的 USB PID、事务号、存储参数和传感器上限，避免测试跟着配置错误一起通过。
        var newRoutes = new (ushort Pid, string Model, bool Wired, byte Transaction, byte WriteStore, int Maximum, int Delay)[]
        {
            (0x007C, "DeathAdder V2 Pro", true, 0x3F, 1, 20000, 60),
            (0x007D, "DeathAdder V2 Pro", false, 0x3F, 1, 20000, 60),
            (0x0086, "Basilisk Ultimate", true, 0x1F, 1, 20000, 60),
            (0x0088, "Basilisk Ultimate", false, 0x1F, 1, 20000, 60),
            (0x008F, "Naga Pro", true, 0x1F, 1, 20000, 60),
            (0x0090, "Naga Pro", false, 0x1F, 1, 20000, 60),
            (0x0094, "Orochi V2", false, 0x1F, 0, 18000, 400),
            (0x00AA, "Basilisk V3 Pro", true, 0x1F, 1, 30000, 60),
            (0x00AB, "Basilisk V3 Pro", false, 0x1F, 1, 30000, 60),
            (0x00AF, "Cobra Pro", true, 0x1F, 1, 30000, 60),
            (0x00B0, "Cobra Pro", false, 0x1F, 1, 30000, 60),
            (0x00B4, "Naga V2 HyperSpeed", false, 0x1F, 1, 30000, 60),
            (0x00B9, "Basilisk V3 X HyperSpeed", false, 0x1F, 1, 18000, 60),
            (0x00C4, "DeathAdder V3 HyperSpeed", true, 0x1F, 1, 26000, 60),
            (0x00C5, "DeathAdder V3 HyperSpeed", false, 0x1F, 1, 26000, 60),
            (0x00CC, "Basilisk V3 Pro 35K", true, 0x1F, 1, 35000, 60),
            (0x00CD, "Basilisk V3 Pro 35K", false, 0x1F, 1, 35000, 60),
            (0x0072, "Mamba Wireless", false, 0x3F, 1, 16000, 60),
            (0x0073, "Mamba Wireless", true, 0x3F, 1, 16000, 60),
            (0x009A, "Pro Click Mini", false, 0x1F, 1, 12000, 60),
            (0x009E, "Viper Mini Signature Edition", true, 0x1F, 1, 30000, 60),
            (0x009F, "Viper Mini Signature Edition", false, 0x1F, 1, 30000, 60),
            (0x00DA, "Cobra HyperSpeed", true, 0x1F, 1, 26000, 60),
            (0x00DB, "Cobra HyperSpeed", false, 0x1F, 1, 26000, 60),
            (0x00DE, "Viper V3 Pro SE", true, 0x1F, 1, 35000, 60),
            (0x00DF, "Viper V3 Pro SE", false, 0x1F, 1, 35000, 60),
        };
        Check(newRoutes.Select(route => route.Model).Distinct().Count() == 15 &&
            newRoutes.Select(route => route.Pid).Distinct().Count() == 26, "十五款鼠标覆盖 26 个独立 USB 产品 ID");
        var dpiService = new DpiService(() => false, () => null);
        var noIds = new HashSet<byte>();
        var dpiSignature = new DpiSignature(1, 2, 9, 0, 91, noIds, noIds, noIds, new Dictionary<byte, int>());
        foreach (var (pid, model, wired, transaction, writeStore, maximum, delay) in newRoutes)
        {
            var current = DpiProfiles.Native(0x1532, pid)!;
            var selected = new DpiChannel("instance-razer-a", "razer-a", 0x1532, pid, 0, dpiSignature);
            var other = selected with { InstanceId = "instance-razer-b", Path = "razer-b" };
            var keyboard = selected with { Signature = dpiSignature with { Usage = 6 }, Path = "razer-keyboard" };
            Check(current.Model == "Razer " + model && current.Wired == wired &&
                DeviceRoutes.IsKnown(0x1532, pid, current.Model) &&
                dpiService.Supports(new DeviceInfo { Id = selected.InstanceId, Kind = DeviceKind.Mouse, Detail = $"1532:{pid:X4}" }),
                $"已有识别路线和 DPI 窗口入口 {pid:X4}");
            Check(dpiSignature.Main(current, 0) && !dpiSignature.Main(current, 1) &&
                !(dpiSignature with { Feature = 90 }).Main(current, 0) &&
                DpiConnection.Resolve(selected.InstanceId, 0x1532, pid, [other, keyboard, selected]).Main == selected &&
                Throws(() => DpiConnection.Resolve(selected.InstanceId, 0x1532, pid, [other, keyboard])) &&
                Throws(() => DpiConnection.Resolve(selected.InstanceId, 0x1532, pid, [selected, selected with { Path = "duplicate" }])),
                $"选择唯一匹配的同实例鼠标接口 {pid:X4}");
            link = new Fake
            {
                CurrentOnly = true,
                Transaction = transaction,
                ReadStore = 0,
                WriteStore = writeStore,
                MinimumReplyDelay = delay
            };
            state = DpiProtocol.Read(current, link);
            Check(state.CurrentOnly && state.Writable && state.Current == new DpiStage(1200, 1200) &&
                state.Maximum == maximum && state.Step == 50 && link.LastReplyDelay == delay,
                $"读取真实 X/Y，并按型号使用读取存储区、范围和应答时间 {pid:X4}");
            Check(Throws(() => DpiProtocol.Apply(current, link, state, 0, maximum + 50, () => { })) &&
                Throws(() => DpiProtocol.Apply(current, link, state, 0, null, () => { })) && link.Writes == 0,
                $"越界和切档请求不发送写入 {pid:X4}");
            applied = DpiProtocol.Apply(current, link, state, 0, maximum, () => { });
            Check(applied.Current == new DpiStage(maximum, maximum) && link.Writes == 1 &&
                link.Query[2] == transaction && link.Query[6] == 7 && link.Query[8] == 5 &&
                link.Query[9] == writeStore && link.Query[89] == Fake.Checksum(link.Query),
                $"只写当前 DPI，核对存储参数及写后回读 {pid:X4}");
            link.Offline = true;
            Check(Throws(() => DpiProtocol.Apply(current, link, applied, 0, 800, () => { })) && link.Writes == 1,
                $"未取得在线回读时不再次写入 {pid:X4}");
            link.Offline = false;
            link.Live = maximum + 50;
            Check(Throws(() => DpiProtocol.Read(current, link)), $"设备回报超出型号上限时拒绝显示 {pid:X4}");
            link.Live = 1200;
            link.WrongTransaction = true;
            Check(Throws(() => DpiProtocol.Read(current, link)), $"不同事务的应答被拒绝 {pid:X4}");
        }

        var v3 = DpiProfiles.Native(0x1532, 0x00C1)!;
        foreach (ushort pid in new ushort[] { 0x008A, 0x00A3 })
        {
            var wired = DpiProfiles.Native(0x1532, pid)!;
            var ids = new HashSet<byte>();
            var signature = new DpiSignature(1, 2, 9, 0, 91, ids, ids, ids, new Dictionary<byte, int>());
            Check(wired.Wired && signature.Main(wired, 0) && !signature.Main(wired, 1) &&
                !(signature with { Usage = 6 }).Main(wired, 0), $"有线鼠标接口 {pid:X4}");
            Check(!DeviceRoutes.IsKnown(0x1532, pid, wired.Model), $"DPI 不启用电量探测 {pid:X4}");
            link = new Fake { CurrentOnly = true, Transaction = 0xFF, ReadStore = 0 };
            state = DpiProtocol.Read(wired, link);
            Check(state.Current.X == 1200 && state.Maximum == 8500 &&
                Throws(() => DpiProtocol.Apply(wired, link, state, 0, 8550, () => { })),
                $"读取使用不存储参数并检查范围 {pid:X4}");
            applied = DpiProtocol.Apply(wired, link, state, 0, 8500, () => { });
            Check(applied.Current == new DpiStage(8500, 8500) && link.Writes == 1 &&
                link.Query[2] == 0xFF && link.Query[8] == 0x05 && link.Query[9] == 1,
                $"使用存储区设置当前 DPI 后回读 X/Y {pid:X4}");
        }
        var deathAdder = DpiProfiles.Native(0x1532, 0x00BF)!;
        var noReports = new HashSet<byte>();
        var mouseSignature = new DpiSignature(1, 2, 9, 0, 91, noReports, noReports, noReports,
            new Dictionary<byte, int>());
        Check(!deathAdder.Wired && mouseSignature.Main(deathAdder, 0) &&
            !(mouseSignature with { Input = 10 }).Main(deathAdder, 0) && !mouseSignature.Main(deathAdder, 1) &&
            DpiProfiles.Native(0x1532, 0x00BE) == null, "DeathAdder V4 Pro 仅开放已知的无线 MI_00");
        link = new Fake { CurrentOnly = true, ReadStore = 0, WriteStore = 0 };
        state = DpiProtocol.Read(deathAdder, link);
        Check(state.Current.X == 1200 && state.Maximum == 45000 &&
            Throws(() => DpiProtocol.Apply(deathAdder, link, state, 0, 45050, () => { })),
            "读取实时 DPI，范围按普通版传感器规格");
        applied = DpiProtocol.Apply(deathAdder, link, state, 0, 45000, () => { });
        Check(applied.Current == new DpiStage(45000, 45000) && link.Writes == 1 &&
            link.Query[2] == 0x1F && link.Query[8] == 0x05 && link.Query[9] == 0, "普通版只调整实时 DPI");
        link.Offline = true;
        Check(Throws(() => DpiProtocol.Apply(deathAdder, link, applied, 0, 800, () => { })) &&
            link.Writes == 1, "普通版接收器离线时不写入");
        Check(DpiProfiles.Native(0x1532, 0x00B3) == null && DpiProfiles.Native(0x1532, 0x00A4) == null &&
            DpiProfiles.Native(0x1532, 0x0045) == null && DpiProfiles.Native(0x1532, 0x00D6) == null &&
            DpiProfiles.Native(0x1532, 0x00D0) == null, "公共 dongle、底座与其他型号保持关闭");
        link = new Fake { CurrentOnly = true, KeepOldLive = true };
        state = DpiProtocol.Read(v3, link);
        Check(Throws(() => DpiProtocol.Apply(v3, link, state, 0, 3200, () => { })) &&
            link.Writes == 1, "确认应答成功但实时 DPI 未改变时不重复写入");
        link = new Fake { CurrentOnly = true };
        state = DpiProtocol.Read(v3, link);
        link.Live = 1600;
        Check(Throws(() => DpiProtocol.Apply(v3, link, state, 0, 3200, () => { })) && link.Writes == 0,
            "写入前读取发现 DPI 变化时拒绝旧请求");
        link = new Fake { CurrentOnly = true, WrongTransaction = true };
        Check(Throws(() => DpiProtocol.Read(v3, link)), "相同命令但不同事务号的应答无效");
        return checks;
    }

    private static bool Throws(Action action)
    {
        try { action(); return false; }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or
            System.IO.IOException or System.IO.InvalidDataException or TimeoutException)
        { return true; }
    }

    private sealed class Fake : IDpiLink
    {
        internal byte[] Query = Array.Empty<byte>();
        internal int Writes;
        internal int Live = 1200;
        internal bool IgnoreWrites, Corrupt, CurrentOnly, KeepOldLive, WrongTransaction, Offline;
        internal byte Transaction = 0x1F, ReadStore = 1, WriteStore = 1;
        internal byte Active = 3;
        internal int MinimumReplyDelay, LastReplyDelay;
        private int replyDelay;
        private readonly byte[] ids = { 1, 2, 3, 4, 5 };
        private readonly int[] values = { 400, 800, 1200, 2400, 3200 };
        private byte[]? pending;

        public long Now => 0;
        public byte[] Read(int timeoutMs) => null!;
        public bool Write(byte[] packet, int timeoutMs) => false;
        public void Delay(int milliseconds) => replyDelay += milliseconds;

        public bool SetFeature(byte[] packet)
        {
            if (packet is not { Length: 91 } || packet[7] != 4 || packet[89] != Checksum(packet)) return false;
            if (CurrentOnly && (packet[2] != Transaction || packet[6] != 7 ||
                packet[9] != (packet[8] == 0x85 ? ReadStore : WriteStore) ||
                packet[8] is not (0x05 or 0x85))) return false;
            if (IgnoreWrites && packet[8] is 0x05 or 0x06) return false;
            if (packet[8] is 0x05 or 0x06) { Writes++; Query = (byte[])packet.Clone(); }
            pending = (byte[])packet.Clone();
            replyDelay = 0;
            return true;
        }

        public byte[] GetFeature(byte reportId, int length)
        {
            if (pending == null || reportId != 0 || length != 91 || replyDelay < MinimumReplyDelay) return null!;
            LastReplyDelay = replyDelay;
            var query = pending; pending = null;
            if (Corrupt) { var bad = new byte[91]; bad[1] = 2; bad[8] = query[8]; bad[89] = 0x7F; return bad; }
            var reply = query.ToArray();
            reply[1] = Offline ? (byte)4 : (byte)2;
            if (WrongTransaction) reply[2] ^= 0x01;
            switch (query[8])
            {
                case 0x85:
                    reply[9] = query[9];
                    Byte(reply, 10, Live); Byte(reply, 12, Live);
                    break;
                case 0x05:
                    if (!KeepOldLive) Live = Read2(query, 10);
                    break;
                case 0x86:
                    reply[9] = 0; reply[10] = Active; reply[11] = (byte)values.Length;
                    for (int i = 0; i < values.Length; i++)
                    {
                        int at = 12 + i * 7; reply[at] = ids[i];
                        Byte(reply, at + 1, values[i]); Byte(reply, at + 3, values[i]);
                    }
                    break;
                case 0x06:
                    Active = query[10];
                    for (int i = 0; i < query[11] && i < 5; i++)
                    {
                        int at = 12 + i * 7; values[i] = Read2(query, at + 1);
                    }
                    Live = values[Array.IndexOf(ids, Active)];
                    break;
            }
            reply[89] = Checksum(reply);
            return reply;
        }

        internal static byte Checksum(byte[] report)
        {
            byte value = 0;
            for (int i = 3; i < 89; i++) value ^= report[i];
            return value;
        }
        private static int Read2(byte[] b, int at) => b[at] << 8 | b[at + 1];
        private static void Byte(byte[] b, int at, int value) { b[at] = (byte)(value >> 8); b[at + 1] = (byte)value; }
    }
}
