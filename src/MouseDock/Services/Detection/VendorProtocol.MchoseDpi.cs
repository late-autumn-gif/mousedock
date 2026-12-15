using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace MouseDock.Services.Detection;

internal static partial class VendorProtocol
{
    /// <summary>
    /// 读取迈从鼠标的 DPI 档位。只发官方 0x12 0x67 只读请求；
    /// 任何一步不满足就返回未知，不影响电量。
    ///
    /// A7 V2 单独走有报告号的反码通道。其余设备保留原有读法。
    /// </summary>
    internal static MchoseDpi ReadMchoseDpi(string path, bool wired, out string diagnostic, ushort a7Pid = 0)
    {
        diagnostic = "MCHOSE DPI 未读取";
        IntPtr h = CreateFile(path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
            IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (h == IntPtr.Zero || h == new IntPtr(-1))
        {
            diagnostic = "MCHOSE DPI 接口打开失败 Win32=" + Marshal.GetLastWin32Error();
            return MchoseDpi.Unknown;
        }
        try
        {
            var caps = Caps(h);
            if (a7Pid != 0)
            {
                var attributes = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf<HIDD_ATTRIBUTES>() };
                diagnostic = "A7 V2 DPI 接口或配置未确认";
                if (!HidD_GetAttributes(h, ref attributes) || attributes.VendorID != 0x3837 ||
                    attributes.ProductID != a7Pid || caps.UsagePage != 0xFF01 || caps.Usage != 1 ||
                    caps.InputReportByteLength != 65 || caps.OutputReportByteLength != 65 ||
                    caps.FeatureReportByteLength != 65 ||
                    !string.Equals(HidDiscovery.ReadHidProduct(h, path)?.Trim(), MchoseA7V2ModelName(a7Pid),
                        StringComparison.OrdinalIgnoreCase)) return MchoseDpi.Unknown;
                byte[] Exchange(byte[] tx)
                {
                    if (!HidD_SetFeature(h, tx, tx.Length)) return null;
                    Thread.Sleep(65);
                    var rx = new byte[65];
                    rx[0] = tx[0];
                    return HidD_GetFeature(h, rx, rx.Length) ? rx : null;
                }
                var result = MchoseDpiProtocol.ReadA7V2(a7Pid, Exchange);
                if (result.Dpi <= 0 || Exchange(BuildMchoseA7V2Request()) is not { } status ||
                    !TryParseMchoseLegacy(status.AsSpan(0, 21), 0x3837, a7Pid, out _, out _))
                    return MchoseDpi.Unknown;
                diagnostic = $"A7 V2 只读 DPI={result.Dpi} 档位={result.Index + 1}/{result.Slots}";
                return result;
            }
            int length = Math.Max((int)caps.FeatureReportByteLength, MchoseDpiProtocol.FrameLength);
            var request = new byte[length];
            request[0] = 0x12;
            request[1] = 0x67;
            if (!HidD_SetFeature(h, request, length))
            {
                diagnostic = "MCHOSE DPI SET_FEATURE 失败 Win32=" + Marshal.GetLastWin32Error();
                return MchoseDpi.Unknown;
            }
            Thread.Sleep(30);
            var response = new byte[length];
            if (!HidD_GetFeature(h, response, length))
            {
                int error = Marshal.GetLastWin32Error();
                diagnostic = error == 0
                    ? "MCHOSE DPI：本轮未取得配置回复"
                    : "MCHOSE DPI GET_FEATURE 失败 Win32=" + error;
                return MchoseDpi.Unknown;
            }

            // 回包有两种排布：从 0x12 开始，或首字节是 report id。
            byte[] frame = null;
            if (response.Length >= 2 && response[0] == 0x12 && response[1] == 0x67) frame = response;
            else if (response.Length >= 3 && response[1] == 0x12 && response[2] == 0x67)
                frame = response.Skip(1).ToArray();

            if (frame == null)
            {
                diagnostic = "MCHOSE DPI 回包不是 allInfo（" +
                             Convert.ToHexString(response.AsSpan(0, Math.Min(16, response.Length))) + "）";
                return MchoseDpi.Unknown;
            }
            if (!MchoseDpiProtocol.TryParse(frame, wired, out int dpi, out int index, out int slots,
                    out diagnostic))
            {
                diagnostic = "MCHOSE DPI allInfo 解析被拒（" +
                             Convert.ToHexString(frame.AsSpan(0, Math.Min(24, frame.Length))) + "）";
                return MchoseDpi.Unknown;
            }
            return new MchoseDpi(dpi, index, slots, MchoseDpiProtocol.ReadSlots(frame));
        }
        catch (Exception ex)
        {
            diagnostic = "MCHOSE DPI 读取异常: " + ex.Message;
            return MchoseDpi.Unknown;
        }
        finally { CloseHandle(h); }
    }

    internal readonly record struct MchoseDpi(int Dpi, int Index, int Slots, int[] Values)
    {
        internal static readonly MchoseDpi Unknown = new(-1, -1, 0, new int[6]);
    }
}
