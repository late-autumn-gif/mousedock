using System;
using System.Collections.Generic;
using System.IO;
using MouseDock.Models;

namespace MouseDock.Services;

internal sealed record ReleaseNotes(string Version, IReadOnlyList<string> Features, IReadOnlyList<string> Devices,
    IReadOnlyList<string> Fixes, IReadOnlyList<string> Adjustments)
{
    internal static ReleaseNotes Current()
    {
        string version = UpdateService.CurrentVersionText;
        using var stream = typeof(ReleaseNotes).Assembly.GetManifestResourceStream("MouseDock.ReleaseNotes.md");
        if (stream == null) return new ReleaseNotes(version, [], [], [], []);
        using var reader = new StreamReader(stream);
        return Read(reader, version);
    }

    internal static ReleaseNotes Read(TextReader reader, string version)
    {
        var features = new List<string>();
        var devices = new List<string>();
        var fixes = new List<string>();
        var adjustments = new List<string>();
        List<string> section = null;
        bool matching = false;
        string heading = $"## MouseDock {version}";
        while (reader.ReadLine() is string line)
        {
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                if (matching) break;
                matching = line == heading || line.StartsWith(heading + "（", StringComparison.Ordinal) ||
                    line.StartsWith(heading + " ", StringComparison.Ordinal);
            }
            if (!matching) continue;
            if (line.StartsWith("### ", StringComparison.Ordinal))
                section = line.TrimEnd() switch
                {
                    "### 新功能" => features, "### 设备兼容性" => devices,
                    "### 修复" => fixes, "### 调整" => adjustments, _ => null
                };
            else if (section != null && line.StartsWith("- ", StringComparison.Ordinal))
                section.Add(line[2..].Trim());
        }
        return new ReleaseNotes(version, features, devices, fixes, adjustments);
    }

    internal static bool ObserveVersion(AppSettings settings, string currentVersion, bool existingProfile, Action show)
    {
        bool hasPrevious = System.Version.TryParse(settings.LastStartedAppVersion, out var previous);
        if (hasPrevious && System.Version.Parse(currentVersion) <= previous) return false;
        if (hasPrevious || existingProfile) show();
        settings.LastStartedAppVersion = currentVersion;
        return true;
    }
}
