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
                if (FindBounds(asset, Quaternion.identity) is not { } footprint)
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
            ? TruckCandidates(origin).Select(candidate => (candidate.Position, Volume: (Collider?)candidate.Volume))
            : NearbyCandidates(origin, facing, firstRadius, 6f).Select(candidate => (candidate, Volume: (Collider?)null));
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

    internal static IEnumerable<Vector3> NearbyCandidates(Vector3 origin, Quaternion facing, float firstRadius, float maxRadius)
    {
        for (float radius = firstRadius; radius <= maxRadius; radius += 0.45f)
        {
            int samples = Mathf.Clamp(Mathf.CeilToInt(2f * Mathf.PI * radius / 0.45f), 12, 72);
            for (int index = 0; index < samples; index++)
            {
                int step = (index + 1) / 2 * (index % 2 == 0 ? 1 : -1);
                var direction = facing * Quaternion.Euler(0f, step * (360f / samples), 0f) * Vector3.forward;
                yield return origin + direction * radius;
            }
        }
    }

    internal static bool TryLandingFloor(Vector3 candidate, int terrain, float minimumSlope, out RaycastHit floor)
    {
        // Probe from below low ceilings first, then check for a higher step.
        const QueryTriggerInteraction ignoreTriggers = QueryTriggerInteraction.Ignore;
        return (Physics.Raycast(candidate + Vector3.up * 0.45f, Vector3.down, out floor, 1.7f, terrain, ignoreTriggers)
                || Physics.Raycast(candidate + Vector3.up * 1.25f, Vector3.down, out floor, 0.8f, terrain, ignoreTriggers))
            && floor.normal.y >= minimumSlope;
    }

    internal static IEnumerable<(Vector3 Position, Collider Volume)> TruckCandidates(Vector3 origin)
    {
        var candidates = new List<(Vector3 Position, Collider Volume)>();
        int roomLayer = LayerMask.NameToLayer("RoomVolume");
        foreach (var room in Object.FindObjectsByType<RoomVolume>(FindObjectsSortMode.None))
        {
            if (!room.isActiveAndEnabled || !room.Truck)
                continue;

            foreach (var collider in room.GetComponentsInChildren<Collider>())
            {
                if (!collider.enabled || collider.gameObject.layer != roomLayer
                    || collider.GetComponentInParent<RoomVolume>() != room
                    || collider is not (BoxCollider or SphereCollider or CapsuleCollider or MeshCollider { convex: true }))
                    continue;

                Bounds volume = collider.bounds;
                float floorHint = Mathf.Clamp(origin.y, volume.min.y, volume.max.y);
                candidates.Add((new Vector3(volume.center.x, floorHint, volume.center.z), collider));
                int columns = Mathf.Clamp(Mathf.CeilToInt(volume.size.x / 0.4f), 1, 32);
                int rows = Mathf.Clamp(Mathf.CeilToInt(volume.size.z / 0.4f), 1, 32);
                for (int row = 0; row < rows; row++)
                    for (int column = 0; column < columns; column++)
                    {
                        float x = volume.min.x + (column + 0.5f) * volume.size.x / columns;
                        float z = volume.min.z + (row + 0.5f) * volume.size.z / rows;
                        candidates.Add((new Vector3(x, floorHint, z), collider));
                    }
            }
        }
        return candidates.OrderBy(candidate => (candidate.Position - origin).sqrMagnitude);
    }

    private static bool SpawnBoxesOverlap(Vector3 offset, Vector3 size)
    {
        const float clearance = 0.04f;
        return Mathf.Abs(offset.x) < size.x + clearance
            && Mathf.Abs(offset.y) < size.y + clearance && Mathf.Abs(offset.z) < size.z + clearance;
    }

    internal static Bounds? FindBounds(GameObject asset, Quaternion rotation, Vector3? localScale = null)
    {
        Bounds? combined = null;
        var root = asset.transform;
        var scale = localScale ?? root.localScale;
        foreach (var collider in asset.GetComponentsInChildren<Collider>())
        {
            if (!collider.enabled || collider.isTrigger)
                continue;

            Bounds? shape = collider switch
            {
                BoxCollider box => new Bounds(box.center, box.size),
                SphereCollider sphere => new Bounds(sphere.center, Vector3.one * (sphere.radius * 2)),
                CapsuleCollider capsule => new Bounds(capsule.center,
                    Vector3.one * (capsule.radius * 2) + (capsule.direction == 0 ? Vector3.right
                        : capsule.direction == 1 ? Vector3.up : Vector3.forward) * Mathf.Max(0, capsule.height - capsule.radius * 2)),
                MeshCollider mesh when mesh.sharedMesh => mesh.sharedMesh.bounds,
                _ => null
            };
            if (shape is not { } bounds)
                continue;

            for (int x = 0; x < 2; x++)
                for (int y = 0; y < 2; y++)
                    for (int z = 0; z < 2; z++)
                    {
                        var corner = new Vector3(x == 0 ? bounds.min.x : bounds.max.x, y == 0 ? bounds.min.y : bounds.max.y,
                            z == 0 ? bounds.min.z : bounds.max.z);
                        var local = root.InverseTransformPoint(collider.transform.TransformPoint(corner));
                        var point = rotation * Vector3.Scale(local, scale);
                        var grown = combined ?? new Bounds(point, Vector3.zero);
                        grown.Encapsulate(point);
                        combined = grown;
                    }
        }
        return combined;
    }
}
