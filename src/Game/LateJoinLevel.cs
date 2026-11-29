using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;

namespace RoomTools.Game;

internal static class LateJoinLevel
{
    private static readonly FieldInfo? Points = AccessTools.Field(typeof(RoundDirector), "extractionPointList");
    private static readonly FieldInfo? PointsFetched = AccessTools.Field(typeof(RoundDirector), "extractionPointsFetched");
    private static readonly FieldInfo? Active = AccessTools.Field(typeof(RoundDirector), "extractionPointActive");
    private static readonly FieldInfo? AllCompleted = AccessTools.Field(typeof(RoundDirector), "allExtractionPointsCompleted");
    private static readonly FieldInfo? State = AccessTools.Field(typeof(ExtractionPoint), "currentState");
    private static readonly FieldInfo? PendingState = AccessTools.Field(typeof(ExtractionPoint), "stateSetTo");
    private static readonly FieldInfo? Goal = AccessTools.Field(typeof(RoundDirector), "haulGoal");
    private static readonly FieldInfo? EnemySpawned = AccessTools.Field(typeof(EnemyParent), "Spawned");
    private static readonly FieldInfo? ValueSet = AccessTools.Field(typeof(ValuableObject), "dollarValueSet");
    private static readonly FieldInfo? Value = AccessTools.Field(typeof(ValuableObject), "dollarValueCurrent");
    private static readonly FieldInfo? Discovered = AccessTools.Field(typeof(ValuableObject), "discovered");
    private static readonly FieldInfo? Death = AccessTools.Field(typeof(PlayerAvatar), "deadSet");
    private static readonly FieldInfo? Health = AccessTools.Field(typeof(PlayerHealth), "health");
    private static readonly FieldInfo? MaxHealth = AccessTools.Field(typeof(PlayerHealth), "maxHealth");

    internal static bool IsSupported => LateJoinLevelPatches.IsSupported && Points != null && PointsFetched != null
        && Active != null && AllCompleted != null && State != null && PendingState != null
        && Goal != null && EnemySpawned != null && ValueSet != null && Value != null && Discovered != null
        && Death != null && Health != null && MaxHealth != null;

    internal static bool CanAdmit
    {
        get
        {
            var director = RoundDirector.instance;
            if (!IsSupported || !director || PointsFetched?.GetValue(director) is not true
                || Active?.GetValue(director) is not false || AllCompleted?.GetValue(director) is not false
                || Points?.GetValue(director) is not List<GameObject> points || points.Count == 0)
                return false;

            foreach (var entry in points)
            {
                if (!entry || !entry.TryGetComponent<ExtractionPoint>(out var point)
                    || State?.GetValue(point) is not (ExtractionPoint.State.Idle or ExtractionPoint.State.Complete)
                    || PendingState?.GetValue(point) is not ExtractionPoint.State.None)
                    return false;
            }
            return true;
        }
    }

    internal static void SyncBeforeSpawn(LevelGenerator scene, Player player)
    {
        foreach (var item in Object.FindObjectsByType<ValuableObject>(FindObjectsSortMode.None))
        {
            if (item.gameObject.scene != scene.gameObject.scene || !item.TryGetComponent<PhotonView>(out var view)
                || view.ViewID == 0 || ValueSet?.GetValue(item) is not true || Value?.GetValue(item) is not float value)
                continue;

            view.RPC(nameof(ValuableObject.DollarValueSetRPC), player, value);
            if (Discovered?.GetValue(item) is true)
                view.RPC("DiscoverRPC", player);
        }

        var director = RoundDirector.instance;
        if (director && director.TryGetComponent<PhotonView>(out var roundView) && roundView.ViewID != 0
            && Goal?.GetValue(director) is int goal)
            roundView.RPC("StartRoundRPC", player, goal);

        if (director)
        {
            foreach (var entry in director.dollarHaulList)
                if (entry && entry.TryGetComponent<PhotonView>(out var view) && view.ViewID != 0)
                    view.RPC(nameof(ValuableObject.AddToDollarHaulListRPC), player);
        }
    }

    internal static int[] CompletedExtractions()
    {
        var completed = new List<int>();
        if (RoundDirector.instance && Points?.GetValue(RoundDirector.instance) is List<GameObject> points)
        {
            foreach (var entry in points)
                if (entry && entry.TryGetComponent<ExtractionPoint>(out var point)
                    && State?.GetValue(point) is ExtractionPoint.State.Complete
                    && entry.TryGetComponent<PhotonView>(out var view) && view.ViewID != 0)
                    completed.Add(view.ViewID);
        }
        return completed.ToArray();
    }

    internal static void SyncAfterSpawn(LevelGenerator scene, Player player, int[]? completedExtractions)
    {
        foreach (var enemy in Object.FindObjectsByType<EnemyParent>(FindObjectsSortMode.None))
        {
            if (enemy.gameObject.scene == scene.gameObject.scene && EnemySpawned?.GetValue(enemy) is true
                && enemy.photonView && enemy.photonView.ViewID != 0)
                enemy.photonView.RPC("SpawnRPC", player);
        }

        if (completedExtractions == null)
            return;

        // Extractors completed after admission already reach the newcomer through the live RPC.
        foreach (var id in completedExtractions)
        {
            var view = PhotonView.Find(id);
            if (view && view.gameObject.scene == scene.gameObject.scene
                && view.TryGetComponent<ExtractionPoint>(out var point) && State?.GetValue(point) is ExtractionPoint.State.Complete)
                view.RPC(nameof(ExtractionPoint.StateSetRPC), player, ExtractionPoint.State.Complete);
        }
    }

    internal static void SyncTeammate(PlayerAvatar teammate, Player player)
    {
        var health = teammate.playerHealth;
        if (health && health.TryGetComponent<PhotonView>(out var view) && view.ViewID != 0
            && Health?.GetValue(health) is int current && MaxHealth?.GetValue(health) is int maximum && maximum > 0)
            view.RPC(nameof(PlayerHealth.UpdateHealthRPC), player, current, maximum, false, false);

        if (Death?.GetValue(teammate) is true)
            teammate.photonView.RPC(nameof(PlayerAvatar.PlayerDeathRPC), player, -1);
    }
}
