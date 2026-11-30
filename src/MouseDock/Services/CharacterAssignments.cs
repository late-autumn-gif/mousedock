using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using MouseDock.Models;

namespace MouseDock.Services;

public static class CharacterAssignments
{
    private static readonly string[] Characters = { "rei", "asuka", "peek" };
    private static bool Valid(string character) => Characters.Contains(character);

    public static bool SetDefault(AppSettings settings, string character)
    {
        if (!Valid(character) || settings.ReferenceCharacter == character) return false;
        settings.ReferenceCharacter = character;
        return true;
    }

    public static void SetForDevice(AppSettings settings, string deviceId, string character)
    {
        ResetForDevice(settings, deviceId);
        settings.DeviceCharacters ??= new(StringComparer.OrdinalIgnoreCase);
        settings.DeviceCharacters[deviceId] = character;
        settings.ManualCharacterDeviceIds ??= new(StringComparer.OrdinalIgnoreCase);
        settings.ManualCharacterDeviceIds.Add(deviceId);
    }

    internal static string DeviceOverride(AppSettings settings, DeviceInfo device) =>
        !string.IsNullOrWhiteSpace(device?.Id) &&
        settings.ManualCharacterDeviceIds?.Contains(device.Id, StringComparer.OrdinalIgnoreCase) == true
            ? settings.DeviceCharacters?.FirstOrDefault(p =>
                string.Equals(p.Key, device.Id, StringComparison.OrdinalIgnoreCase) && Valid(p.Value)).Value
            : null;

    internal static void ResetForDevice(AppSettings settings, string deviceId)
    {
        settings.ManualCharacterDeviceIds?.RemoveWhere(id => string.Equals(id, deviceId, StringComparison.OrdinalIgnoreCase));
        if (settings.DeviceCharacters == null) return;
        foreach (var id in settings.DeviceCharacters.Keys.Where(id =>
            string.Equals(id, deviceId, StringComparison.OrdinalIgnoreCase)).ToArray())
            settings.DeviceCharacters.Remove(id);
    }

    public static string Resolve(AppSettings settings, DeviceInfo device) => DeviceOverride(settings, device) ??
        (Valid(settings.ReferenceCharacter) ? settings.ReferenceCharacter : "rei");

    public static string CacheKey(AppSettings settings) => JsonSerializer.Serialize(
        (settings.DeviceCharacters ?? new()).Where(p =>
            settings.ManualCharacterDeviceIds?.Contains(p.Key, StringComparer.OrdinalIgnoreCase) == true)
        .OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase));
}
