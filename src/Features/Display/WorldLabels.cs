using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RoomTools.Features.Players;
using RoomTools.Game;
using RoomTools.Localization;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Display;

internal sealed partial class WorldLabels : VisualElement
{
    private const int LabelLimit = 36;
    private const float LabelWidth = 230;
    private const float LineHeight = 16;
    private static readonly FieldInfo? Discovered = AccessTools.Field(typeof(ValuableObject), "discovered");

    private readonly struct Target
    {
        internal Target(Component source, Transform anchor, float height, LabelSettings.Kind kind, string name,
            string? status = null, EnemyHealth? enemyHealth = null, bool inTruck = false, bool inCart = false,
            PlayerLife life = PlayerLife.Unknown, int? storedValue = null)
        {
            Source = source;
            Anchor = anchor;
            Height = height;
            Kind = kind;
            Name = name;
            Status = status;
            Health = enemyHealth;
            InTruck = inTruck;
            InCart = inCart;
            Life = life;
            StoredValue = storedValue;
        }

        internal readonly Component Source;
        internal readonly Transform Anchor;
        internal readonly float Height;
        internal readonly LabelSettings.Kind Kind;
        internal readonly string Name;
        internal readonly string? Status;
        internal readonly EnemyHealth? Health;
        internal readonly bool InTruck;
        internal readonly bool InCart;
        internal readonly PlayerLife Life;
        internal readonly int? StoredValue;
        internal bool Active => Source && Anchor && Anchor.gameObject.activeInHierarchy
            && Source is not PhysGrabObject { dead: true };
    }

    private float HeightOffset => settings.HeightOffset.Value * 0.01f;

    private readonly UiText text;
    private readonly LabelSettings settings;
    private readonly EnemyHealthSync enemyHealthSync;
    private readonly Label deliveryMarker;
    private readonly List<SceneItems.Entry> items = new();
    private readonly List<(ExtractionPoint Point, string Status, bool CanFinish, bool CanCancel)> points = new();
    private readonly List<Target> targets = new();
    private readonly Dictionary<Component, string> names = new();
    private readonly List<Component> staleNames = new();
    private readonly HashSet<Component> scanned = new();
    private readonly Dictionary<ValuableObject, float> discoveredAt = new();
    private readonly List<(Target Target, Vector2 Position, float Distance, bool Always, bool Scan)> visibleTargets = new();
    private readonly List<(VisualElement Container, Label Name, Label Info)> labels = new(LabelLimit);
    private readonly List<string> details = new(5);
    private float scanUntil;
    private float refreshAt;
    private float findGuestButtonAt;
    private PhysGrabObject? guestDeliveryButton;
    private LevelGenerator? scene;

    internal WorldLabels(UiText text, LabelSettings settings, EnemyHealthSync enemyHealthSync)
    {
        this.text = text;
        this.settings = settings;
        this.enemyHealthSync = enemyHealthSync;
        pickingMode = PickingMode.Ignore;
        style.position = Position.Absolute;
        style.overflow = Overflow.Hidden;
        this.StretchToParentSize();
        style.display = DisplayStyle.None;
        deliveryMarker = MakeLabel(text["manualExtractionMarker"], SmallText, Color.white);
        deliveryMarker.pickingMode = PickingMode.Ignore;
        deliveryMarker.style.position = Position.Absolute;
        deliveryMarker.style.unityTextAlign = TextAnchor.MiddleCenter;
        deliveryMarker.style.textShadow = new TextShadow { offset = new Vector2(1, 1), blurRadius = 2, color = Color.black };
        deliveryMarker.style.display = DisplayStyle.None;
        Add(deliveryMarker);
    }

    internal void Reset()
    {
        scene = null;
        scanUntil = refreshAt = 0;
        findGuestButtonAt = 0;
        guestDeliveryButton = null;
        scanned.Clear();
        discoveredAt.Clear();
        names.Clear();
        targets.Clear();
        visibleTargets.Clear();
        items.Clear();
        points.Clear();
        style.display = DisplayStyle.None;
    }

    // 随场景更新常显与扫描标签。切场景时清掉旧目标，扫描到期后清空扫描结果。
    internal void Refresh(bool gameplay, bool scanPressed)
    {
        var current = SceneItems.CanRead ? LevelGenerator.Instance : null;
        if (!ReferenceEquals(scene, current))
        {
            Reset();
            scene = current;
        }
        if (!scene)
            return;

        float now = Time.unscaledTime;
        if (!settings.Scan.Enabled.Value || scanUntil <= now)
            scanned.Clear();
        bool scanning = scanned.Count > 0;
        var deliveryButton = gameplay ? FindDeliveryButton(now) : null;
        var camera = gameplay && (settings.Always.Enabled.Value || scanning || scanPressed || deliveryButton) && panel != null
            ? SemiFunc.MainCamera() : null;
        if (!camera || !camera.isActiveAndEnabled)
        {
            style.display = DisplayStyle.None;
            return;
        }

        if (scanPressed || now >= refreshAt)
        {
            refreshAt = now + 0.35f;
            ReadTargets(camera.transform.position, scanning || scanPressed);
        }

        var eye = camera.transform.position;
        int walls = LayerMask.GetMask("Default", "StaticGrabObject", "PhysGrabObjectHinge");
        if (scanPressed)
        {
            scanned.Clear();
            scanUntil = now + settings.ScanDuration.Value;
            foreach (var target in targets)
                if (target.Active && Matches(settings.Scan, target, eye, walls, Vector3.Distance(eye, target.Anchor.position)))
                    scanned.Add(target.Source);
            scanning = scanned.Count > 0;
            ShareScanDiscoveries(now);
        }

        Rect hud = parent.contentRect;
        if (!(hud.width > 0 && hud.height > 0))
            return;

        // R.E.P.O. stretches the gameplay render texture across the HUD.
        Rect cameraArea = camera.targetTexture ? new Rect(0, 0, 1, 1) : camera.rect;
        style.display = DisplayStyle.Flex;
        UpdateDeliveryMarker(deliveryButton, camera, cameraArea, hud, walls);
        visibleTargets.Clear();
        foreach (var target in targets)
        {
            if (!target.Active)
                continue;
            var position = PositionOf(target);
            var viewport = camera.WorldToViewportPoint(position);
            if (viewport.z <= camera.nearClipPlane || viewport.x <= 0 || viewport.x >= 1 || viewport.y <= 0 || viewport.y >= 1)
                continue;

            float distance = Vector3.Distance(eye, target.Anchor.position);
            bool always = Matches(settings.Always, target, eye, walls, distance);
            bool scan = scanning && scanned.Contains(target.Source) && Matches(settings.Scan, target, eye, walls, distance);
            if (always || scan)
            {
                var normalized = Rect.NormalizedToPoint(cameraArea, new Vector2(viewport.x, viewport.y));
                var labelPosition = new Vector2(normalized.x * hud.width, (1 - normalized.y) * hud.height);
                visibleTargets.Add((target, labelPosition, distance, always, scan));
            }
        }
        visibleTargets.Sort((left, right) =>
        {
            int priority = Priority(right.Target.Kind).CompareTo(Priority(left.Target.Kind));
            if (priority != 0)
                return priority;
            int distance = left.Distance.CompareTo(right.Distance);
            return distance != 0 ? distance : left.Target.Source.GetInstanceID().CompareTo(right.Target.Source.GetInstanceID());
        });
        UpdateLabels();

        static int Priority(LabelSettings.Kind kind) => kind switch
        {
            LabelSettings.Kind.Teammate => 2,
            LabelSettings.Kind.Truck => 1,
            _ => 0
        };
    }

    // 扫描命中的贵重物走原版发现流程：本地弹出贵重物提示，共享开启时由 DiscoverRPC
    // 把已发现状态和地图黄点同步给所有客户端，包括没有安装 RoomTools 的队友。
    private void ShareScanDiscoveries(float now)
    {
        foreach (var source in scanned)
        {
            if (source is not PhysGrabObject body || !body || body.dead
                || !body.TryGetComponent<ValuableObject>(out var valuable) || !valuable)
                continue;
            if (discoveredAt.TryGetValue(valuable, out float next) && now < next)
                continue;
            discoveredAt[valuable] = now + 10f;

            if (settings.ScanShareDiscovery.Value)
            {
                // Discover 内部会实例化发现提示，UI 尚未就绪时跳过本次以免空引用。
                if (ValuableDiscover.instance && Discovered?.GetValue(valuable) is not true)
                    valuable.Discover(ValuableDiscoverGraphic.State.Discover);
            }
            else if (ValuableDiscover.instance)
                ValuableDiscover.instance.New(body, ValuableDiscoverGraphic.State.Discover);
        }
    }

    private PhysGrabObject? FindDeliveryButton(float now)
    {
        if (ManualExtraction.LocalButton is { } local && local)
            return local;
        if (RoomControls.CurrentRoom == null || RoomControls.HostRoom != null)
            return null;
        if (now >= findGuestButtonAt)
        {
            findGuestButtonAt = now + 0.5f;
            guestDeliveryButton = RoundDirector.instance?.cosmeticWorldObjects?
                .FirstOrDefault(box => box && ManualExtraction.IsButton(box))?.GetComponent<PhysGrabObject>();
        }
        return guestDeliveryButton;
    }

    private void UpdateDeliveryMarker(PhysGrabObject? button, Camera camera, Rect cameraArea, Rect hud, int walls)
    {
        deliveryMarker.style.display = DisplayStyle.None;
        if (!button || button.dead || !button.isActiveAndEnabled)
            return;

        var eye = camera.transform.position;
        var anchor = button.transform.position + Vector3.up * 0.8f;
        if ((anchor - eye).sqrMagnitude > 64f || Physics.Linecast(eye, anchor, walls, QueryTriggerInteraction.Ignore))
            return;
        var viewport = camera.WorldToViewportPoint(anchor);
        if (viewport.z <= camera.nearClipPlane || viewport.x <= 0 || viewport.x >= 1 || viewport.y <= 0 || viewport.y >= 1)
            return;

        var position = Rect.NormalizedToPoint(cameraArea, new Vector2(viewport.x, viewport.y));
        const int width = 152;
        deliveryMarker.style.width = width;
        deliveryMarker.style.left = position.x * hud.width - width * 0.5f;
        deliveryMarker.style.top = (1 - position.y) * hud.height - LineHeight;
        deliveryMarker.style.display = DisplayStyle.Flex;
    }

    private bool Matches(LabelSettings.Mode mode, Target target, Vector3 eye, int walls, float distance)
    {
        var category = mode.Categories[(int)target.Kind];
        return mode.Includes(target.Kind) && distance <= category.Distance.Value
            && (!mode.HideTruckItems.Value || !target.InTruck)
            && (!mode.HideCartItems.Value || !target.InCart)
            && (category.ThroughWalls.Value || !Physics.Linecast(eye, PositionOf(target), walls, QueryTriggerInteraction.Ignore));
    }

    private Vector3 PositionOf(Target target) => target.Anchor.position + Vector3.up * (target.Height + HeightOffset);

    private void ReadTargets(Vector3 eye, bool scanning)
    {
        targets.Clear();
        bool Includes(LabelSettings.Kind kind) => settings.Always.Includes(kind) || (scanning && settings.Scan.Includes(kind));

        var truck = TruckSafetySpawnPoint.instance;
        if (Includes(LabelSettings.Kind.Truck) && truck && truck.isActiveAndEnabled)
            targets.Add(new Target(truck, truck.transform, 2f, LabelSettings.Kind.Truck, text["roomTruck"]));

        if (Includes(LabelSettings.Kind.Teammate))
        {
            var local = SemiFunc.PlayerAvatarLocal();
            foreach (var avatar in SemiFunc.PlayerGetAll())
            {
                if (!avatar || avatar == local)
                    continue;
                var life = PlayerRoster.GetLife(avatar);
                if (life == PlayerLife.Unknown)
                    continue;
                var head = life != PlayerLife.Alive ? PlayerRoster.GetDeathHead(avatar) : null;
                var visuals = avatar.playerAvatarVisuals;
                var headTop = visuals && life == PlayerLife.Alive ? visuals.attachPointTopHeadMiddle : null;
                var anchor = head ? head.transform : headTop ? headTop : avatar.transform;
                float height = head ? 0.5f : headTop ? 0.36f : 1.81f;
                string name = SemiFunc.PlayerGetName(avatar);
                targets.Add(new Target(avatar, anchor, height, LabelSettings.Kind.Teammate,
                    string.IsNullOrWhiteSpace(name) ? text["unnamed"] : name,
                    life is PlayerLife.Dead or PlayerLife.Dying ? text["labelsDown"] : null,
                    life: life));
            }
        }

        if (Includes(LabelSettings.Kind.Equipment) || Includes(LabelSettings.Kind.Valuable)
            || Includes(LabelSettings.Kind.Vehicle) || Includes(LabelSettings.Kind.Cosmetics))
        {
            bool hideValuables = RoundControls.AllPointsCompleted;
            bool hideTruckItems = settings.Always.Enabled.Value && settings.Always.HideTruckItems.Value
                || scanning && settings.Scan.HideTruckItems.Value;
            bool hideCartItems = settings.Always.Enabled.Value && settings.Always.HideCartItems.Value
                || scanning && settings.Scan.HideCartItems.Value;
            var cartContents = hideCartItems ? SceneItems.ReadCartContents() : null;
            SceneItems.ReadInto(items);
            foreach (var item in items)
            {
                var kind = item.Category switch
                {
                    SceneItems.Kind.Equipment => LabelSettings.Kind.Equipment,
                    SceneItems.Kind.Vehicle => LabelSettings.Kind.Vehicle,
                    SceneItems.Kind.CosmeticBox => LabelSettings.Kind.Cosmetics,
                    _ => LabelSettings.Kind.Valuable
                };
                // 提取点全部完成后，贵重物和装饰箱都没有结算价值，一起隐藏。
                if (hideValuables && kind is LabelSettings.Kind.Valuable or LabelSettings.Kind.Cosmetics)
                    continue;
                var obj = item.Object;
                if (!Includes(kind) || !obj || obj.dead)
                    continue;

                var always = settings.Always.Categories[(int)kind];
                var scan = settings.Scan.Categories[(int)kind];
                int reach = Mathf.Max(settings.Always.Includes(kind) ? always.Distance.Value : 0,
                    scanning && settings.Scan.Includes(kind) ? scan.Distance.Value : 0) + 5;
                if ((obj.transform.position - eye).sqrMagnitude > reach * reach)
                    continue;

                if (!names.TryGetValue(obj, out string? name))
                    names[obj] = name = text.SceneItemName(item);
                float height = SceneItems.MoveBounds(obj) is { } bounds
                    ? Mathf.Max(0.25f, bounds.max.y - obj.transform.position.y + 0.16f) : 0.35f;
                bool inTruck = hideTruckItems && SceneItems.IsInTruck(obj);
                bool inCart = kind != LabelSettings.Kind.Vehicle && cartContents?.Contains(obj) == true;
                int? stored = kind == LabelSettings.Kind.Vehicle ? SceneItems.ReadStoredValue(obj) : null;
                targets.Add(new Target(obj, obj.transform, height, kind, name, inTruck: inTruck, inCart: inCart,
                    storedValue: stored));
            }
        }

        if (Includes(LabelSettings.Kind.Enemy) && EnemyDirector.instance)
        {
            foreach (var enemy in EnemyDirector.instance.enemiesSpawned)
            {
                if (!EnemyHealthSync.IsSpawned(enemy))
                    continue;
                var body = enemy.GetComponentInChildren<Enemy>();
                if (!body)
                    continue;
                if (!names.TryGetValue(enemy, out string? name))
                    names[enemy] = name = text.EnemyName(enemy, enemy.gameObject.name);
                var anchor = body.CenterTransform ? body.CenterTransform : body.transform;
                body.TryGetComponent<EnemyHealth>(out var health);
                targets.Add(new Target(enemy, anchor, 1f, LabelSettings.Kind.Enemy, name, enemyHealth: health));
            }
        }

        if (Includes(LabelSettings.Kind.Extraction))
        {
            RoundControls.ReadExtractionPoints(points);
            for (int index = 0; index < points.Count; index++)
            {
                var (point, status, _, _) = points[index];
                if (point && point.isActiveAndEnabled)
                    targets.Add(new Target(point, point.transform, 1.8f, LabelSettings.Kind.Extraction,
                        text.Format("extractionPointNumber", index + 1), text[status]));
            }
        }

        foreach (var obj in names.Keys)
            if (obj == null)
                staleNames.Add(obj!);
        foreach (var obj in staleNames)
            names.Remove(obj);
        staleNames.Clear();
    }

}
