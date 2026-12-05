using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;

namespace RoomTools.Features.Settings;

internal static class RoomToolsConfigStore
{
    private static readonly HashSet<string> PreservedKeys = new(StringComparer.Ordinal)
    {
        "Moderation/PermanentBans",
        "Moderation/Administrators",
        "Room/LastPublicRoomName"
    };

    // 恢复功能配置默认值，但保留本地管理名单和历史房间信息，避免一次操作清掉权限数据。
    internal static bool TryRestoreDefaults(ConfigFile config, out int restored)
    {
        var entries = config
            .Where(pair => !PreservedKeys.Contains(Key(pair.Key)))
            .Select(pair => pair.Value)
            .ToArray();
        var changed = entries
            .Where(entry => !Equals(entry.BoxedValue, entry.DefaultValue))
            .Select(entry => (Entry: entry, Value: entry.BoxedValue))
            .ToArray();

        restored = changed.Length;
        if (changed.Length == 0)
            return true;

        try
        {
            foreach (var change in changed)
                change.Entry.BoxedValue = change.Entry.DefaultValue;
            config.Save();
            return true;
        }
        catch
        {
            foreach (var change in changed)
                change.Entry.BoxedValue = change.Value;
            try { config.Save(); } catch { }
            restored = 0;
            return false;
        }
    }

    private static string Key(ConfigDefinition definition) => definition.Section + "/" + definition.Key;
}
