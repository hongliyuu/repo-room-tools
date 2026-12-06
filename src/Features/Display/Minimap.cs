using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RoomTools.Game;
using RoomTools.Localization;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Display;

// 屏幕角落的常显小地图：本地绘制房间轮廓、队友、撤离点、卡车和已发现贵重物。
// 只读取本机关卡数据，不依赖房主安装模组；原版客机看不到这个 HUD。
internal sealed class Minimap : VisualElement
{
    private static readonly FieldInfo? Discovered = AccessTools.Field(typeof(ValuableObject), "discovered");
    private readonly MinimapSettings settings;
    private readonly LabelSettings labels;
    private readonly LevelMapData map = new();
    private readonly List<(Vector3 Position, PlayerLife Life, bool Local, float Yaw)> players = new();
    private readonly List<(Vector3 Position, string Status)> points = new();
    private readonly List<Vector3> valuables = new();
    private readonly List<SceneItems.Entry> items = new();
    private readonly List<(ExtractionPoint Point, string Status, bool CanFinish, bool CanCancel)> pointsBuffer = new();
    private LevelGenerator? scene;
    private Vector3 truck;
    private bool hasTruck;
    private float nextRefresh;
    private float nextMapRefresh;

    internal Minimap(UiText text, MinimapSettings settings, LabelSettings labels)
    {
        this.settings = settings;
        this.labels = labels;
        pickingMode = PickingMode.Ignore;
        style.position = Position.Absolute;
        style.right = 18;
        style.bottom = 18;
        style.overflow = Overflow.Hidden;
        Outline(this);
        Round(this, 10);
        style.display = DisplayStyle.None;
        generateVisualContent += Draw;
    }

    internal void Reset()
    {
        scene = null;
        map.Clear();
        players.Clear();
        points.Clear();
        valuables.Clear();
        items.Clear();
        truck = default;
        hasTruck = false;
        nextRefresh = 0f;
        nextMapRefresh = 0f;
        style.display = DisplayStyle.None;
    }

    // 每帧由运行时调用，内部按 0.2 秒节流，避免频繁枚举场景对象。
    internal void Refresh(bool gameplay)
    {
        if (!settings.Enabled.Value || !gameplay)
        {
            if (style.display != DisplayStyle.None)
                Reset();
            return;
        }

        var level = SceneItems.CanRead ? LevelGenerator.Instance : null;
        if (!ReferenceEquals(scene, level))
        {
            Reset();
            scene = level;
            map.Refresh();
            nextMapRefresh = Time.unscaledTime + 2f;
        }
        if (!scene)
            return;

        float now = Time.unscaledTime;
        if (now >= nextMapRefresh && map.Rooms.Count == 0)
        {
            map.Refresh();
            nextMapRefresh = now + 2f;
        }
        if (now < nextRefresh)
            return;
        nextRefresh = now + 0.2f;

        ApplyLayout();
        ReadPlayers();
        ReadPoints();
        ReadValuables();
        var truckPoint = TruckSafetySpawnPoint.instance;
        hasTruck = truckPoint != null;
        truck = truckPoint ? truckPoint.transform.position : default;
        style.display = DisplayStyle.Flex;
        MarkDirtyRepaint();
    }

    private void ApplyLayout()
    {
        int size = Mathf.Clamp(settings.Size.Value, 160, 360);
        style.width = size;
        style.height = size;
        float opacity = Mathf.Clamp(settings.Opacity.Value, 25, 100) / 100f;
        style.backgroundColor = new Color(0.03f, 0.05f, 0.09f, opacity);
    }

    private void ReadPlayers()
    {
        players.Clear();
        var local = SemiFunc.PlayerAvatarLocal();
        foreach (var avatar in SemiFunc.PlayerGetAll())
        {
            if (!avatar)
                continue;
            var life = PlayerRoster.GetLife(avatar);
            var position = avatar.transform.position;
            if (life == PlayerLife.Dead && PlayerRoster.GetDeathHead(avatar) is { } head && head)
                position = head.transform.position;
            players.Add((position, life, avatar == local, avatar.transform.eulerAngles.y));
        }
    }

    private void ReadPoints()
    {
        points.Clear();
        RoundControls.ReadExtractionPoints(pointsBuffer);
        foreach (var (point, status, _, _) in pointsBuffer)
            if (point)
                points.Add((point.transform.position, status));
    }

    private void ReadValuables()
    {
        valuables.Clear();
        if (!settings.ShowValuables.Value)
            return;
        SceneItems.ReadInto(items);
        foreach (var item in items)
        {
            if (item.Category != SceneItems.Kind.Valuable || !item.Object || item.Object.dead
                || !item.Object.TryGetComponent<ValuableObject>(out var valuable)
                || Discovered?.GetValue(valuable) is not true)
                continue;
            valuables.Add(item.Object.transform.position);
        }
    }

    private void Draw(MeshGenerationContext context)
    {
        if (map.Rooms.Count == 0)
            return;
        var area = contentRect;
        if (area.width < 24f || area.height < 24f)
            return;

        var world = map.WorldBounds;
        const float padding = 9f;
        float scale = Mathf.Min((area.width - padding * 2f) / Mathf.Max(world.width, 1f),
            (area.height - padding * 2f) / Mathf.Max(world.height, 1f));
        var mapOrigin = new Vector2(area.center.x - world.center.x * scale, area.center.y + world.center.y * scale);
        var painter = context.painter2D;

        Vector2 ToMap(Vector3 position) => new(mapOrigin.x + position.x * scale, mapOrigin.y - position.z * scale);
        var local = SemiFunc.PlayerAvatarLocal();
        int floor = local ? LevelMapData.FloorOf(local.transform.position.y) : 0;

        foreach (var room in map.Rooms)
        {
            int distance = Mathf.Abs(room.Floor - floor);
            if (distance > 1)
                continue;
            var color = room.Truck ? labels.Always.Categories[(int)LabelSettings.Kind.Truck].Tint
                : labels.Always.Categories[(int)LabelSettings.Kind.Teammate].Tint;
            color.a = distance == 0 ? 0.7f : 0.2f;
            painter.strokeColor = color;
            painter.lineWidth = distance == 0 ? 1.2f : 0.8f;
            var a = ToMap(new Vector3(room.Bounds.xMin, 0f, room.Bounds.yMin));
            var b = ToMap(new Vector3(room.Bounds.xMax, 0f, room.Bounds.yMin));
            var c = ToMap(new Vector3(room.Bounds.xMax, 0f, room.Bounds.yMax));
            var d = ToMap(new Vector3(room.Bounds.xMin, 0f, room.Bounds.yMax));
            painter.BeginPath();
            painter.MoveTo(a);
            painter.LineTo(b);
            painter.LineTo(c);
            painter.LineTo(d);
            painter.ClosePath();
            if (room.Truck)
            {
                painter.fillColor = new Color(color.r, color.g, color.b, 0.14f);
                painter.Fill();
            }
            painter.Stroke();
        }

        foreach (var valuable in valuables)
            Dot(painter, ToMap(valuable), 2.2f, labels.Always.Categories[(int)LabelSettings.Kind.Valuable].Tint);

        foreach (var (position, status) in points)
        {
            var color = labels.Always.Categories[(int)LabelSettings.Kind.Extraction].Tint;
            color.a = status is "extractionComplete" or "extractionCancelling" ? 0.35f : 1f;
            Dot(painter, ToMap(position), 3.2f, color);
        }

        if (hasTruck)
            Square(painter, ToMap(truck), 3.5f, labels.Always.Categories[(int)LabelSettings.Kind.Truck].Tint);

        foreach (var (position, life, isLocal, yaw) in players)
        {
            var point = ToMap(position);
            if (isLocal)
            {
                Arrow(painter, point, yaw, Accent);
                continue;
            }
            var color = life is PlayerLife.Alive or PlayerLife.Unknown
                ? labels.Always.Categories[(int)LabelSettings.Kind.Teammate].Tint
                : new Color(0.55f, 0.6f, 0.68f, 0.9f);
            Dot(painter, point, 3f, color);
        }
    }

    private static void Dot(Painter2D painter, Vector2 center, float radius, Color color)
    {
        painter.fillColor = color;
        painter.BeginPath();
        painter.MoveTo(new Vector2(center.x, center.y - radius));
        painter.LineTo(new Vector2(center.x + radius, center.y));
        painter.LineTo(new Vector2(center.x, center.y + radius));
        painter.LineTo(new Vector2(center.x - radius, center.y));
        painter.ClosePath();
        painter.Fill();
    }

    private static void Square(Painter2D painter, Vector2 center, float half, Color color)
    {
        painter.fillColor = color;
        painter.BeginPath();
        painter.MoveTo(new Vector2(center.x - half, center.y - half));
        painter.LineTo(new Vector2(center.x + half, center.y - half));
        painter.LineTo(new Vector2(center.x + half, center.y + half));
        painter.LineTo(new Vector2(center.x - half, center.y + half));
        painter.ClosePath();
        painter.Fill();
    }

    private static void Arrow(Painter2D painter, Vector2 center, float yaw, Color color)
    {
        float radians = yaw * Mathf.Deg2Rad;
        var forward = new Vector2(Mathf.Sin(radians), -Mathf.Cos(radians));
        var right = new Vector2(-forward.y, forward.x);
        painter.fillColor = color;
        painter.BeginPath();
        painter.MoveTo(center + forward * 7f);
        painter.LineTo(center - forward * 5f + right * 4f);
        painter.LineTo(center - forward * 5f - right * 4f);
        painter.ClosePath();
        painter.Fill();
    }
}
