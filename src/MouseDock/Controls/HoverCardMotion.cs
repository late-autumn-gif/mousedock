using System;
using System.Diagnostics;
using System.Windows;

namespace MouseDock.Controls;

internal sealed class HoverCardMotion
{
    private const double MaxTilt = 5 * Math.PI / 180;
    private const double ResetDurationMs = 180;
    private double lastStrength;
    private long leaveStarted;

    internal Point Pointer { get; private set; }
    internal double Strength => leaveStarted == 0 ? lastStrength
        : lastStrength * Math.Pow(1 - Math.Min(1, Stopwatch.GetElapsedTime(leaveStarted).TotalMilliseconds / ResetDurationMs), 3);

    internal bool Follow(Point pointer)
    {
        if (Pointer == pointer && lastStrength == 1 && leaveStarted == 0) return false;
        Pointer = pointer;
        lastStrength = 1;
        leaveStarted = 0;
        return true;
    }

    internal bool Leave()
    {
        if (lastStrength == 0 || leaveStarted != 0) return false;
        leaveStarted = Stopwatch.GetTimestamp();
        return true;
    }

    internal void Reset()
    {
        lastStrength = 0;
        leaveStarted = 0;
    }

    internal Point[] Outline(Rect bounds, double radius, double strength)
    {
        var center = new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
        double x = Math.Clamp((Pointer.X - center.X) / (bounds.Width / 2), -1, 1);
        double y = Math.Clamp((Pointer.Y - center.Y) / (bounds.Height / 2), -1, 1);
        double length = Math.Sqrt(x * x + y * y);
        double angle = SystemParameters.ClientAreaAnimation ? MaxTilt * Math.Min(length, 1) * strength : 0;
        var direction = length > 0 ? new Vector(x / length, y / length) : default;
        double focalLength = 4 * Math.Max(bounds.Width, bounds.Height);
        radius = Math.Min(radius, Math.Min(bounds.Width, bounds.Height) / 2);
        Point[] corners =
        [
            new(bounds.Right - radius, bounds.Bottom - radius),
            new(bounds.Left + radius, bounds.Bottom - radius),
            new(bounds.Left + radius, bounds.Top + radius),
            new(bounds.Right - radius, bounds.Top + radius)
        ];

        // 先绕与指针方向垂直的轴旋转，再透视投影。对角悬停时总旋转角仍限制为 5°。
        var points = new Point[24];
        double sine = Math.Sin(angle);
        double cosine = Math.Cos(angle);
        for (int corner = 0; corner < corners.Length; corner++)
        {
            for (int sample = 0; sample < 6; sample++)
            {
                double arc = (corner + sample / 5d) * Math.PI / 2;
                var point = corners[corner] + new Vector(Math.Cos(arc) * radius, Math.Sin(arc) * radius);
                var offset = point - center;
                double along = offset * direction;
                double scale = focalLength / (focalLength - along * sine);
                points[corner * 6 + sample] = center + (offset + direction * (along * (cosine - 1))) * scale;
            }
        }

        return points;
    }
}
