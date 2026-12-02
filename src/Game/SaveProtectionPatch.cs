using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using RoomTools.Features.Saves;
using UnityEngine;

namespace RoomTools.Game;

internal static class SaveProtectionPatch
{
    private static readonly FieldInfo? ActiveSave = AccessTools.Field(typeof(StatsManager), "saveFileCurrent");
    private static readonly FieldInfo? LobbyType = AccessTools.Field(typeof(GameManager), "lobbyType");
    private static readonly FieldInfo? PreviousLevel = AccessTools.Field(typeof(RunManager), "levelPrevious");
    private static ConfigEntry<bool>? preventDeletion;

    internal static bool Available => preventDeletion != null;

    internal static string? ActiveSlot(StatsManager stats) => ActiveSave?.GetValue(stats) as string;

    internal static void Install(Harmony harmony, ConfigEntry<bool> preference)
    {
        if (ActiveSave == null || LobbyType == null || PreviousLevel == null)
            throw new MissingFieldException("Save slot, lobby type or previous level field unavailable.");
        harmony.PatchAll(typeof(PreventAutomaticDeletion));
        harmony.PatchAll(typeof(CheckpointWrite));
        harmony.PatchAll(typeof(KeepCheckpointCharge));
        harmony.PatchAll(typeof(SeparateRunAfterArena));
        preventDeletion = preference;
    }

    internal static void Uninstall() => preventDeletion = null;

    // 拦截原版自动删档检查。手动删除走独立入口。
    [HarmonyPatch(typeof(DataDirector), "SaveDeleteCheck", typeof(bool))]
    private static class PreventAutomaticDeletion
    {
        private static bool Prefix() => preventDeletion?.Value != true;
    }

    [HarmonyPatch(typeof(RunManager), "ResetProgress")]
    private static class SeparateRunAfterArena
    {
        private static void Postfix()
        {
            var stats = StatsManager.instance;
            if (!stats || !RunManager.instance || !SemiFunc.RunIsArena()
                || !SemiFunc.IsMasterClientOrSingleplayer() || ActiveSlot(stats) is not { Length: > 0 } previousSlot)
                return;

            try
            {
                if (!SaveFiles.HasCheckpoint(Application.persistentDataPath, previousSlot))
                    return;

                // 原版竞技场重置会复用当前档位，先为下一场预留新档名，避免覆盖已有检查点。
                var time = DateTime.Now;
                string nextSlot;
                do
                {
                    nextSlot = "REPO_SAVE_" + time.ToString("yyyy_MM_dd_HH_mm_ss", CultureInfo.InvariantCulture);
                    time = time.AddSeconds(1);
                }
                while (nextSlot == previousSlot || SaveFiles.HasCheckpoint(Application.persistentDataPath, nextSlot));
                stats.SaveFileCreate(nextSlot, false);
            }
            catch (Exception error)
            {
                Debug.LogWarning($"RoomTools could not reserve a new save slot after the arena: {error}");
            }
        }
    }

    [HarmonyPatch(typeof(StatsManager), nameof(StatsManager.SaveFileSave))]
    private static class CheckpointWrite
    {
        // 临时调整原版可写档的大厅类型。团灭重开时保护检查点，自建公开房正常进行时允许写档。
        private static void Prefix(StatsManager __instance,
            out (List<GameManager.LobbyTypes> Types, GameManager.LobbyTypes Mode, int OriginalIndex)? __state)
        {
            __state = null;
            if (!GameManager.instance || LobbyType?.GetValue(GameManager.instance) is not GameManager.LobbyTypes mode
                || __instance.savedLobbyTypes is not { } types)
                return;

            int index = types.IndexOf(mode);
            var run = RunManager.instance;
            bool arena = run && (SemiFunc.RunIsArena() || PreviousLevel?.GetValue(run) is Level previous
                && previous && SemiFunc.IsLevelArena(previous));
            bool protectFile = arena || WipeRestartPatch.RestartingAfterWipe;
            if (protectFile && index >= 0)
            {
                types.RemoveAt(index);
                __state = (types, mode, index);
            }
            else if (!protectFile && index < 0 && mode == GameManager.LobbyTypes.Public
                && RoomControls.HostRoom is { } room && !string.IsNullOrEmpty(RoomControls.PublicRoomName(room)))
            {
                types.Add(mode);
                __state = (types, mode, index);
            }
        }

        // 无论原版写档是否抛出异常，都恢复临时改动的大厅类型。
        private static void Finalizer(
            (List<GameManager.LobbyTypes> Types, GameManager.LobbyTypes Mode, int OriginalIndex)? __state)
        {
            if (__state is not { } change)
                return;
            if (change.OriginalIndex < 0)
                change.Types.Remove(change.Mode);
            else
                change.Types.Insert(change.OriginalIndex, change.Mode);
        }
    }

    [HarmonyPatch(typeof(PunManager), nameof(PunManager.SetRunStatSet))]
    private static class KeepCheckpointCharge
    {
        private static void Prefix(string statName, ref int value)
        {
            // 切场景时原版会带入失败关卡的充电站电量，重开期间改用检查点保存的电量。
            if (WipeRestartPatch.RestartingAfterWipe && statName == "chargingStationChargeTotal"
                && StatsManager.instance && StatsManager.instance.runStats.TryGetValue(statName, out int savedCharge))
                value = savedCharge;
        }
    }
}
