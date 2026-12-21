using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Views;
using NAudio.CoreAudioApi;
using static MouseDock.Services.WindowsAudioRouting;

internal static class AudioShortcutChecks
{
    private static void Check(bool ok, string description)
    {
        if (!ok) throw new InvalidOperationException(description);
    }

    internal static void CycleEndpoints()
    {
        Endpoint[] devices = [new("c", "Speaker"), new("a", "Headset"), new("b", "Headset"), new("c", "Speaker")];
        foreach (var flow in new[] { DataFlow.Capture, DataFlow.Render })
        {
            string current = "a";
            var calls = new List<string>();
            Snapshot Read(DataFlow f) => f == flow ? new(MenuOrder(devices, current), current) : throw new InvalidOperationException();
            AudioActionResult Write(DataFlow f, Endpoint d)
            {
                Check(f == flow, "Changed the other audio direction");
                calls.Add(current = d.Id);
                return new(true, "");
            }
            for (int i = 0; i < 3; i++) Check(Cycle(flow, Read, Write).Success, "Switch failed");
            Check(calls.SequenceEqual(new[] { "b", "c", "a" }), "Cycle must reach every endpoint including duplicates");
            Check(!Cycle(flow, _ => new([], null), Write).Success &&
                !Cycle(flow, _ => new([devices[1]], "a"), Write).Success &&
                !Cycle(flow, _ => new([], null, "error"), Write).Success &&
                calls.Count == 3, "Missing, single, or unavailable endpoints triggered a switch");
            Check(Cycle(flow, _ => new([devices[0]], null), Write).Success && current == "c", "Missing default");
            Check(Cycle(flow, Read, (_, _) => new(false, "removed")).Message == "removed", "Lost switch failure");
        }
    }

    internal static void Bindings()
    {
        using var fixture = new AppearanceFixture();
        var saved = fixture.Settings;
        var registrations = new Dictionary<int, AudioShortcut>();
        bool Register(int id, AudioShortcut chord) => chord.Key != Key.Q && registrations.TryAdd(id, chord);
        void Remove(int id) => Check(registrations.Remove(id), "Released missing key");
        using var keys = new AudioHotkeys(saved, null, Register, Remove);
        var received = new List<DataFlow>();
        keys.Pressed += received.Add;
        var input = new AudioShortcut(Key.I, ModifierKeys.Control | ModifierKeys.Alt);
        var output = new AudioShortcut(Key.O, ModifierKeys.Control | ModifierKeys.Alt);
        bool Send(int id, AudioShortcut chord)
        {
            bool handled = false;
            keys.OnMessage(0, 0x0312, id, (chord.VirtualKey << 16) | (int)chord.Modifiers, ref handled);
            return handled;
        }
        Check(registrations.Count == 0, "A clean install must not register keys");
        foreach (var name in new[] { "Ctrl+Alt+I", "Ctrl+1", "Alt+NumPad8", "Ctrl+Shift+Right", "F8", "Shift+F9" })
            Check(AudioShortcut.TryParse(name, out var key) && key.ToString() == name, "Invalid round trip " + name);
        foreach (var name in new[] { "Ctrl+F12", "Alt+F4", "Win+A", "I", "Shift+K", "Ctrl+Ctrl+1", "123", "Ctrl+Delete", " " })
            Check(!AudioShortcut.TryParse(name, out _), "Unsafe binding accepted " + name);

        var window = new SettingsWindow(keys) { ShowActivated = false, ShowInTaskbar = false };
        fixture.Set("SettingsView", window);
        window.Show();
        window.SelectSection("behavior");
        TaskbarEmbeddingChecks.Pump(300);
        void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void KeyDown(Key key) => window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), 0, key)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        Click(window.InputKeyButton);
        KeyDown(Key.Escape);
        Check(keys.Capture == null && window.IsVisible, "Escape closed settings while recording");
        Click(window.InputKeyButton);
        KeyDown(Key.F8);
        Check(saved.InputHotkey == "F8" && keys.Capture == null, "Recording from the keyboard failed");
        Click(window.InputKeyButton);
        keys.Capture!(input);
        var first = registrations.Single();
        Click(window.OutputKeyButton);
        Check(Send(first.Key, input) && received.Count == 0 && window.AudioKeyStatus.Text.Contains("不同"),
            "A duplicate triggered the existing shortcut during recording");
        keys.Capture!(output);
        int second = registrations.Single(p => p.Value == output).Key;
        Check(Send(first.Key, input) && Send(second, output) && received.SequenceEqual(new[] { DataFlow.Capture, DataFlow.Render }),
            "Input or output did not dispatch");
        Check(!Send(first.Key, output), "Mismatched WM_HOTKEY was not rejected");
        Check(saved.Clone().InputHotkey == input.ToString() && SettingsStore.Load().OutputHotkey == output.ToString(),
            "Shortcut persistence failed");
        Check(keys.Change(DataFlow.Capture, new AudioShortcut(Key.Q, ModifierKeys.Control)) != null &&
            registrations.Count == 2 && registrations[first.Key] == input, "Conflict discarded old shortcut");
        string previous = SettingsStore.TestDirectory;
        SettingsStore.TestDirectory = SettingsStore.FilePath;
        try
        {
            Check(keys.Change(DataFlow.Capture, new AudioShortcut(Key.F6, ModifierKeys.None)) != null &&
                saved.InputHotkey == input.ToString() && registrations.Count == 2, "Save failure did not roll back");
        }
        finally { SettingsStore.TestDirectory = previous; }
        foreach (string mode in new[] { "light", "dark" })
        {
            saved.AppearanceMode = mode;
            var theme = Palette.ResolveTheme(saved);
            fixture.Set("Theme", theme);
            window.Width = mode == "light" ? 760 : 680;
            window.Reload();
            TaskbarEmbeddingChecks.Pump(220);
            var root = (FrameworkElement)window.Content;
            Check(window.OutputKeyButton.IsVisible && window.OutputKeyButton.ActualWidth >= 140 &&
                window.ClearOutputKey.TranslatePoint(new Point(window.ClearOutputKey.ActualWidth, 0), root).X <= root.ActualWidth,
                "Shortcut editor does not fit");
            Directory.CreateDirectory("artifacts/audio-hotkeys");
            var image = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            image.Render(root);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(image));
            using var stream = File.Create($"artifacts/audio-hotkeys/{mode}.png");
            png.Save(stream);
        }
        Click(window.OutputKeyButton);
        window.SelectSection("display");
        Check(keys.Capture == null, "Recording survived page switch");
        window.SelectSection("behavior");
        Click(window.ClearInputKey);
        Check(!Send(first.Key, input) && saved.InputHotkey == "" && saved.OutputHotkey == output.ToString(),
            "Clear did not isolate input");
        Click(window.OutputKeyButton);
        window.Hide();
        Check(keys.Capture == null, "Recording survived closing settings");
        keys.Dispose();
        Check(registrations.Count == 0, "Exit leaked a registration");
        using var restored = new AudioHotkeys(SettingsStore.Load(), null, Register, Remove);
        Check(registrations.Single().Value == output, "Failed to restore keys on restart");
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

    internal static void Native()
    {
        using var fixture = new AppearanceFixture();
        using var events = new DeviceChangeListener(fixture.Battery);
        var source = HwndSource.FromHwnd(events.Handle);
        var chord = new AudioShortcut(Key.F23, ModifierKeys.Control | ModifierKeys.Shift | ModifierKeys.Alt);
        using var keys = new AudioHotkeys(new AppSettings(), source);
        using var otherSource = new HwndSource(new HwndSourceParameters("Audio key test") { WindowStyle = 0, ParentWindow = (IntPtr)(-3) });
        using var other = new AudioHotkeys(new AppSettings(), otherSource);
        Check(keys.Change(DataFlow.Render, chord) == null && other.Change(DataFlow.Capture, chord) != null,
            "Expected a real registration conflict");
        int count = 0;
        keys.Pressed += flow => { if (flow == DataFlow.Render) count++; };
        SendMessage(events.Handle, 0x0312, 0x4D12, (chord.VirtualKey << 16) | (int)chord.Modifiers);
        Check(count == 1, "Hidden window failed to dispatch WM_HOTKEY");
        keys.Dispose();
        Check(other.Change(DataFlow.Capture, chord) == null, "Shortcut was not released");
    }
}
