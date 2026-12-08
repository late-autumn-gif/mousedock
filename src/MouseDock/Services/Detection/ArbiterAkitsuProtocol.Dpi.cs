using System;
using System.Buffers.Binary;
using static MouseDock.Services.Detection.ExpansionFacts;

namespace MouseDock.Services.Detection;

internal static partial class ArbiterAkitsuProtocol
{
    private const byte DpiPage = 1, GetTable = 0x81, GetStage = 0x82, SetTable = 0x01, SetStage = 0x02;
    private const int MaxStages = 5, DpiStep = 50, TableWriteLength = 26;

    private static byte[] ProfileRequest() => Request(0, ActiveProfile, 1);
    private static byte[] TableRequest(byte profile) => Request(DpiPage, GetTable, 10, profile, MaxStages);
    private static byte[] StageRequest(byte profile) => Request(DpiPage, GetStage, 2, profile);
    private static bool IsProfile(byte profile) => profile is >= 1 and <= 5;
    private static bool ValidDpi(int value, Profile profile) =>
        value >= DpiStep && value <= profile.Maximum && value % DpiStep == 0;

    internal static DpiSnapshot ReadDpi(DpiProfile profile, IDpiLink link)
    {
        var device = Find(profile.Vid, profile.Pid);
        Require(device != null && device.Dpi == profile, "Akitsu DPI 模型未确认");
        Confirm(device, link);
        byte ReadProfile() => Payload(Query(link, ProfileRequest(), 1, 1), 0, ActiveProfile)[0];

        byte bank = ReadProfile();
        Require(IsProfile(bank), "Akitsu 当前配置编号无效");
        var table = Payload(Query(link, TableRequest(bank), 6, 2 + 4 * MaxStages), DpiPage, GetTable);
        int count = table[1];
        Require(table[0] == bank && count is >= 1 and <= MaxStages && table.Length == 2 + 4 * count,
            "Akitsu DPI 档位表编码或配置编号无效");
        var stages = new DpiStage[count];
        for (int i = 0; i < count; i++)
        {
            int x = BinaryPrimitives.ReadUInt16BigEndian(table[(2 + 4 * i)..]);
            int y = BinaryPrimitives.ReadUInt16BigEndian(table[(4 + 4 * i)..]);
            Require(ValidDpi(x, device) && ValidDpi(y, device), "Akitsu DPI 超出设备规格");
            stages[i] = new(x, y);
        }

        var active = Payload(Query(link, StageRequest(bank), 2, 2), DpiPage, GetStage);
        Require(active[0] == bank && active[1] >= 1 && active[1] <= count && ReadProfile() == bank,
            "Akitsu 当前档位或配置在读取期间变化");
        Confirm(device, link);
        return new(profile, active[1] - 1, stages, bank.ToString("X2"), DpiStep, device.Maximum, DpiStep,
            note: "修改指定档位的 DPI，保存后回读档位表。");
    }

    internal static byte[] DpiWrite(DpiSnapshot target, bool editValue)
    {
        byte bank = Convert.FromHexString(target.Context)[0];
        if (!editValue) return Request(DpiPage, SetStage, 2, bank, checked((byte)(target.Active + 1)));

        // 官方 Web HUB 发送长度 26。保留所有当前有效档位的双轴值，仅替换用户编辑的档位。
        var packet = Request(DpiPage, SetTable, TableWriteLength, bank, checked((byte)target.Stages.Count));
        for (int i = 0; i < target.Stages.Count; i++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(9 + 4 * i), checked((ushort)target.Stages[i].X));
            BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(11 + 4 * i), checked((ushort)target.Stages[i].Y));
        }
        return packet;
    }

    internal static bool AllowsDpiFeature(Profile profile, byte[] packet)
    {
        if (profile == null || packet is not { Length: ReportLength }) return false;
        if (packet.AsSpan().SequenceEqual(IdentityRequest()) || packet.AsSpan().SequenceEqual(ProfileRequest()))
            return true;
        if (packet is not [ReportId, 0, 0, MouseTarget, _, DpiPage, _, _, ..] || !IsProfile(packet[7]))
            return false;
        byte bank = packet[7];
        if (packet.AsSpan().SequenceEqual(TableRequest(bank)) || packet.AsSpan().SequenceEqual(StageRequest(bank)))
            return true;

        int count = packet[8];
        if (count is < 1 or > MaxStages) return false;
        if (packet[6] == SetStage)
            return packet.AsSpan().SequenceEqual(Request(DpiPage, SetStage, 2, bank, (byte)count));

        if (packet[6] != SetTable || packet[4] != TableWriteLength ||
            packet.AsSpan(9 + 4 * count).ContainsAnyExcept((byte)0)) return false;
        for (int i = 0; i < count * 2; i++)
            if (!ValidDpi(BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(9 + 2 * i)), profile)) return false;
        return true;
    }
}
