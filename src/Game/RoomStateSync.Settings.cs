using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using ExitGames.Client.Photon;
using Photon.Realtime;

namespace RoomTools.Game;

internal sealed partial class RoomStateSync
{
    // 房主发送当前共享配置；枚举按名称传输，避免不同版本的数值顺序产生误读。
    private Hashtable ReadSettings()
    {
        var values = new Hashtable();
        foreach (var (key, entry) in settings)
            values[key] = entry.SettingType.IsEnum ? entry.BoxedValue.ToString() : entry.BoxedValue;
        return values;
    }

    // 客机只接受已注册配置、匹配类型且通过范围校验的值。
    private Dictionary<string, object> ValidateSettings(Hashtable values)
    {
        var valid = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var (key, entry) in settings)
        {
            if (!values.TryGetValue(key, out var received) || received == null)
                continue;
            var type = entry.SettingType;
            if (type.IsEnum && received is string name && name.Length <= 64
                && Enum.TryParse(type, name, out var parsed))
                received = parsed;
            if (received.GetType() == type && (!type.IsEnum || Enum.IsDefined(type, received))
                && (received is not float real || float.IsFinite(real))
                && entry.Description.AcceptableValues?.IsValid(received) != false)
                valid.Add(key, received);
        }
        return valid;
    }

    // 房主升级规则只传输固定长度和合法上限，损坏的数据整批丢弃。
    private static bool ValidRules(int[] values)
    {
        if (values.Length != TeamUpgrades.Attributes.Length + 1 || values[0] is not (0 or 1))
            return false;
        for (int i = 1; i < values.Length; i++)
            if (values[i] < 0 || values[i] > TeamUpgrades.Attributes[i - 1].Maximum)
                return false;
        return true;
    }

    // 客机按 ActorNumber 还原房主进度，重复玩家、未知玩家和非法阶段都会使整批数据失效。
    private static Dictionary<int, (LoadingStatus.Stage Phase, int Seconds)>? ReadProgress(Room room, int[] values)
    {
        if (values.Length == 0 || values.Length % 3 != 0 || values.Length / 3 > room.PlayerCount)
            return null;
        var rows = new Dictionary<int, (LoadingStatus.Stage, int)>(values.Length / 3);
        for (int i = 0; i < values.Length; i += 3)
        {
            int actor = values[i];
            int phase = values[i + 1];
            int seconds = values[i + 2];
            bool validPhase = phase is >= 0 and <= (int)LoadingStatus.Stage.Ready or (int)LoadingStatus.Stage.Intro;
            if (room.GetPlayer(actor, false) == null || !validPhase || seconds < 0
                || !rows.TryAdd(actor, ((LoadingStatus.Stage)phase, seconds)))
                return null;
        }
        return rows;
    }
}
