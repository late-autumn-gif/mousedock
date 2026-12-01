using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;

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

    internal Matrix ContentTransform(Rect bounds, Rect content, double strength)
    {
        if (strength == 0 || content.Width < 1 || content.Height < 1) return Matrix.Identity;
        var projection = new Perspective(bounds, Pointer, strength);
        var origin = projection.Project(content.TopLeft);
        var across = (projection.Project(content.TopRight) - origin) / content.Width;
        var down = (projection.Project(content.BottomLeft) - origin) / content.Height;
        var translate = origin - content.TopLeft;
        return new Matrix(across.X, across.Y, down.X, down.Y, translate.X, translate.Y);
    }

    private readonly struct Perspective
    {
        private readonly Point center;
        private readonly Vector direction;
        private readonly double focalLength, sine, cosine;

        internal Perspective(Rect bounds, Point pointer, double strength)
        {
            center = new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
            double x = Math.Clamp((pointer.X - center.X) / (bounds.Width / 2), -1, 1);
            double y = Math.Clamp((pointer.Y - center.Y) / (bounds.Height / 2), -1, 1);
            double length = Math.Sqrt(x * x + y * y);
            double angle = SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast
                ? MaxTilt * Math.Min(length, 1) * strength : 0;
            direction = length > 0 ? new Vector(x / length, y / length) : default;
            focalLength = 1.12 * Math.Max(bounds.Width, bounds.Height);
            sine = Math.Sin(angle);
            cosine = Math.Cos(angle);
        }

        internal Point Project(Point point)
        {
            // 沿指针方向旋转并透视投影，使近端放大、远端缩小。
            var offset = point - center;
            double along = offset * direction;
            double scale = focalLength / (focalLength - along * sine);
            return center + (offset + direction * (along * (cosine - 1))) * scale;
        }
    }

    internal Point[] Outline(Rect bounds, double radius, double strength)
    {
        var projection = new Perspective(bounds, Pointer, strength);
        radius = Math.Min(radius, Math.Min(bounds.Width, bounds.Height) / 2);
        Point[] corners =
        [
            new(bounds.Right - radius, bounds.Bottom - radius),
            new(bounds.Left + radius, bounds.Bottom - radius),
            new(bounds.Left + radius, bounds.Top + radius),
            new(bounds.Right - radius, bounds.Top + radius)
        ];

        var points = new Point[24];
        for (int corner = 0; corner < corners.Length; corner++)
        {
            for (int sample = 0; sample < 6; sample++)
            {
                double arc = (corner + sample / 5d) * Math.PI / 2;
                var point = corners[corner] + new Vector(Math.Cos(arc) * radius, Math.Sin(arc) * radius);
                points[corner * 6 + sample] = projection.Project(point);
            }
        }

        return points;
    }
}
