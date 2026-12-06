using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace RoomTools.Game;

// 从关卡房间体积构建 2D 顶视图数据。房间轮廓和已探索状态都在本地场景里，
// 不依赖房主安装 RoomTools，也不读取原版手持地图的渲染对象。
internal sealed class LevelMapData
{
    internal readonly struct Room
    {
        internal Room(Rect bounds, int floor, bool truck, bool explored)
        {
            Bounds = bounds;
            Floor = floor;
            Truck = truck;
            Explored = explored;
        }

        internal readonly Rect Bounds;
        internal readonly int Floor;
        internal readonly bool Truck;
        internal readonly bool Explored;
    }

    private static readonly FieldInfo? Explored = AccessTools.Field(typeof(RoomVolume), "Explored");
    private readonly List<Room> rooms = new();
    private int sceneHandle;

    internal IReadOnlyList<Room> Rooms => rooms;
    internal Rect WorldBounds { get; private set; } = new(-5f, -5f, 10f, 10f);
    internal static int FloorOf(float y) => Mathf.FloorToInt((y + 0.1f) / 4f);

    internal void Refresh()
    {
        rooms.Clear();
        var level = LevelGenerator.Instance;
        if (!level || !level.Generated)
        {
            WorldBounds = new Rect(-5f, -5f, 10f, 10f);
            sceneHandle = 0;
            return;
        }

        sceneHandle = level.gameObject.scene.handle;
        float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
        foreach (var volume in Object.FindObjectsByType<RoomVolume>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (!volume || volume.gameObject.scene.handle != sceneHandle || !TryBounds(volume, out var bounds))
                continue;
            rooms.Add(new Room(bounds, FloorOf(bounds.center.y), volume.Truck, Explored?.GetValue(volume) is true));
            minX = Mathf.Min(minX, bounds.xMin);
            minZ = Mathf.Min(minZ, bounds.yMin);
            maxX = Mathf.Max(maxX, bounds.xMax);
            maxZ = Mathf.Max(maxZ, bounds.yMax);
        }

        if (rooms.Count == 0)
        {
            WorldBounds = new Rect(-5f, -5f, 10f, 10f);
            return;
        }
        const float padding = 3f;
        WorldBounds = Rect.MinMaxRect(minX - padding, minZ - padding, maxX + padding, maxZ + padding);
    }

    internal void Clear()
    {
        rooms.Clear();
        sceneHandle = 0;
        WorldBounds = new Rect(-5f, -5f, 10f, 10f);
    }

    private static bool TryBounds(RoomVolume volume, out Rect bounds)
    {
        bounds = default;
        bool has = false;
        var combined = default(Bounds);
        foreach (var collider in volume.GetComponentsInChildren<BoxCollider>(true))
        {
            if (!collider)
                continue;
            if (!has)
            {
                combined = collider.bounds;
                has = true;
            }
            else
                combined.Encapsulate(collider.bounds);
        }
        if (!has)
        {
            var position = volume.transform.position;
            combined = new Bounds(position, new Vector3(4f, 1f, 4f));
        }
        bounds = new Rect(combined.min.x, combined.min.z, combined.size.x, combined.size.z);
        return bounds.width > 0.1f && bounds.height > 0.1f;
    }
}
