using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RoomTools.Game;

internal static class ScenePlacement
{
    // 为玩家和物品操作提供以当前位置为中心的环形候选点。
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
    // 选择可落地且坡度满足要求的地面，忽略触发器。
    internal static bool TryLandingFloor(Vector3 candidate, int terrain, float minimumSlope, out RaycastHit floor)
    {
        // Probe from below low ceilings first, then check for a higher step.
        const QueryTriggerInteraction ignoreTriggers = QueryTriggerInteraction.Ignore;
        return (Physics.Raycast(candidate + Vector3.up * 0.45f, Vector3.down, out floor, 1.7f, terrain, ignoreTriggers)
                || Physics.Raycast(candidate + Vector3.up * 1.25f, Vector3.down, out floor, 0.8f, terrain, ignoreTriggers))
            && floor.normal.y >= minimumSlope;
    }
    // 从卡车房间体积中收集按距离排序的候选位置。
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
    // 按预制体碰撞体、朝向和缩放计算组合包围盒。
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
