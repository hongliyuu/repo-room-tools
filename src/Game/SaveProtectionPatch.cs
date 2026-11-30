using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using RoomTools.Features.Saves;
using UnityEngine;

namespace RoomTools.Game;

internal static class SaveProtectionPatch
{
    private static readonly FieldInfo? ActiveSave = AccessTools.Field(typeof(StatsManager), "saveFileCurrent");
    private static readonly FieldInfo? LobbyType = AccessTools.Field(typeof(GameManager), "lobbyType");
    private static readonly FieldInfo? PreviousLevel = AccessTools.Field(typeof(RunManager), "levelPrevious");

    internal static string? ActiveSlot(StatsManager stats) => ActiveSave?.GetValue(stats) as string;

    internal static void Install(Harmony harmony)
    {
        if (ActiveSave == null || LobbyType == null || PreviousLevel == null)
            throw new MissingFieldException("Save slot, lobby type or previous level field unavailable.");
        harmony.PatchAll(typeof(PreventAutomaticDeletion));
        harmony.PatchAll(typeof(CheckpointWrite));
        harmony.PatchAll(typeof(KeepCheckpointCharge));
        harmony.PatchAll(typeof(SeparateRunAfterArena));
    }

    // The game's automatic check owns no save or load work. Manual deletion bypasses it.
    [HarmonyPatch(typeof(DataDirector), "SaveDeleteCheck", typeof(bool))]
    private static class PreventAutomaticDeletion
    {
        private static bool Prefix() => false;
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

                // The native arena reset reuses the active slot. Reserve a new name before the next run can save.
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
            // OnSceneSwitch tries to copy the failed scene's charger into the restored run.
            if (WipeRestartPatch.RestartingAfterWipe && statName == "chargingStationChargeTotal"
                && StatsManager.instance && StatsManager.instance.runStats.TryGetValue(statName, out int savedCharge))
                value = savedCharge;
        }
    }
}
