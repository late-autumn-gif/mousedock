using System;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace MouseDock.Services;

internal sealed class TaskbarChangeMonitor : IDisposable
{
    private delegate void WinEventCallback(IntPtr hook, uint type, IntPtr window,
        int objectId, int childId, uint threadId, uint time);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module,
        WinEventCallback callback, uint processId, uint threadId, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr GetDesktopWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string title);
    [DllImport("user32.dll")] private static extern bool IsChild(IntPtr parent, IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    private readonly Dispatcher _dispatcher;
    private readonly Action _update;
    private readonly Action _layoutChanged;
    private readonly WinEventCallback _callback;
    private readonly IntPtr _foregroundHook, _windowHook;
    private bool _queued, _disposed;

    public TaskbarChangeMonitor(Dispatcher dispatcher, Action update, Action layoutChanged = null)
    {
        _dispatcher = dispatcher;
        _update = update;
        _layoutChanged = layoutChanged;
        _callback = OnEvent;
        _foregroundHook = SetWinEventHook(3, 3, IntPtr.Zero, _callback, 0, 0, 0);
        _windowHook = SetWinEventHook(0x8000, 0x800B, IntPtr.Zero, _callback, 0, 0, 0);
    }

    private void OnEvent(IntPtr hook, uint type, IntPtr window, int objectId,
        int childId, uint threadId, uint time)
    {
        if (_disposed || _dispatcher.HasShutdownStarted) return;
        bool order = type == 0x8004 &&
            (objectId == 0 || (objectId == -4 && window == GetDesktopWindow()));
        var bar = FindWindow("Shell_TrayWnd", null);
        GetWindowThreadProcessId(window, out uint processId);
        bool taskbar = (type is 0x8000 or 0x8001 or 0x8002 or 0x8003 or 0x8004 or 0x800B) &&
            window != IntPtr.Zero && processId != Environment.ProcessId &&
            (window == bar || IsChild(bar, window));
        if (taskbar) _layoutChanged?.Invoke();
        if (_queued || (type != 3 && !order && !taskbar)) return;
        _queued = true;
        _dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() =>
        {
            _queued = false;
            if (!_disposed) _update();
        }));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_foregroundHook != IntPtr.Zero) UnhookWinEvent(_foregroundHook);
        if (_windowHook != IntPtr.Zero) UnhookWinEvent(_windowHook);
        GC.KeepAlive(_callback);
    }
}
