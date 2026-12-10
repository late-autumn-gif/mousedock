using System;
using System.Collections.Generic;
using static MouseDock.Services.Detection.KeyboardExpansionProtocol;

namespace MouseDock.Services.Detection;

internal static class KeyboardExpansionPmo
{
    internal const string CableFamily = "PmoCable";
    private const ushort Vendor = 0x36B0;
    private static readonly Dictionary<ushort,string> products = new()
    {
        [0x3004]="PMO Aurora 80",[0x3008]="PMO WAVE 75",[0x3009]="PMO WAVE 75 RGB",
        [0x3012]="PMO 80",[0x302B]="PMO P75"
    };
    internal static bool IsCablePid(ushort pid) => pid is 0x3004 or 0x3009 or 0x3012 or 0x302B;

    private static ushort CableType(byte[] info)
    {
        ushort typedPid = info[19] switch
        {
            101 => 0x3004, 102 => 0x302B, 103 => 0x3009, 151 => 0x3012, _ => 0
        };
        if (info[8] != 0xAA || info[9] != 0xBB) return typedPid;
        ushort echoedPid = (ushort)U16(info, 12);
        return U16(info, 10) == Vendor && IsCablePid(echoedPid) && (typedPid == 0 || typedPid == echoedPid)
            ? echoedPid : (ushort)0;
    }

    internal static ReferenceBatteryProtocol.Reading Read(KeyboardExpansionWire wire, ushort cablePid = 0)
    {
        bool cable = cablePid != 0;
        int bodySize = wire.Input - (wire.InputId == 0 ? 0 : 1);
        Require(bodySize is 32 or 64,"Invalid PMO report body");
        if (cable)
            Require(IsCablePid(cablePid) && wire.InputId == 0 && wire.OutputId == 0 && wire.Output == bodySize + 1,
                "PMO cable requires a known device and matching unnumbered HID reports");
        ushort expected = 0;
        byte[] Body(byte[] raw)
        {
            if (wire.InputId != 0)
            {
                Require(raw.Length == bodySize + 1 && raw[0] == wire.InputId,"Invalid PMO numbered response");
                return raw[1..];
            }
            Require(raw.Length == bodySize,"Invalid PMO unnumbered response");
            return raw;
        }
        (ushort Vid,ushort Pid) Identity(byte[] b,byte command)
        {
            Require(b[0] == 0xAA && b[1] == command && (command != 0xD0 || b[13] == 4),
                "PMO keyboard offline");
            return ((ushort)U16(b,9),(ushort)U16(b,11));
        }
        byte[] Get(byte command,bool cleanup = false,Action beforeWrite = null)
        {
            byte length = cable && command != 0x30 ? (byte)(bodySize == 64 ? 56 : 26) : (byte)24;
            var packet = Packet(wire.Output,wire.OutputId,0xAA,command,0,0,length);
            bool Accept(byte[] b)
            {
                var data = Body(b);
                if (data[0] == 0xAA && data[1] == 0xD0 && command != 0xD0)
                {
                    var id = Identity(data,0xD0);
                    Require(expected == 0 || id == (Vendor,expected),"PMO keyboard changed");
                    return false;
                }
                return data[0] == 0xAA && data[1] == command;
            }
            var raw = cleanup ? wire.CleanupExchange(packet,Accept,recordTrace: !cable) :
                wire.Exchange(packet,Accept,1500,beforeWrite:beforeWrite,recordTrace: !cable);
            var body = Body(raw);
            Require(!body.AsSpan().SequenceEqual(packet.AsSpan(1)),"PMO query echo");
            Require(command == 0xD0 || body[2] == 0 && body[3] == 0 && (cable || body[4] == 24) && body[7] == 0x55,
                "Invalid PMO response header or status");
            if (cable)
                wire.Trace?.Add("pmo-cable-read", true, result: $"cmd={command:X2}");
            return body;
        }
        T Session<T>(Func<byte[],T> work)
        {
            Exception original = null;
            bool startAttempted = false;
            try { return work(Get(0x10,beforeWrite:() => startAttempted = true)); }
            catch (Exception ex) { original = ex; throw; }
            finally
            {
                try { if (startAttempted) Get(0x11,true); }
                catch when (original != null) { }
            }
        }
        ushort Identify()
        {
            var id = Identity(Get(0xD0),0xD0);
            if (id.Pid == 0) id = Session(start => Identity(start,0x10));
            Require(id.Vid == Vendor && products.ContainsKey(id.Pid),"Unsupported PMO downstream keyboard");
            return id.Pid;
        }
        expected = cable ? cablePid : Identify();
        int level = Session(_ =>
        {
            // 部分有线键盘共用 VID/PID。设备信息必须确认是 PMO 键盘且型号一致。
            if (cable) Require(CableType(Get(0x12)) == expected, "PMO cable model mismatch");
            int value = -1;
            for (int i = 0; i < 2; i++)
            {
                var b = Get(0x30);
                Require(b[8] <= 100 && b[9] <= 1 && (!cable || b[8] > 0),"Invalid PMO power fields");
                value = b[8];
            }
            return value;
        });
        if (!cable) Require(Identify() == expected,"PMO identity changed after read");
        return Value(level,model:products[expected],identity:"36B0:" + expected.ToString("X4"));
    }
}
