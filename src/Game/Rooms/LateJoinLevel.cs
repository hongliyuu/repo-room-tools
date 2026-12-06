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
    private static readonly FieldInfo? EnemyBody = AccessTools.Field(typeof(EnemyParent), "Enemy");
    private static readonly FieldInfo? EnemyHealth = AccessTools.Field(typeof(Enemy), "Health");
    private static readonly FieldInfo? EnemyDead = AccessTools.Field(typeof(EnemyHealth), "dead");
    private static readonly FieldInfo? ValueSet = AccessTools.Field(typeof(ValuableObject), "dollarValueSet");
    private static readonly FieldInfo? Value = AccessTools.Field(typeof(ValuableObject), "dollarValueCurrent");
    private static readonly FieldInfo? Discovered = AccessTools.Field(typeof(ValuableObject), "discovered");
    private static readonly FieldInfo? Death = AccessTools.Field(typeof(PlayerAvatar), "deadSet");
    private static readonly FieldInfo? Health = AccessTools.Field(typeof(PlayerHealth), "health");
    private static readonly FieldInfo? MaxHealth = AccessTools.Field(typeof(PlayerHealth), "maxHealth");

    internal static bool IsSupported => LateJoinLevelPatches.SupportsExtractionCompletion && Points != null && PointsFetched != null
        && Active != null && CurrentPoint != null && AllCompleted != null && State != null && PendingState != null
        && Goal != null && PointGoal != null && PointGoalReady != null
        && EnemySpawned != null && EnemyBody != null && EnemyHealth != null && EnemyDead != null
        && ValueSet != null && Value != null && Discovered != null
        && Death != null && Health != null && MaxHealth != null;

    // 所有点位完成后停止接纳新玩家，已经进房的玩家仍可完成同步并随队撤离。
    internal static bool CanAdmit => CanSyncExtraction && AllCompleted?.GetValue(RoundDirector.instance) is false;

    internal static bool CanSyncExtraction
    {
        get
        {
            var director = RoundDirector.instance;
            if (!IsSupported || !director || PointsFetched?.GetValue(director) is not true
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

    // 地图就绪后补发已完成点位、当前点位及目标。
    internal static void SyncActiveExtraction(LevelGenerator scene, Player player)
    {
        SyncCompletedExtractions(scene, player);
        if (ActivePoint() is not { } point
            || point.gameObject.scene != scene.gameObject.scene
            || !point.TryGetComponent<PhotonView>(out var view)
            || PointGoal?.GetValue(point) is not int goal
            || !RoundDirector.instance.TryGetComponent<PhotonView>(out var directorView))
            return;

        directorView.RPC("ExtractionPointActivateRPC", player, view.ViewID);
        view.RPC(nameof(ExtractionPoint.StateSetRPC), player, ExtractionPoint.State.Active);
        view.RPC("HaulGoalSetRPC", player, goal);
    }

    // 已完成点位不随活跃点位重放，逐个把完成状态定向发给后来者，避免地图上仍显示未开启。
    private static void SyncCompletedExtractions(LevelGenerator scene, Player player)
    {
        if (RoundDirector.instance == null || State == null
            || Points?.GetValue(RoundDirector.instance) is not List<GameObject> points)
            return;
        foreach (var entry in points)
        {
            if (!entry || !entry.TryGetComponent<ExtractionPoint>(out var point) || !point
                || point.gameObject.scene != scene.gameObject.scene
                || State.GetValue(point) is not ExtractionPoint.State.Complete
                || !point.TryGetComponent<PhotonView>(out var view) || view.ViewID == 0)
                continue;
            view.RPC(nameof(ExtractionPoint.StateSetRPC), player, ExtractionPoint.State.Complete);
        }
    }

    // 只对仍在场的活体恢复显示。已退场或死亡的敌人保留原版生命周期。
    internal static void SyncAfterSpawn(LevelGenerator scene, Player player)
    {
        foreach (var enemy in Object.FindObjectsByType<EnemyParent>(FindObjectsSortMode.None))
        {
            if (enemy.gameObject.scene == scene.gameObject.scene && EnemySpawned?.GetValue(enemy) is true
                && enemy.EnableObject && enemy.EnableObject.activeInHierarchy
                && EnemyBody?.GetValue(enemy) is Enemy body && body
                && body.CurrentState != EnemyState.Despawn
                && (EnemyHealth?.GetValue(body) is not EnemyHealth health || !health || EnemyDead?.GetValue(health) is false)
                && enemy.photonView && enemy.photonView.ViewID != 0 && enemy.photonView.AmController)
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
