using System.IO;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Services.Detection;

internal static class VkM3LiteDpiRegression
{
    internal static int Run()
    {
        var profile = DpiProfiles.Native(0x249A, 0x5C2F)!;
        int checks = 0;
        void Check(bool ok, string message)
        {
            checks++;
            if (!ok) throw new Exception("VK M3 Lite DPI: " + message);
        }
        bool Rejects(Action action)
        {
            try { action(); return false; }
            catch (Exception e) when (e is InvalidDataException or ArgumentException or TimeoutException or InvalidOperationException)
            { return true; }
        }

        var service = new DpiService(() => false, () => new DevicePreferences(new AppSettings()));
        var device = new DeviceInfo { Id="instance-one", Detail="249A:5C2F", Kind=DeviceKind.Mouse,
            Name=VendorProtocol.VkM3LiteName, PeripheralConfirmed=true };
        Check(!service.Supports(device), "display name alone cannot enable DPI");
        device.ConfirmedModel=VendorProtocol.VkM3LiteName;
        Check(service.Supports(device), "confirmed device exposes settings");
        var ids = new HashSet<byte>{0};
        var signature = new DpiSignature(1,0,33,33,0,ids,ids,new HashSet<byte>(),new Dictionary<byte,int>());
        Check(signature.Main(profile,2) && !signature.Main(profile,1) &&
            !(signature with {Output=32}).Main(profile,2), "MI and control report layout");

        var link = new Link();
        DpiSnapshot Read() => DpiProtocol.Read(profile, link);
        DpiSnapshot Apply(DpiSnapshot state, int stage, int? dpi) => DpiProtocol.Apply(profile, link, state, stage, dpi, () => {});
        var state = Read();
        Check(state.Active == 0 && state.Stages.SequenceEqual(new[]{new DpiStage(2600,2600),new DpiStage(4000,4000)}),
            "captured M220 USB page and sensor 11 decoded with official Windows offsets");
        var hidden = link.Page[14..30];
        state = Apply(state, 1, 13000);
        Check(state.Stages[1].X == 13000 && state.Active == 0 && link.Page[10]==221 &&
            hidden.SequenceEqual(link.Page[14..30]) && link.Edits==1, "edit preserves inactive slots and current stage");
        var axes = link.Page[6..30];
        state = Apply(state, 1, null);
        Check(state.Active==1 && link.Page[5]==0x12 && axes.SequenceEqual(link.Page[6..30]), "switch preserves both axes");
        foreach(int value in new[]{50,9950,10000,10100,12000,13000,24000})
            Check(Apply(Read(),0,value).Stages[0].X==value, "sensor 11 round trip "+value);
        foreach(int value in new[]{0,99,10050,12050,12500,13500,24050})
            Check(Rejects(()=>Apply(Read(),0,value)), "unrepresentable value "+value);
        state=Read(); int edits=link.Edits;
        link.Page[14]++; Link.Checksum(link.Page);
        Check(Rejects(()=>Apply(state,0,800)) && link.Edits==edits, "changed hidden slot invalidates snapshot");
        state=Read(); link.IgnoreWrite=true;
        Check(Rejects(()=>Apply(state,0,800)) && link.Edits==edits+1, "failed readback never retries a write");
        link=new Link(); link.Identity[11]=5; Link.Checksum(link.Identity);
        foreach(int value in new[]{50,6400,6500,12000})
            Check(Apply(Read(),0,value).Current.X==value, "sensor 05 round trip "+value);
        Check(Rejects(()=>Apply(Read(),0,6450)), "sensor 05 excludes gap");
        link=new Link(); link.Page[5]=0x16; Link.Checksum(link.Page);
        Check(Read().Stages.Count==6 && Read().Active==1, "six enabled stages");
        link.Page[5]=0x62; Link.Checksum(link.Page);
        Check(Rejects(()=>Read()), "out-of-range active slot");
        link=new Link(); link.Page[^1]++;
        Check(Rejects(()=>Read()), "invalid checksum");
        link=new Link(); link.Page=link.Page[..32];
        Check(Rejects(()=>Read()), "short response");
        link=new Link(); link.Silent=true;
        Check(Rejects(()=>Read()) && link.Edits==0, "silent receiver");
        foreach(var field in new[]{(5,(byte)'E'),(11,(byte)0xFF),(15,(byte)0)})
        {
            link=new Link(); state=Read(); link.Identity[field.Item1]=field.Item2; Link.Checksum(link.Identity);
            Check(Rejects(()=>Apply(state,0,800)) && link.Edits==0, "changed model, sensor or online state");
        }
        foreach (var (vid, pid) in new (ushort, ushort)[] { (0x248A, 0x5C2E), (0x248A, 0x5D2E),
            (0x248A, 0x5E2E), (0x248A, 0x5C2F), (0x249A, 0x5C2F) })
        {
            var shared = DpiProfiles.Native(vid, pid)!;
            link = Link.For("M183", 0x11);
            state = DpiProtocol.Read(shared, link);
            Check(state.Model == ValkyrieGet10Protocol.M2Name && state.Current.X == 2600 &&
                state.Maximum == 11800 && shared.Wired == (pid != 0x5C2F), "M183 resolves from live identity on each port");
            var before = state;
            state = DpiProtocol.Apply(state.Profile, link, state, 1, 11800, () => { });
            Check(state.Stages[1].X == 11800 && state.Active == 0 && link.Edits == 1 && link.Page[10] == 219 - 1,
                "M183 high-range edit uses the reversible section of its own codec");
            Check(Rejects(() => DpiProtocol.Apply(state.Profile, link, state, 0, 11900, () => { })) && link.Edits == 1,
                "M183 excludes ambiguous high-range encodings");
            Check(Rejects(() => DpiProtocol.Apply(before.Profile, link, before, 0, 800, () => { })) && link.Edits == 1,
                "M183 changed page is rejected before writing");
        }

        foreach (var (sensor, highest, raw) in new[] { ((byte)0x19, 30000, 174),
            ((byte)0x95, 26000, 519), ((byte)0x96, 38000, 759) })
        {
            link = Link.For("E023", sensor);
            state = Read();
            Check(state.Model == ValkyrieGet10Protocol.M3Name && state.Maximum == highest,
                "E023 selects its live sensor codec");
            var saved = DpiProtocol.Apply(state.Profile, link, state, 1, highest, () => { });
            Check(saved.Stages[1] == new DpiStage(highest, highest) && saved.Active == 0 && link.Edits == 1 &&
                (link.Page[10] | link.Page[11] << 8) == raw, "E023 exact edit and readback");
            var switched = DpiProtocol.Apply(saved.Profile, link, saved, 1, null, () => { });
            Check(switched.Active == 1 && switched.Stages.SequenceEqual(saved.Stages), "E023 switch preserves values");
        }
        var unsupportedPort = DpiProfiles.Native(0x248A, 0x5C2F)!;
        Check(Rejects(() => DpiProtocol.Read(unsupportedPort, link)) && DpiProfiles.Native(0x249A, 0x5D2E) == null,
            "unconfirmed E023 receiver and unsupported VID/PID excluded");
        link = Link.For("E023", 0xFF);
        Check(Rejects(() => Read()) && link.Edits == 0, "unrecognized E023 sensor is not writable");
        link = Link.For("M183", 5);
        state = Read();
        var oldState = state;
        link = Link.For("E023", 5);
        Check(Rejects(() => DpiProtocol.Apply(oldState.Profile, link, oldState, 0, 800, () => { })) && link.Edits == 0,
            "hot swap between two valid VK models prevents writing to the newly paired mouse");

        device.ConfirmedModel = ValkyrieGet10Protocol.M3Name;
        Check(service.Supports(device), "live E023 opens DPI on its receiver");
        device.Detail = "248A:5C2F";
        Check(!service.Supports(device), "unconfirmed E023 receiver channel cannot open DPI");
        device.ConfirmedModel = ValkyrieGet10Protocol.M2Name;
        Check(service.Supports(device), "live M183 opens DPI on its other receiver");
        device.ConfirmedModel = "英菲克 J315";
        Check(!service.Supports(device), "unrelated mouse on the very same PID cannot open VK DPI");
        Check(DpiProtocol.IsVkDpiCommand([0, 0x10, ..new byte[31]]) &&
            !DpiProtocol.IsVkDpiCommand([0, 0x12, ..new byte[31]]) &&
            !DpiProtocol.IsVkDpiCommand([0, 0x13, 1, ..new byte[30]]), "native command policy limits queries to exact frames");
        return checks;
    }

    // USB 握手和 DPI 页来自 ValKey 的公开样本；这里以模拟链路测 2.4G 流程。
    private sealed class Link : IDpiLink
    {
        internal byte[] Identity=Convert.FromHexString("001000010B4D323230170311010264010000000000000000000000000000000074");
        internal byte[] Page=Convert.FromHexString("00130001190234003400500050003400340064006400A000A000DC00DC00000032");
        internal int Edits;
        internal bool Silent, IgnoreWrite;
        internal static Link For(string code, byte sensor)
        {
            var link = new Link();
            System.Text.Encoding.ASCII.GetBytes(code).CopyTo(link.Identity, 5);
            link.Identity[11] = sensor;
            Checksum(link.Identity);
            return link;
        }

        private byte[]? pending;
        public long Now { get; private set; }
        public byte[] Read(int timeoutMs) { Now+=timeoutMs; var data=pending; pending=null; return data!; }
        public void Delay(int ms) => Now+=ms;
        internal static void Checksum(byte[] frame) => frame[32]=(byte)frame[5..32].Sum(b=>(int)b);
        public bool Write(byte[] p, int timeoutMs)
        {
            if(p.Length!=33 || p[0]!=0) throw new Exception("unexpected report");
            if(p[1] is 0x10 or 0x13)
            {
                if(p.Skip(2).Any(b=>b!=0)) throw new Exception("unexpected read request body");
                pending=Silent ? null : (p[1]==0x10 ? Identity : Page).ToArray();
                return true;
            }
            if(!p[..5].SequenceEqual(new byte[]{0,3,0,1,0x25}) || p[32]!=(byte)p[5..32].Sum(b=>(int)b))
                throw new Exception("unexpected configuration command");
            Edits++;
            if(!IgnoreWrite) { p.AsSpan(5,25).CopyTo(Page.AsSpan(5)); Checksum(Page); }
            return true;
        }
        public bool SetFeature(byte[] packet)=>throw new NotSupportedException();
        public byte[] GetFeature(byte id,int length)=>throw new NotSupportedException();
    }
}
