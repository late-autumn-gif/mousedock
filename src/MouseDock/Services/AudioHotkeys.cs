using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using MouseDock.Models;
using NAudio.CoreAudioApi;

namespace MouseDock.Services;

internal readonly record struct AudioShortcut(Key Key, ModifierKeys Modifiers)
{
    internal bool Valid =>
        (Modifiers & ~(ModifierKeys.Alt | ModifierKeys.Control | ModifierKeys.Shift)) == 0 &&
        !(Key == Key.F4 && Modifiers == ModifierKeys.Alt) &&
        (Key is >= Key.F1 and <= Key.F11 or >= Key.F13 and <= Key.F24 ||
         (Modifiers.HasFlag(ModifierKeys.Control) || Modifiers.HasFlag(ModifierKeys.Alt)) &&
         Key is >= Key.A and <= Key.Z or >= Key.D0 and <= Key.D9 or >= Key.NumPad0 and <= Key.NumPad9
             or Key.Left or Key.Up or Key.Right or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown or Key.Space);

    internal int VirtualKey => KeyInterop.VirtualKeyFromKey(Key);
    public override string ToString() =>
        (Modifiers.HasFlag(ModifierKeys.Control) ? "Ctrl+" : "") +
        (Modifiers.HasFlag(ModifierKeys.Alt) ? "Alt+" : "") +
        (Modifiers.HasFlag(ModifierKeys.Shift) ? "Shift+" : "") +
        (Key is >= Key.D0 and <= Key.D9 ? (Key - Key.D0).ToString() : Key.ToString());

    internal static bool TryParse(string text, out AudioShortcut shortcut)
    {
        shortcut = default;
        if (string.IsNullOrEmpty(text) || text.Length > 40) return false;
        var parts = text.Split('+');
        var name = parts[^1];
        if (name.Length == 1 && char.IsAsciiDigit(name[0])) name = "D" + name;
        if (!Enum.TryParse<Key>(name, out var key)) return false;
        var modifiers = ModifierKeys.None;
        for (int i = 0; i < parts.Length - 1; i++)
            modifiers |= parts[i] switch { "Ctrl" => ModifierKeys.Control, "Alt" => ModifierKeys.Alt,
                "Shift" => ModifierKeys.Shift, _ => ModifierKeys.Windows };
        shortcut = new(key, modifiers);
        return shortcut.Valid && shortcut.ToString() == text;
    }
}

// 与设备通知共用隐藏窗口。只向系统注册用户指定的组合，不拦截全局键盘输入。
internal sealed class AudioHotkeys : IDisposable
{
    private readonly HwndSource source;
    private readonly AppSettings settings;
    private readonly Func<int, AudioShortcut, bool> register;
    private readonly Action<int> unregister;
    private readonly Dictionary<DataFlow, (int Id, AudioShortcut Shortcut)> active = new();
    private bool disposed;
    private const uint NoRepeat = 0x4000;
    internal Func<AudioShortcut, bool> Capture { get; set; }
    internal event Action<DataFlow> Pressed;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hwnd, int id);

    internal AudioHotkeys(AppSettings settings, HwndSource source,
        Func<int, AudioShortcut, bool> register = null, Action<int> unregister = null)
    {
        this.settings = settings;
        this.source = source;
        this.register = register ?? ((id, chord) =>
            RegisterHotKey(source.Handle, id, (uint)chord.Modifiers | NoRepeat, (uint)chord.VirtualKey));
        this.unregister = unregister ?? (id => UnregisterHotKey(source.Handle, id));
        source?.AddHook(OnMessage);
        foreach (var flow in new[] { DataFlow.Capture, DataFlow.Render })
            if (AudioShortcut.TryParse(Saved(flow), out var chord)) Change(flow, chord, restore: true);
    }

    internal string Saved(DataFlow flow) =>
        (flow == DataFlow.Capture ? settings.InputHotkey : settings.OutputHotkey) ?? "";
    internal bool Unavailable(DataFlow flow) => Saved(flow).Length > 0 && !active.ContainsKey(flow);

    private void Set(DataFlow flow, string text)
    {
        if (flow == DataFlow.Capture) settings.InputHotkey = text;
        else settings.OutputHotkey = text;
    }

    internal string Change(DataFlow flow, AudioShortcut? shortcut, bool restore = false)
    {
        if (disposed || flow is not (DataFlow.Capture or DataFlow.Render)) return "快捷键服务不可用。";
        bool hadOld = active.TryGetValue(flow, out var old);
        if (hadOld && shortcut == old.Shortcut) return null;
        // 使用两个交替的 ID。新键注册、保存均成功后才释放原键，冲突时不会丢失原绑定。
        int first = flow == DataFlow.Capture ? 0x4D10 : 0x4D12;
        int id = hadOld && old.Id == first ? first + 1 : first;
        if (shortcut is { } chord)
        {
            if (!chord.Valid) return "请按 Ctrl 或 Alt 加字母、数字或方向键，也可使用功能键（F12 除外）。";
            var other = flow == DataFlow.Capture ? DataFlow.Render : DataFlow.Capture;
            if (active.TryGetValue(other, out var used) && used.Shortcut == chord)
                return "输入和输出设备需要使用不同的快捷键。";
            if (!register(id, chord)) return "该快捷键已被占用或系统保留，请换一个组合。";
        }
        if (!restore)
        {
            string previous = Saved(flow);
            Set(flow, shortcut?.ToString() ?? "");
            if (!SettingsStore.TrySave(settings))
            {
                Set(flow, previous);
                if (shortcut.HasValue) unregister(id);
                return "保存失败，已保留原来的快捷键。";
            }
        }
        if (hadOld) unregister(old.Id);
        if (shortcut is { } next) active[flow] = (id, next);
        else active.Remove(flow);
        return null;
    }

    internal IntPtr OnMessage(IntPtr hwnd, int message, IntPtr code, IntPtr data, ref bool handled)
    {
        if (disposed || message != 0x0312) return IntPtr.Zero;
        foreach (var (flow, item) in active)
        {
            // 重绑或清除后，忽略消息队列中残留的旧组合。
            if (code != item.Id || (data.ToInt64() & ~(long)NoRepeat) !=
                ((item.Shortcut.VirtualKey << 16) | (int)item.Shortcut.Modifiers)) continue;
            handled = true;
            if (Capture?.Invoke(item.Shortcut) != true) Pressed?.Invoke(flow);
            break;
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        source?.RemoveHook(OnMessage);
        foreach (var item in active.Values) unregister(item.Id);
        active.Clear();
        Capture = null;
        Pressed = null;
    }
}
