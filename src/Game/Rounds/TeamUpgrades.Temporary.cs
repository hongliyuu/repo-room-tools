using System;
using System.Collections.Generic;
using System.Linq;

namespace RoomTools.Game;

internal sealed partial class TeamUpgrades
{
    internal int ReadPlayerLevel(int index, string id) => StatsManager.instance
        ? Attributes[index].Levels(StatsManager.instance).GetValueOrDefault(id) : 0;
    internal int? TemporaryLevel(int index, string id) =>
        temporary.TryGetValue((id, index), out var entry) ? entry.Level : null;
    internal IEnumerable<(string Id, int Index, int Level)> TemporaryEntries =>
        temporary.Select(entry => (entry.Key.Id, entry.Key.Index, entry.Value.Level));

    // 临时值只在本局内存中保存；清除时恢复到设置临时值前的基准。
    internal bool SetTemporary(PlayerAvatar avatar, int index, int level)
    {
        if (!CanEdit || !avatar || (uint)index >= (uint)Attributes.Length)
            return false;
        string id = SemiFunc.PlayerGetSteamID(avatar);
        if (string.IsNullOrEmpty(id))
            return false;
        var attribute = Attributes[index];
        var levels = attribute.Levels(StatsManager.instance);
        int current = levels.GetValueOrDefault(id);
        if (level < 0 || level > attribute.Maximum)
            return false;
        int baseline = temporary.TryGetValue((id, index), out var previous) ? previous.Baseline : current;
        temporary[(id, index)] = (baseline, level);
        SetPlayerLevel(attribute, avatar, id, current, level, null);
        logger.LogInfo($"Temporary upgrade set: player={id}, attribute={attribute.Name}, level={level}.");
        return true;
    }

    internal bool ClearTemporary(string id, int index)
    {
        if (!CanEdit || string.IsNullOrEmpty(id) || (uint)index >= (uint)Attributes.Length
            || !temporary.Remove((id, index), out var entry))
            return false;
        var attribute = Attributes[index];
        var avatar = SemiFunc.PlayerAvatarGetFromSteamID(id);
        if (avatar && avatar)
        {
            int current = attribute.Levels(StatsManager.instance).GetValueOrDefault(id);
            SetPlayerLevel(attribute, avatar, id, current, Math.Min(entry.Baseline, attribute.Maximum), null);
        }
        logger.LogInfo($"Temporary upgrade cleared: player={id}, attribute={attribute.Name}.");
        return true;
    }

    internal bool ClearAllTemporary()
    {
        if (!CanEdit || temporary.Count == 0)
            return false;
        foreach (var entry in temporary.Keys.ToArray())
            ClearTemporary(entry.Id, entry.Index);
        return true;
    }

    internal bool HasTemporary(int index, string id) => temporary.ContainsKey((id, index));
}
