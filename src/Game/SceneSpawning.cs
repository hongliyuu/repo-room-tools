using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Logging;
using HarmonyLib;
using Photon.Pun;
using RoomTools.Features.Players;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RoomTools.Game;

internal static class SceneSpawning
{
    internal enum Destination { Host, Teammate, Truck }

    // 标记 RoomTools 生成的箱子，提取时只对这些箱子做客机同步等待。
    internal const string SpawnMarker = "hongliyuu.roomtools.spawnedBox";

    private static readonly System.Reflection.FieldInfo? EnemyReady = AccessTools.Field(typeof(EnemyParent), "SetupDone");
    private static readonly System.Reflection.FieldInfo? EnemyFirstPoint = AccessTools.Field(typeof(EnemyParent), "firstSpawnPoint");
    private static readonly Func<PrefabRef, object[]?>? EnemySpawnData =
        AccessTools.DeclaredMethod(typeof(EnemyFloaterHalloweenState), "SpawnData", new[] { typeof(PrefabRef) })
            ?.CreateDelegate(typeof(Func<PrefabRef, object[]?>)) as Func<PrefabRef, object[]?>;

    internal static int Maximum(SpawnCatalog.Kind kind) => kind == SpawnCatalog.Kind.Enemies ? 5 : 10;

    // 装备沿用可读取物品的场景范围，贵重物和怪物仍需要普通关卡。
    internal static string? BlockReason(SpawnCatalog.Kind kind)
    {
        bool admin = RoomAdmins.CanAdminRequest;
        if (RoomControls.CurrentRoom != null && RoomControls.HostRoom == null && !admin)
            return "spawnHostOnly";
        if (!SceneItems.CanRead || (!RoundControls.CanEdit && !admin))
            return "spawnOutside";
        if (GameManager.Multiplayer() && !admin && (!PhotonNetwork.InRoom || !PhotonNetwork.IsMasterClient))
            return "spawnHostOnly";

        if (kind == SpawnCatalog.Kind.Enemies && (!EnemyDirector.instance || !RunManager.instance.levelCurrent.HasEnemies
            || EnemyReady == null || EnemyFirstPoint == null || EnemySpawnData == null))
            return "spawnEnemiesUnavailable";
        // 贵重物在商店也允许生成；敌人仍只允许在正式关卡生成。
        if (kind == SpawnCatalog.Kind.Valuables && !SemiFunc.RunIsLevel() && !SemiFunc.RunIsShop())
            return "spawnLevelOnly";
        if (kind == SpawnCatalog.Kind.Enemies && !SemiFunc.RunIsLevel())
            return "spawnLevelOnly";
        return null;
    }

    internal static bool CanUseTruck(SpawnCatalog.Kind kind) => kind != SpawnCatalog.Kind.Enemies && TruckSafetySpawnPoint.instance;

    internal static Transform? FindAnchor(SpawnCatalog.Kind kind, Destination destination, PlayerSummary? teammate)
    {
        if (destination == Destination.Truck)
            return CanUseTruck(kind) ? TruckSafetySpawnPoint.instance.transform : null;

        var avatar = destination == Destination.Host ? SemiFunc.PlayerAvatarLocal()
            : teammate is { } target ? PlayerRoster.ResolveAvatar(target) : null;
        return avatar && PlayerRoster.GetLife(avatar) == PlayerLife.Alive ? avatar.transform : null;
    }

    // 生成前检查权限、目标和预制体，再查找附近落点，最后返回实际生成数量及失败原因。
    internal static (int Created, string? Error) Spawn(SpawnCatalog.Entry entry, int quantity, Destination destination,
        PlayerSummary? teammate, ManualLogSource logger)
    {
        if (BlockReason(entry.Kind) is { } blocked)
            return (0, blocked);
        if (quantity < 1 || quantity > Maximum(entry.Kind) || entry.Prefabs.Length == 0)
            return (0, "spawnFailed");
        if (FindAnchor(entry.Kind, destination, teammate) is not { } anchor)
            return (0, "spawnLocationUnavailable");

        int created = 0;
        try
        {
            var prefabs = entry.Prefabs.Select(reference => (Reference: reference, Asset: reference.Prefab)).ToArray();
            bool enemies = entry.Kind == SpawnCatalog.Kind.Enemies;
            bool multiplayer = GameManager.Multiplayer();
            if (prefabs.Any(prefab => !prefab.Asset || (multiplayer && !prefab.Asset.TryGetComponent<PhotonView>(out _)))
                || (enemies && !prefabs.Any(prefab => prefab.Asset.TryGetComponent<EnemyParent>(out _))))
                return (0, "spawnPrefabUnavailable");

            Physics.SyncTransforms();
            if (enemies)
            {
                foreach (var point in FindEnemyPoints(anchor).Take(quantity))
                {
                    var group = new List<GameObject>();
                    try
                    {
                        foreach (var (reference, asset) in prefabs)
                        {
                            var spawned = Instantiate(reference, asset, point.transform.position, Quaternion.identity,
                                multiplayer, multiplayer ? EnemySpawnData!(reference) : null);
                            if (!spawned)
                                throw new InvalidOperationException($"Could not instantiate {reference.ResourcePath}.");
                            group.Add(spawned);
                            if (spawned.TryGetComponent<EnemyParent>(out var parent))
                            {
                                EnemyFirstPoint!.SetValue(parent, point);
                                EnemyReady!.SetValue(parent, true);
                                if (spawned.GetComponentInChildren<Enemy>() is { } enemy && enemy)
                                    enemy.EnemyTeleported(point.transform.position);
                            }
                        }
                    }
                    catch
                    {
                        foreach (var spawned in group)
                            if (multiplayer)
                                PhotonNetwork.Destroy(spawned);
                            else
                                Object.Destroy(spawned);
                        throw;
                    }
                    created++;
                }
            }
            else
            {
                var (reference, asset) = prefabs[0];
                var rotation = Quaternion.Euler(0, anchor.eulerAngles.y, 0) * asset.transform.rotation;
                if (ScenePlacement.FindBounds(asset, Quaternion.identity) is not { } footprint)
                    return (0, "spawnPrefabUnavailable");

                var positions = FindItemPositions(anchor, destination, footprint, rotation, quantity);
                // ItemAttributes.StartSetup removes the item volume's offset from the spawn origin.
                var volume = entry.Item ? asset.GetComponentInChildren<ItemVolume>() : null;
                var offset = volume ? rotation * Vector3.Scale(asset.transform.InverseTransformPoint(volume.transform.position),
                    asset.transform.localScale) : Vector3.zero;
                foreach (var position in positions)
                {
                    var data = multiplayer && asset.TryGetComponent<CosmeticWorldObject>(out _)
                        ? new object[] { SpawnMarker } : null;
                    var spawned = Instantiate(reference, asset, position + offset, rotation, multiplayer, data);
                    if (!spawned)
                        throw new InvalidOperationException($"Could not instantiate {reference.ResourcePath}.");
                    created++;
                    if (spawned.TryGetComponent<ValuableObject>(out var valuable))
                        valuable.DollarValueSetLogic();
                }
            }

            return (created, created == quantity ? null : "spawnNoSpace");
        }
        catch (Exception error)
        {
            logger.LogWarning($"Spawn failed for {entry.Name}: {error}");
            return (created, "spawnFailed");
        }
    }

    private static GameObject Instantiate(PrefabRef reference, GameObject asset, Vector3 position, Quaternion rotation,
        bool multiplayer, object[]? data) => multiplayer
        ? PhotonNetwork.InstantiateRoomObject(reference.ResourcePath, position, rotation, 0, data)
        : Object.Instantiate(asset, position, rotation);

    private static IEnumerable<LevelPoint> FindEnemyPoints(Transform anchor)
    {
        var origin = anchor.position;
        int solidLayers = Physics.DefaultRaycastLayers;
        return SemiFunc.LevelPointsGetAll().Where(point => point && !point.Truck && point.Room && !point.Room.Truck)
            .OrderBy(point =>
            {
                var offset = point.transform.position - origin;
                return offset.sqrMagnitude + offset.y * offset.y * 3f;
            })
            .Where(point =>
            {
                var feet = point.transform.position;
                return !Physics.CheckCapsule(feet + Vector3.up * 0.45f, feet + Vector3.up * 1.1f,
                    0.35f, solidLayers, QueryTriggerInteraction.Ignore);
            });
    }

    private static List<Vector3> FindItemPositions(Transform anchor, Destination destination, Bounds bounds,
        Quaternion rotation, int quantity)
    {
        var positions = new List<Vector3>(quantity);
        var centers = new List<Vector3>(quantity);
        var origin = anchor.position;
        var facing = Quaternion.Euler(0, anchor.eulerAngles.y, 0);
        int terrain = LayerMask.GetMask("Default");
        Vector3 extents = Vector3.Max(bounds.extents, Vector3.one * 0.02f);
        var inverseRotation = Quaternion.Inverse(rotation);
        var centerOffset = rotation * bounds.center;
        float bottomOffset = Mathf.Abs((rotation * Vector3.right).y) * extents.x
            + Mathf.Abs((rotation * Vector3.up).y) * extents.y
            + Mathf.Abs((rotation * Vector3.forward).y) * extents.z;
        float firstRadius = Mathf.Clamp(Mathf.Min(extents.x, extents.z) + 0.65f, 0.85f, 2f);
        var candidates = destination == Destination.Truck
            ? ScenePlacement.TruckCandidates(origin).Select(candidate => (candidate.Position, Volume: (Collider?)candidate.Volume))
            : ScenePlacement.NearbyCandidates(origin, facing, firstRadius, 6f).Select(candidate => (candidate, Volume: (Collider?)null));
        var floors = new List<(Vector3 Position, Collider? Volume)>();
        foreach (var (candidate, volume) in candidates)
        {
            if (!Physics.Raycast(candidate + Vector3.up, Vector3.down, out var floor, 2.5f, terrain,
                    QueryTriggerInteraction.Ignore))
                continue;
            TryAdd(floor.point, volume, 0f);
            if (positions.Count == quantity)
                return positions;
            floors.Add((floor.point, volume));
        }

        foreach (float lift in new[] { 0.35f, 0.7f, 1.15f })
        {
            foreach (var (floor, volume) in floors)
            {
                TryAdd(floor, volume, lift);
                if (positions.Count == quantity)
                    return positions;
            }
        }
        return positions;

        void TryAdd(Vector3 floor, Collider? truckVolume, float lift)
        {
            var center = floor + Vector3.up * (bottomOffset + 0.08f + lift);
            if ((truckVolume && (truckVolume.ClosestPoint(center) - center).sqrMagnitude > 0.01f)
                || centers.Any(other => SpawnBoxesOverlap(inverseRotation * (other - center), extents * 2f))
                || Physics.CheckBox(center, extents, rotation, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                || Physics.OverlapBox(center, extents, rotation, Physics.AllLayers,
                    QueryTriggerInteraction.Collide).Any(SceneItems.IsPitTrigger))
                return;
            centers.Add(center);
            positions.Add(center - centerOffset);
        }
    }


    private static bool SpawnBoxesOverlap(Vector3 offset, Vector3 size)
    {
        const float clearance = 0.04f;
        return Mathf.Abs(offset.x) < size.x + clearance
            && Mathf.Abs(offset.y) < size.y + clearance && Mathf.Abs(offset.z) < size.z + clearance;
    }
}
