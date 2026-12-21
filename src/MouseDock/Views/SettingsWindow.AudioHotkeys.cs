using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MouseDock.Services;
using NAudio.CoreAudioApi;

namespace MouseDock.Views;

public partial class SettingsWindow
{
    private Button recordingKey;
    private AudioHotkeys audioKeys;

    private void InitAudioKeys(AudioHotkeys keys)
    {
        audioKeys = keys;
        PreviewKeyDown += RecordAudioKey;
        Deactivated += (_, _) => CancelRecording();
        IsVisibleChanged += (_, _) => { if (!IsVisible) CancelRecording(); };
        PreviewMouseDown += (_, e) =>
        {
            if (recordingKey != null && !recordingKey.IsMouseOver) CancelRecording();
        };
    }

    private DataFlow FlowFor(Button button) =>
        button == InputKeyButton || button == ClearInputKey ? DataFlow.Capture : DataFlow.Render;

    private void UpdateAudioKeys(string status = null)
    {
        Update(InputKeyButton, ClearInputKey);
        Update(OutputKeyButton, ClearOutputKey);
        AudioKeyStatus.Text = status ?? "点击按钮后按组合键，Esc 取消。运行时可在任意窗口循环切换 Windows 默认音频设备。";

        void Update(Button button, Button clear)
        {
            var flow = FlowFor(button);
            string saved = audioKeys?.Saved(flow) ?? "";
            bool conflict = audioKeys?.Unavailable(flow) == true;
            button.Content = button == recordingKey ? "请按组合键…" :
                saved.Length == 0 ? "绑定快捷键" : conflict ? "未启用 · 重新绑定" : saved.Replace("+", " + ");
            button.ToolTip = conflict ? $"{saved} 未生效，请检查快捷键冲突后重新绑定" : "点击后按下新的快捷键";
            button.IsEnabled = audioKeys != null;
            clear.IsEnabled = saved.Length > 0;
            System.Windows.Automation.AutomationProperties.SetName(button,
                (flow == DataFlow.Capture ? "切换输入设备，" : "切换输出设备，") + button.Content);
        }
    }

    internal void ShowAudioResult(string message)
    {
        if (IsVisible && PageBehavior.IsVisible && recordingKey == null) AudioKeyStatus.Text = message;
    }

    private void OnBindAudioKey(object sender, RoutedEventArgs e)
    {
        if (audioKeys == null) return;
        if (recordingKey == sender) { CancelRecording(); return; }
        recordingKey = (Button)sender;
        recordingKey.Focus();
        // 已注册的键会先到达 WM_HOTKEY，录制时接收它，不触发音频切换。
        audioKeys.Capture = CommitAudioKey;
        UpdateAudioKeys("按 Ctrl 或 Alt 加字母、数字或方向键，也可按功能键（F12 除外）。Esc 取消。");
    }

    private void CancelRecording()
    {
        if (recordingKey == null) return;
        audioKeys.Capture = null;
        recordingKey = null;
        UpdateAudioKeys();
    }

    private void RecordAudioKey(object sender, KeyEventArgs e)
    {
        if (recordingKey == null) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
        if (key == Key.Tab && (Keyboard.Modifiers & ~ModifierKeys.Shift) == 0) { CancelRecording(); return; }
        e.Handled = true;
        if (e.IsRepeat || key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or
            Key.RightShift or Key.LWin or Key.RWin) return;
        if (key == Key.Escape) { CancelRecording(); return; }
        CommitAudioKey(new AudioShortcut(key, Keyboard.Modifiers));
    }

    private bool CommitAudioKey(AudioShortcut key)
    {
        if (recordingKey == null) return false;
        ChangeAudioKey(FlowFor(recordingKey), key);
        return true;
    }

    private void OnClearAudioKey(object sender, RoutedEventArgs e) => ChangeAudioKey(FlowFor((Button)sender), null);

    private void ChangeAudioKey(DataFlow flow, AudioShortcut? chord)
    {
        var error = audioKeys.Change(flow, chord);
        if (error != null) { UpdateAudioKeys(error); return; }
        CancelRecording();
        OnSettingsSaveCompleted(true);
        string target = flow == DataFlow.Capture ? "输入" : "输出";
        UpdateAudioKeys(chord == null ? $"已清除切换{target}设备的快捷键。" : $"已绑定 {chord}，按下可切换到下一个{target}设备。");
    }
}
