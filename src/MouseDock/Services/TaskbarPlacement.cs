using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace MouseDock.Services
{
    public static class TaskbarPlacement
    {
        public static double NormalizeSizePercent(double value) =>
            double.IsFinite(value) ? Math.Round(Math.Clamp(value, 50, 150)) : 100;

        public static Size ScaleContent(Size content, double sizePercent)
        {
            double scale = NormalizeSizePercent(sizePercent) / 100;
            return new Size(content.Width * scale, content.Height * scale);
        }

        public static double NormalizeIconOffset(double value) =>
            double.IsFinite(value) ? Math.Round(Math.Clamp(value, -300, 300)) : 0;

        public static bool TryFollow(Rect taskbar, uint edge, Size content, double dpiScale,
            Rect icons, IEnumerable<Rect> occupied, out Rect placement, double extraSpace = 0,
            double iconOffset = 0)
        {
            placement = Rect.Empty;
            if (!Valid(taskbar) || !Valid(icons) || !taskbar.IntersectsWith(icons) ||
                !double.IsFinite(content.Width) || !double.IsFinite(content.Height) ||
                content.Width <= 0 || content.Height <= 0 || !double.IsFinite(dpiScale) || dpiScale <= 0)
                return false;
            bool vertical = edge == 0 || edge == 2;
            double start = vertical ? taskbar.Top : taskbar.Left;
            double end = vertical ? taskbar.Bottom : taskbar.Right;
            double thickness = vertical ? taskbar.Width : taskbar.Height;
            double scale = Math.Min(dpiScale, thickness / content.Height);
            double length = content.Width * scale, height = content.Height * scale;
            double offset = NormalizeIconOffset(iconOffset) * dpiScale;
            double position = offset < 0
                ? (vertical ? icons.Top : icons.Left) - length + offset
                : (vertical ? icons.Bottom : icons.Right) + offset;
            double reserve = double.IsFinite(extraSpace) ? Math.Max(0, extraSpace) * dpiScale : 0;
            // Recovery space extends away from the icons without changing the saved gap.
            double reservedStart = position - (offset < 0 ? reserve : 0);
            double reservedEnd = position + length + (offset < 0 ? 0 : reserve);
            if (reservedStart < start || reservedEnd > end) return false;
            if (!IsClear(taskbar, vertical, reservedStart, reservedEnd,
                (occupied ?? Array.Empty<Rect>()).Append(icons))) return false;
            placement = vertical
                ? new Rect(taskbar.Left + (thickness - height) / 2, position, height, length)
                : new Rect(position, taskbar.Top + (thickness - height) / 2, length, height);
            return true;
        }

        public static bool TryPinToTray(Rect taskbar, uint edge, Size content, double dpiScale,
            Rect tray, IEnumerable<Rect> occupied, out Rect placement, double extraSpace = 0)
        {
            placement = Rect.Empty;
            if (!Valid(taskbar) || !Valid(tray) || !Valid(Rect.Intersect(taskbar, tray)) ||
                !double.IsFinite(content.Width) || !double.IsFinite(content.Height) ||
                content.Width <= 0 || content.Height <= 0 || !double.IsFinite(dpiScale) || dpiScale <= 0)
                return false;
            bool vertical = edge == 0 || edge == 2;
            double thickness = vertical ? taskbar.Width : taskbar.Height;
            double scale = Math.Min(dpiScale, thickness / content.Height);
            double length = Math.Floor(content.Width * scale);
            double height = content.Height * scale;
            // Snap toward the free space before native window rounding.
            double end = Math.Floor(vertical ? tray.Top : tray.Left);
            double position = end - length;
            double reserve = double.IsFinite(extraSpace) ? Math.Max(0, extraSpace) * dpiScale : 0;
            double reservedStart = position - reserve;
            if (length < 1 || reservedStart < (vertical ? taskbar.Top : taskbar.Left) ||
                !IsClear(taskbar, vertical, reservedStart, end, occupied ?? Array.Empty<Rect>()))
                return false;
            placement = vertical
                ? new Rect(taskbar.Left + (thickness - height) / 2, position, height, length)
                : new Rect(position, taskbar.Top + (thickness - height) / 2, length, height);
            return true;
        }

        internal static bool CanKeep(Rect placement, TaskbarLayoutSnapshot snapshot, bool pinToTray)
        {
            bool vertical = snapshot.Edge is 0 or 2;
            return IsClear(snapshot.Taskbar, vertical, vertical ? placement.Top : placement.Left,
                vertical ? placement.Bottom : placement.Right,
                snapshot.Occupied.Append(pinToTray ? snapshot.Tray : snapshot.Icons));
        }

        internal static bool TryFitNearTray(TaskbarLayoutSnapshot snapshot, Size preferred, Size minimum,
            double dpi, double extraSpace, out Rect placement)
        {
            placement = Rect.Empty;
            var taskbar = snapshot.Taskbar;
            var tray = snapshot.Tray;
            if (!Valid(taskbar) || !Valid(Rect.Intersect(taskbar, tray))) return false;

            bool vertical = snapshot.Edge is 0 or 2;
            double start = Math.Ceiling(vertical ? taskbar.Top : taskbar.Left);
            double end = Math.Floor(vertical ? tray.Top : tray.Left);
            double thickness = vertical ? taskbar.Width : taskbar.Height;
            double reserve = Math.Ceiling(extraSpace * dpi);
            double minLength = Math.Floor(minimum.Width * Math.Min(dpi, thickness / minimum.Height));
            double preferredLength = Math.Floor(preferred.Width * Math.Min(dpi, thickness / preferred.Height));
            var obstacles = snapshot.Occupied.Select(rect => Rect.Intersect(taskbar, rect)).Where(Valid)
                .Select(rect => (Start: Math.Floor(vertical ? rect.Top : rect.Left),
                    End: Math.Ceiling(vertical ? rect.Bottom : rect.Right)))
                .OrderByDescending(span => span.End).Append((Start: start, End: start));

            foreach (var obstacle in obstacles)
            {
                if (obstacle.Start >= end) continue;
                double length = Math.Min(preferredLength, end - obstacle.End - reserve);
                if (length >= Math.Max(1, minLength))
                {
                    double height = length * preferred.Height / preferred.Width;
                    placement = vertical
                        ? new Rect(taskbar.Left + (thickness - height) / 2, end - length, height, length)
                        : new Rect(end - length, taskbar.Top + (thickness - height) / 2, length, height);
                    return true;
                }
                end = obstacle.Start;
            }
            return false;
        }

        private static bool IsClear(Rect taskbar, bool vertical, double start, double end, IEnumerable<Rect> occupied)
        {
            foreach (var rect in occupied)
            {
                if (rect.IsEmpty) continue;
                if (!Valid(rect)) return false;
                if (!taskbar.IntersectsWith(rect)) continue;
                double obstacleStart = vertical ? rect.Top : rect.Left;
                double obstacleEnd = vertical ? rect.Bottom : rect.Right;
                // Touching an edge is valid at zero; only a positive overlap blocks it.
                if (start < obstacleEnd && end > obstacleStart) return false;
            }
            return true;
        }

        private static bool Valid(Rect rect) => !rect.IsEmpty && rect.Width > 0 && rect.Height > 0 &&
            double.IsFinite(rect.Left) && double.IsFinite(rect.Top) &&
            double.IsFinite(rect.Right) && double.IsFinite(rect.Bottom);

        public static bool IsFullscreen(Rect window, Rect monitor, bool maximized, string className,
            string processName = null) =>
            !maximized && className != "Progman" && className != "WorkerW" &&
            !IsShellSurface(className, processName) && window.Contains(monitor);

        internal static bool IsShellSurface(string className, string processName) =>
            string.Equals(processName, "StartMenuExperienceHost", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(processName, "SearchHost", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(processName, "SearchApp", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(processName, "ShellExperienceHost", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(processName, "ShellHost", StringComparison.OrdinalIgnoreCase) ||
            (string.Equals(processName, "explorer", StringComparison.OrdinalIgnoreCase) &&
                (className == "Windows.UI.Core.CoreWindow" || className == "XamlExplorerHostIslandWindow"));

        // Both taskbar styles keep their digits inside a single 40-DIP cell.
        public static Rect CalculateBadges(Rect taskbar,uint edge,int count,bool showNumber,double offset,double dpi)
        {
            return Calculate(taskbar, edge, new Size(Math.Max(1, count) * 40, 40), offset,
                double.IsFinite(dpi) ? dpi : 1);
        }

        // Taskbar bounds are physical pixels; content is horizontal length/thickness
        // in DIPs. Offset is a percentage of the remaining taskbar length.
        public static Rect Calculate(Rect taskbar, uint edge, Size content, double offsetPercent, double dpiScale)
        {
            bool vertical = edge == 0 || edge == 2;
            double thickness = vertical ? taskbar.Width : taskbar.Height;
            double length = vertical ? taskbar.Height : taskbar.Width;
            double scale = Math.Min(Math.Max(0.1, dpiScale),
                Math.Min(thickness / Math.Max(1, content.Height), length / Math.Max(1, content.Width)));
            double width = content.Width * scale;
            double height = content.Height * scale;
            double percent = double.IsFinite(offsetPercent) ? Math.Clamp(offsetPercent, 0, 100) : 0;
            double inset = Math.Max(0, length - width) * percent / 100.0;
            inset = Math.Min(inset, Math.Max(0, length - width));
            return vertical
                ? new Rect(taskbar.Left + (thickness - height) / 2, taskbar.Bottom - inset - width, height, width)
                : new Rect(taskbar.Left + inset, taskbar.Top + (thickness - height) / 2, width, height);
        }
    }
}
