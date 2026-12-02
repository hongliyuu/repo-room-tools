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
    private static readonly FieldInfo? CurrentPoint = AccessTools.Field(typeof(RoundDirector), "extractionPointCurrent");
    private static readonly FieldInfo? AllCompleted = AccessTools.Field(typeof(RoundDirector), "allExtractionPointsCompleted");
    private static readonly FieldInfo? State = AccessTools.Field(typeof(ExtractionPoint), "currentState");
    private static readonly FieldInfo? PendingState = AccessTools.Field(typeof(ExtractionPoint), "stateSetTo");
    private static readonly FieldInfo? Goal = AccessTools.Field(typeof(RoundDirector), "haulGoal");
    private static readonly FieldInfo? PointGoal = AccessTools.Field(typeof(ExtractionPoint), "haulGoal");
    private static readonly FieldInfo? PointGoalReady = AccessTools.Field(typeof(ExtractionPoint), "haulGoalFetched");
    private static readonly FieldInfo? EnemySpawned = AccessTools.Field(typeof(EnemyParent), "Spawned");
    private static readonly FieldInfo? ValueSet = AccessTools.Field(typeof(ValuableObject), "dollarValueSet");
    private static readonly FieldInfo? Value = AccessTools.Field(typeof(ValuableObject), "dollarValueCurrent");
    private static readonly FieldInfo? Discovered = AccessTools.Field(typeof(ValuableObject), "discovered");
    private static readonly FieldInfo? Death = AccessTools.Field(typeof(PlayerAvatar), "deadSet");
    private static readonly FieldInfo? Health = AccessTools.Field(typeof(PlayerHealth), "health");
    private static readonly FieldInfo? MaxHealth = AccessTools.Field(typeof(PlayerHealth), "maxHealth");

    internal static bool IsSupported => LateJoinLevelPatches.IsSupported && Points != null && PointsFetched != null
        && Active != null && CurrentPoint != null && AllCompleted != null && State != null && PendingState != null
        && Goal != null && PointGoal != null && PointGoalReady != null
        && EnemySpawned != null && ValueSet != null && Value != null && Discovered != null
        && Death != null && Health != null && MaxHealth != null;

    // 等待交货的点位可以同步给后来者，正在切换状态或结算的点位等稳定后再接纳。
    internal static bool CanAdmit
    {
        get
        {
            var director = RoundDirector.instance;
            if (!IsSupported || !director || PointsFetched?.GetValue(director) is not true
                || AllCompleted?.GetValue(director) is not false
                || Points?.GetValue(director) is not List<GameObject> points || points.Count == 0)
                return false;

            var active = ActivePoint();
            if (Active?.GetValue(director) is true && (!active || !points.Contains(active!.gameObject)))
                return false;

            foreach (var entry in points)
            {
                if (!entry || !entry.TryGetComponent<ExtractionPoint>(out var point)
                    || PendingState?.GetValue(point) is not ExtractionPoint.State.None)
                    return false;
                if (point != active && State?.GetValue(point) is not (ExtractionPoint.State.Idle or ExtractionPoint.State.Complete))
                    return false;
            }
            return true;
        }
    }

    internal static int ActiveExtractionViewId() => ActivePoint() is { } point && point
        && point.TryGetComponent<PhotonView>(out var view) ? view.ViewID : 0;

    private static ExtractionPoint? ActivePoint()
    {
        var director = RoundDirector.instance;
        return director && Active?.GetValue(director) is true
            && CurrentPoint?.GetValue(director) is ExtractionPoint { isActiveAndEnabled: true } point && point
            && State?.GetValue(point) is ExtractionPoint.State.Active
            && PendingState?.GetValue(point) is ExtractionPoint.State.None
            && PointGoalReady?.GetValue(point) is true
            && point.TryGetComponent<PhotonView>(out var view) && view.ViewID != 0
            && director.TryGetComponent<PhotonView>(out var directorView) && directorView.ViewID != 0
            ? point : null;
    }

    // 新玩家生成前，通过原版 RPC 补发货值、已发现状态、提取目标和已计入货物。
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

    // 只补发加入前已完成的点位，加入后完成的点位走原版实时 RPC。
    internal static void SyncCompletedExtractions(LevelGenerator scene, Player player, int[]? completedExtractions)
    {
        if (completedExtractions == null)
            return;

        foreach (var id in completedExtractions)
        {
            var view = PhotonView.Find(id);
            if (view && view.gameObject.scene == scene.gameObject.scene
                && view.TryGetComponent<ExtractionPoint>(out var point) && State?.GetValue(point) is ExtractionPoint.State.Complete)
                view.RPC(nameof(ExtractionPoint.StateSetRPC), player, ExtractionPoint.State.Complete);
        }
    }

    // 生成确认后恢复原版的点位锁定、开启状态及组队货值目标。
    internal static void SyncActiveExtraction(LevelGenerator scene, Player player, int viewId)
    {
        if (viewId == 0 || ActivePoint() is not { } point
            || point.gameObject.scene != scene.gameObject.scene
            || !point.TryGetComponent<PhotonView>(out var view) || view.ViewID != viewId
            || PointGoal?.GetValue(point) is not int goal
            || !RoundDirector.instance.TryGetComponent<PhotonView>(out var directorView))
            return;

        directorView.RPC("ExtractionPointActivateRPC", player, viewId);
        view.RPC(nameof(ExtractionPoint.StateSetRPC), player, ExtractionPoint.State.Active);
        view.RPC("HaulGoalSetRPC", player, goal);
    }

    internal static void SyncAfterSpawn(LevelGenerator scene, Player player)
    {
        foreach (var enemy in Object.FindObjectsByType<EnemyParent>(FindObjectsSortMode.None))
        {
            if (enemy.gameObject.scene == scene.gameObject.scene && EnemySpawned?.GetValue(enemy) is true
                && enemy.photonView && enemy.photonView.ViewID != 0)
                enemy.photonView.RPC("SpawnRPC", player);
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
