using System;
using System.Threading.Tasks;
using MouseDock.Services;
using NAudio.CoreAudioApi;
using WinForms = System.Windows.Forms;

namespace MouseDock;

public partial class App
{
    internal static AudioHotkeys AudioKeys { get; private set; }
    private static bool switchingInput, switchingOutput;

    private static async void CycleAudio(DataFlow flow)
    {
        bool input = flow == DataFlow.Capture;
        if (_exiting || (input ? switchingInput : switchingOutput)) return;
        if (input) switchingInput = true;
        else switchingOutput = true;
        AudioActionResult result;
        try
        {
            result = await Task.Run(() => WindowsAudioRouting.Cycle(flow));
        }
        catch
        {
            result = new(false, "音频设备不可用，请检查连接后重试。");
        }
        finally
        {
            if (input) switchingInput = false;
            else switchingOutput = false;
        }
        if (_exiting || AudioKeys == null) return;
        SettingsView?.ShowAudioResult(result.Message);
        try
        {
            _tray?.ShowBalloonTip(1800, input ? "MouseDock · 输入设备" : "MouseDock · 输出设备",
                result.Message, result.Success ? WinForms.ToolTipIcon.Info : WinForms.ToolTipIcon.Warning);
        }
        catch (InvalidOperationException) { /* 托盘可能正在重建。 */ }
    }
}
