using BepInEx.Logging;
using RoomTools.Game;
using UnityEngine;

namespace RoomTools.Features.Saves;

internal sealed class RunCheckpoints
{
    private readonly ManualLogSource logger;
    private LevelGenerator? checkpointCheckedFor;

    internal RunCheckpoints(ManualLogSource logger, bool available)
    {
        this.logger = logger;
        Available = available;
    }

    internal bool Available { get; }
    internal void Reset() => checkpointCheckedFor = null;

    // 等关卡生成且有存活玩家后检查当前档位，缺少检查点时写入首份存档。
    internal void EnsureFirstCheckpoint()
    {
        var generator = LevelGenerator.Instance;
        var stats = StatsManager.instance;
        if (!Available || !generator || !generator.Generated || generator == checkpointCheckedFor
            || !RoundControls.CanEdit || !PlayerRoster.IsActiveRound() || !stats
            || !PlayerRoster.HasLivingPlayer())
            return;

        checkpointCheckedFor = generator;
        try
        {
            string? slot = SaveProtectionPatch.ActiveSlot(stats);
            if (string.IsNullOrEmpty(slot))
            {
                if (GameManager.Multiplayer() && (RoomControls.HostRoom is not { } room
                    || RoomControls.PublicRoomName(room) == null))
                    return;
                SemiFunc.SaveFileCreate();
                slot = SaveProtectionPatch.ActiveSlot(stats);
            }
            if (string.IsNullOrEmpty(slot))
                return;

            if (!SaveFiles.HasCheckpoint(Application.persistentDataPath, slot))
                stats.SaveFileSave();
            logger.LogInfo($"Active save slot={slot}, checkpointExists={SaveFiles.HasCheckpoint(Application.persistentDataPath, slot)}.");
        }
        catch (System.Exception error)
        {
            logger.LogWarning($"Could not establish the first checkpoint: {error}");
        }
    }

    // 团灭重开只读关数匹配的检查点，避免把其他关的进度套到正在重开的地图。
    internal void RestoreCheckpoint(RunManager run)
    {
        var stats = StatsManager.instance;
        if (!Available || !stats
            || SaveProtectionPatch.ActiveSlot(stats) is not { Length: > 0 } slot)
            return;

        try
        {
            string gameData = Application.persistentDataPath;
            if (!SaveFiles.HasCheckpoint(gameData, slot)
                || !int.TryParse(stats.SaveFileGetRunLevel(slot, string.Empty), out int savedLevel)
                || savedLevel != run.levelsCompleted)
            {
                logger.LogWarning($"No checkpoint for level {run.levelsCompleted + 1} in {slot}. Restarting the current map with live run stats.");
                return;
            }

            stats.LoadGame(slot, stats.SaveFileGetBackups(folderName: slot, rootPath: System.IO.Path.Combine(gameData, "saves")));
            logger.LogInfo($"Restored save slot={slot}, restarting {run.levelCurrent.name}, level={savedLevel + 1}.");
        }
        catch (System.Exception error)
        {
            logger.LogWarning($"Could not restore checkpoint {slot}: {error}");
        }
    }
}
