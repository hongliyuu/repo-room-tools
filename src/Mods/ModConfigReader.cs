using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;

namespace RoomTools.Mods;

internal static class ModConfigReader
{
    internal static IEnumerable<KeyValuePair<ConfigDefinition, ConfigEntryBase>> Read(LoadedMod mod) =>
        mod.Config ?? Enumerable.Empty<KeyValuePair<ConfigDefinition, ConfigEntryBase>>();

    internal static bool IsSupported(ConfigEntryBase entry) =>
        entry.SettingType == typeof(bool) || entry.SettingType.IsEnum
        || entry.SettingType == typeof(string) || entry.SettingType == typeof(int)
        || entry.SettingType == typeof(float) || entry.SettingType == typeof(double);

    internal static bool TrySave(ConfigEntryBase entry, object value)
    {
        if (entry.Description.AcceptableValues?.IsValid(value) == false)
            return false;
        try
        {
            entry.BoxedValue = value;
            entry.ConfigFile.Save();
            return true;
        }
        catch
        {
            return false;
        }
    }
}
