using System.Linq;
using BepInEx.Logging;
using Photon.Realtime;
using RoomTools.Features.Players;

namespace RoomTools.Game;

// 管理员只提交目录类型、名称和预制体路径；房主按当前目录重新解析，避免客机伪造对象引用。
internal static class AdminSpawnActions
{
    internal static bool Execute(Player sender, int kind, string name, string path, int quantity, int destination,
        int teammate, ManualLogSource logger)
    {
        if (!System.Enum.IsDefined(typeof(SpawnCatalog.Kind), kind) || quantity <= 0)
            return false;
        var entry = SpawnCatalog.Read((SpawnCatalog.Kind)kind).FirstOrDefault(candidate =>
            candidate.Name == name || candidate.Prefabs.Any(prefab => prefab.ResourcePath == path));
        if (entry == null)
            return false;

        var roster = new System.Collections.Generic.List<PlayerSummary>();
        PlayerRoster.ReadInto(roster);
        var target = roster.FirstOrDefault(player => player.ActorNumber == teammate);
        var result = SceneSpawning.Spawn(entry, quantity, (SceneSpawning.Destination)destination,
            target.ActorNumber > 0 ? target : null, logger);
        return result.Created > 0;
    }
}
