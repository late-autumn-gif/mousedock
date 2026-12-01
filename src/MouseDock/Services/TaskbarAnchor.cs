using System;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;

namespace MouseDock.Services
{
    internal static class TaskbarAnchor
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)]
        private struct AppBarData
        {
            public uint Size;
            public IntPtr Window;
            public uint Callback, Edge;
            public NativeRect Rect;
            public IntPtr Parameter;
        }

        [DllImport("shell32.dll")] private static extern UIntPtr SHAppBarMessage(uint message, ref AppBarData data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string className, string title);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out NativeRect rect);
        [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr window);
        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetParent(IntPtr window, IntPtr parent);
        [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr window, StringBuilder name, int length);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(
            IntPtr window, int attribute, out NativeRect rect, int size);
        [DllImport("user32.dll")] private static extern bool ScreenToClient(IntPtr window, ref NativePoint point);
        [DllImport("user32.dll")] private static extern IntPtr GetWindowDpiAwarenessContext(IntPtr window);
        [DllImport("user32.dll")] private static extern bool AreDpiAwarenessContextsEqual(IntPtr first, IntPtr second);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr window, int index, int value);

        private sealed class FailedAttachment
        {
            public IntPtr Window, Parent, WindowDpi, ParentDpi;
            public uint ParentProcessId;
        }
        private static readonly ConditionalWeakTable<Window, FailedAttachment> FailedAttachments = new();
        private const int ChildStyle = 0x40000000;
        private const int TopmostStyle = 0x00000008;
        private const uint OrderOnly = 0x0001 | 0x0002 | 0x0010 | 0x0200;
        private static readonly IntPtr Topmost = new(-1);
        private static readonly IntPtr NotTopmost = new(-2);

        private static Rect Convert(NativeRect r) =>
            new Rect(r.Left, r.Top, Math.Max(0, r.Right - r.Left), Math.Max(0, r.Bottom - r.Top));

        public static void Configure(Window window, bool clickThrough = false)
        {
            var handle = new WindowInteropHelper(window).Handle;
            // A tool window that never takes keyboard focus from the active application.
            SetWindowLong(handle, -20, GetWindowLong(handle, -20) | 0x08000000 | 0x00000080 |
                (clickThrough ? 0x00000020 : 0));
        }

        public static bool Detach(Window window)
        {
            var handle=new WindowInteropHelper(window).Handle;
            if(handle==IntPtr.Zero)return false;
            if(GetParent(handle)==IntPtr.Zero)return true;
            Marshal.SetLastPInvokeError(0);SetParent(handle,IntPtr.Zero);
            if(Marshal.GetLastPInvokeError()!=0)return false;
            int style=GetWindowLong(handle,-16);
            SetWindowLong(handle,-16,(style & ~ChildStyle) | unchecked((int)0x80000000));
            SetWindowPos(handle,IntPtr.Zero,0,0,0,0,0x0001|0x0002|0x0004|0x0010|0x0020);
            return GetParent(handle)==IntPtr.Zero;
        }

        internal static bool IsAttached(Window window)
        {
            var handle = new WindowInteropHelper(window).Handle;
            return handle != IntPtr.Zero && (GetWindowLong(handle, -16) & ChildStyle) != 0;
        }

        internal static bool AttachToExplorer(Window window, IntPtr parent)
        {
            // Build 26300 的 Explorer 接受子窗口，但实景合成会吞掉透明 WPF 子窗口。
            if (window.AllowsTransparency && Environment.OSVersion.Version.Build == 26300) return false;
            return Attach(window, parent);
        }

        public static bool Attach(Window window, IntPtr parent)
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero || parent == IntPtr.Zero || !IsWindow(parent)) return false;
            if (GetParent(handle) == parent) return true;
            var windowDpi = GetWindowDpiAwarenessContext(handle);
            var parentDpi = GetWindowDpiAwarenessContext(parent);
            GetWindowThreadProcessId(parent, out uint parentProcessId);
            // A denied native host is not retried every timer tick: demoting and restoring
            // the floating fallback would otherwise visibly flash even while nothing changed.
            if (FailedAttachments.TryGetValue(window, out var failed) &&
                failed.Window == handle && failed.Parent == parent && failed.ParentProcessId == parentProcessId &&
                failed.WindowDpi == windowDpi && failed.ParentDpi == parentDpi)
                return false;
            FailedAttachments.Remove(window);
            // Do not let cross-process parenting reset either process's DPI awareness.
            if (!AreDpiAwarenessContextsEqual(windowDpi, parentDpi)) return false;
            int style = GetWindowLong(handle, -16);
            SetWindowPos(handle, new IntPtr(-2), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
            SetWindowLong(handle, -16, (style & ~unchecked((int)0x80000000)) | ChildStyle);
            Marshal.SetLastPInvokeError(0);
            IntPtr previous = SetParent(handle, parent);
            if (previous == IntPtr.Zero && Marshal.GetLastPInvokeError() != 0)
            {
                SetWindowLong(handle, -16, style);
                FailedAttachments.Add(window, new FailedAttachment
                { Window = handle, Parent = parent, WindowDpi = windowDpi, ParentDpi = parentDpi,
                    ParentProcessId = parentProcessId });
                return false;
            }
            SetWindowPos(handle, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0020);
            return GetParent(handle) == parent;
        }

        public static bool TryGet(out Rect bounds, out uint edge, out double dpi)
            => TryGet(out bounds, out edge, out dpi, out _);

        internal static bool TryGet(out Rect bounds, out uint edge, out double dpi, out IntPtr taskbar)
        {
            bounds = Rect.Empty;
            edge = 3;
            dpi = 1;
            taskbar = FindWindow("Shell_TrayWnd", null);
            if (taskbar == IntPtr.Zero) return false;
            var data = new AppBarData { Size = (uint)Marshal.SizeOf<AppBarData>(), Window = taskbar };
            if (!GetWindowRect(taskbar, out var actual)) return false;
            // Use the live parent origin, including its auto-hide animation position.
            bounds = Convert(actual);
            if (SHAppBarMessage(5, ref data) != UIntPtr.Zero) // ABM_GETTASKBARPOS
                edge = data.Edge;
            else
            {
                // Explorer may expose its window before the appbar service is ready.
                var screen = System.Windows.Forms.Screen.FromHandle(taskbar).Bounds;
                edge = bounds.Width >= bounds.Height
                    ? (Math.Abs(bounds.Top - screen.Top) < Math.Abs(bounds.Bottom - screen.Bottom) ? 1u : 3u)
                    : (Math.Abs(bounds.Left - screen.Left) < Math.Abs(bounds.Right - screen.Right) ? 0u : 2u);
            }
            dpi = Math.Max(96, GetDpiForWindow(taskbar)) / 96.0;
            return bounds.Width > 0 && bounds.Height > 0;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string title);

        internal static System.Collections.Generic.Dictionary<IntPtr, Rect> VisibleTaskbars()
        {
            var result = new System.Collections.Generic.Dictionary<IntPtr, Rect>();
            Add(FindWindow("Shell_TrayWnd", null));
            IntPtr secondary = IntPtr.Zero;
            while ((secondary = FindWindowEx(IntPtr.Zero, secondary, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
                Add(secondary);
            return result;

            void Add(IntPtr handle)
            {
                if (handle == IntPtr.Zero || !IsWindowVisible(handle) || !GetWindowRect(handle, out var rect)) return;
                var bounds = Convert(rect);
                var screen = System.Windows.Forms.Screen.FromHandle(handle).Bounds;
                var overlap = Rect.Intersect(bounds, new Rect(screen.X, screen.Y, screen.Width, screen.Height));
                if (!overlap.IsEmpty && overlap.Width * overlap.Height >= bounds.Width * bounds.Height / 2 &&
                    overlap.Width > 0 && overlap.Height > 0) result[handle] = overlap;
            }
        }

        public static void Move(Window window, Rect bounds)
        {
            var handle = new WindowInteropHelper(window).Handle;
            var parent = GetParent(handle);
            var position = new NativePoint { X = (int)Math.Round(bounds.X), Y = (int)Math.Round(bounds.Y) };
            if (parent != IntPtr.Zero && !ScreenToClient(parent, ref position)) return;
            bool sameBounds = GetWindowRect(handle, out var current) &&
                current.Left == (int)Math.Round(bounds.X) && current.Top == (int)Math.Round(bounds.Y) &&
                current.Right - current.Left == (int)Math.Round(bounds.Width) &&
                current.Bottom - current.Top == (int)Math.Round(bounds.Height);
            if (!sameBounds)
                SetWindowPos(handle, IntPtr.Zero, position.X, position.Y,
                    Math.Max(1, (int)Math.Round(bounds.Width)), Math.Max(1, (int)Math.Round(bounds.Height)),
                    0x0004 | 0x0010 | 0x0200); // SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER
        }

        internal static void ClearOverlayTopmost(Window window)
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle != IntPtr.Zero && GetParent(handle) == IntPtr.Zero && IsTopmost(handle))
                SetWindowPos(handle, NotTopmost, 0, 0, 0, 0, OrderOnly);
        }

        private static bool IsTopmost(IntPtr handle) => (GetWindowLong(handle, -20) & TopmostStyle) != 0;

        internal static bool IsShellFlyoutForeground()
        {
            var foreground = GetForegroundWindow();
            if (foreground == IntPtr.Zero) return false;
            GetWindowThreadProcessId(foreground, out uint processId);
            if (processId == 0 || processId == Environment.ProcessId) return false;
            var name = new StringBuilder(128);
            GetClassName(foreground, name, name.Capacity);
            try
            {
                using var process = System.Diagnostics.Process.GetProcessById((int)processId);
                return TaskbarPlacement.IsShellSurface(name.ToString(), process.ProcessName);
            }
            catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }
            catch (System.ComponentModel.Win32Exception) { return false; }
        }

        internal static bool ForegroundCoversPlacement(IntPtr foreground, IntPtr strip, IntPtr taskbar, Rect placement)
        {
            if (foreground == IntPtr.Zero || foreground == strip || foreground == taskbar || !IsWindowVisible(foreground))
                return false;
            if (DwmGetWindowAttribute(foreground, 9, out var rect, Marshal.SizeOf<NativeRect>()) != 0 &&
                !GetWindowRect(foreground, out rect)) return false;
            var overlap = Rect.Intersect(Convert(rect), placement);
            if (overlap.IsEmpty || overlap.Width <= 0 || overlap.Height <= 0) return false;
            var name = new StringBuilder(128);
            GetClassName(foreground, name, name.Capacity);
            if (name.ToString() is "Progman" or "WorkerW") return false;
            if (taskbar == IntPtr.Zero) return true;

            // A foreground window can overlap the taskbar geometrically while sitting behind it.
            // Bound the walk because Explorer and other windows can change order concurrently.
            var above = taskbar;
            for (int i = 0; i < 256 && above != IntPtr.Zero; i++)
            {
                above = GetWindow(above, 3); // GW_HWNDPREV
                if (above == foreground) return true;
            }
            return false;
        }

        public static bool EnsureOrder(Window window, bool attached, bool alwaysOnTop, Rect placement, IntPtr taskbar = default)
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero) return false;
            if (attached)
            {
                // Moving above a sibling preserves the parent and the existing composition surface.
                if (GetWindow(handle, 3) != IntPtr.Zero)
                    SetWindowPos(handle, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
                return true;
            }
            if (alwaysOnTop && !IsTopmost(handle))
            {
                SetWindowPos(handle, Topmost, 0, 0, 0, 0, OrderOnly);
                return true;
            }
            if (taskbar == IntPtr.Zero) taskbar = FindWindow("Shell_TrayWnd", null);
            if (taskbar == IntPtr.Zero || !IsWindowVisible(taskbar) ||
                (!alwaysOnTop && ForegroundCoversPlacement(GetForegroundWindow(), handle, taskbar, placement)))
            {
                if (alwaysOnTop) return true;
                ClearOverlayTopmost(window);
                return false;
            }

            // The standalone fallback only joins the shell's band while the
            // taskbar is visible and the foreground window leaves this area free.
            bool shellTopmost = IsTopmost(taskbar);
            if (shellTopmost && !IsTopmost(handle))
            {
                var previous = GetWindow(taskbar, 3);
                SetWindowPos(handle, Topmost, 0, 0, 0, 0, OrderOnly);
                if (previous != IntPtr.Zero)
                    SetWindowPos(handle, previous, 0, 0, 0, 0, OrderOnly);
                return true;
            }
            if (!alwaysOnTop && !shellTopmost) ClearOverlayTopmost(window);
            // Repair only when the taskbar is above us, leaving its flyouts above both windows.
            // Explorer can move ahead of an overlay even while both retain WS_EX_TOPMOST.
            for (var above = GetWindow(handle, 3); above != IntPtr.Zero; above = GetWindow(above, 3))
            {
                if (above != taskbar) continue;
                var previous = GetWindow(taskbar, 3);
                if (!shellTopmost && (previous == IntPtr.Zero || IsTopmost(previous)))
                    previous = IntPtr.Zero;
                else if (previous == IntPtr.Zero)
                    previous = Topmost;
                if (!SetWindowPos(handle, previous, 0, 0, 0, 0, OrderOnly) && alwaysOnTop)
                    SetWindowPos(handle, Topmost, 0, 0, 0, 0, OrderOnly);
                break;
            }
            return true;
        }
    }
}
