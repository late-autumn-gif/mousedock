using System;
using System.Linq;
using MouseDock.Models;

namespace MouseDock.Services;

public static class CharacterAssignments
{
    private static readonly string[] Characters = { "rei", "asuka", "peek" };
    private static bool Valid(string character) => Characters.Contains(character);

    internal static string[] Selected(AppSettings settings)
    {
        var selected = settings.SelectedCharacters?.Where(Valid).Distinct().ToArray();
        return selected?.Length > 0 ? selected : [Valid(settings.ReferenceCharacter) ? settings.ReferenceCharacter : "rei"];
    }

    internal static bool SetSelected(AppSettings settings, string character, bool enabled)
    {
        var selected = Selected(settings);
        if (!Valid(character) || selected.Contains(character) == enabled || (!enabled && selected.Length == 1))
            return false;
        settings.SelectedCharacters = enabled ? [.. selected, character] : selected.Where(c => c != character).ToArray();
        settings.ReferenceCharacter = settings.SelectedCharacters[0];
        return true;
    }

    public static string Resolve(AppSettings settings, int deviceIndex = 0)
    {
        var selected = Selected(settings);
        return selected[Math.Max(0, deviceIndex) % selected.Length];
    }

    public static string CacheKey(AppSettings settings) => string.Join(",", Selected(settings));
}
