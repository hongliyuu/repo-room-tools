using System.Collections.Generic;
using System.Linq;
using RoomTools.Features.Players;
using RoomTools.Game;
using RoomTools.Localization;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Display;

internal sealed class WorldLabels : VisualElement
{
    private const int LabelLimit = 36;
    private const float LabelWidth = 230;
    private const float LineHeight = 16;

    private readonly struct Target
    {
        internal Target(Component source, Transform anchor, float height, LabelSettings.Kind kind, string name,
            string? status = null, EnemyHealth? enemyHealth = null, bool inTruck = false, bool inCart = false)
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
        internal Vector3 Position => Anchor.position + Vector3.up * Height;
        internal bool Active => Source && Anchor && Anchor.gameObject.activeInHierarchy
            && Source is not PhysGrabObject { dead: true };
    }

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
            var position = target.Position;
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

    private static bool Matches(LabelSettings.Mode mode, Target target, Vector3 eye, int walls, float distance)
    {
        var category = mode.Categories[(int)target.Kind];
        return mode.Includes(target.Kind) && distance <= category.Distance.Value
            && (!mode.HideTruckItems.Value || !target.InTruck)
            && (!mode.HideCartItems.Value || !target.InCart)
            && (category.ThroughWalls.Value || !Physics.Linecast(eye, target.Position, walls, QueryTriggerInteraction.Ignore));
    }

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
                    life is PlayerLife.Dead or PlayerLife.Dying ? text["labelsDown"] : null));
            }
        }

        if (Includes(LabelSettings.Kind.Equipment) || Includes(LabelSettings.Kind.Valuable) || Includes(LabelSettings.Kind.Vehicle))
        {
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
                    _ => LabelSettings.Kind.Valuable
                };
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
                    names[obj] = name = item.Category switch
                    {
                        SceneItems.Kind.Orb => text["sceneItemOrb"],
                        SceneItems.Kind.CosmeticBox => text["sceneItemCosmeticBox"],
                        SceneItems.Kind.Vehicle when !item.Definition =>
                            text[obj.TryGetComponent<ItemVehicle>(out _) ? "itemDriveableVehicles" : "itemHandCarts"],
                        _ => text.ItemName(SceneItems.PrefabName(obj), item.Definition)
                    };
                float height = SceneItems.MoveBounds(obj) is { } bounds
                    ? Mathf.Max(0.25f, bounds.max.y - obj.transform.position.y + 0.16f) : 0.35f;
                bool inTruck = hideTruckItems && SceneItems.IsInTruck(obj);
                bool inCart = kind != LabelSettings.Kind.Vehicle && cartContents?.Contains(obj) == true;
                targets.Add(new Target(obj, obj.transform, height, kind, name, inTruck: inTruck, inCart: inCart));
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

    private void UpdateLabels()
    {
        // Paint nearby and higher-priority labels last when their screen positions overlap.
        int used = 0;
        for (int index = Mathf.Min(LabelLimit, visibleTargets.Count) - 1; index >= 0; index--)
        {
            var (target, position, distance, always, scan) = visibleTargets[index];
            string info = FormatInfo(target, distance, always, scan);
            var (container, title, summary) = LabelAt(used);
            bool hasInfo = info.Length > 0;
            float width = Mathf.Clamp(Mathf.Max(TextWidth(title, target.Name), hasInfo ? TextWidth(summary, info) : 0)
                + 8, 32, LabelWidth);
            float height = hasInfo ? LineHeight * 2 : LineHeight;
            if (title.text != target.Name)
                title.text = target.Name;
            if (summary.text != info)
                summary.text = info;
            var mode = scan ? settings.Scan : settings.Always;
            var tint = mode.Categories[(int)target.Kind].Tint;
            title.style.color = summary.style.color = tint;
            summary.style.display = hasInfo ? DisplayStyle.Flex : DisplayStyle.None;
            container.style.width = width;
            container.style.left = position.x - width * 0.5f;
            container.style.top = position.y - height;
            container.style.display = DisplayStyle.Flex;
            used++;
        }
        for (int index = used; index < labels.Count; index++)
            labels[index].Container.style.display = DisplayStyle.None;

        static float TextWidth(Label label, string caption) =>
            label.MeasureTextSize(caption, LabelWidth, MeasureMode.AtMost, 0, MeasureMode.Undefined).x;
    }

    private (VisualElement Container, Label Name, Label Info) LabelAt(int index)
    {
        if (index < labels.Count)
            return labels[index];
        var container = new VisualElement { pickingMode = PickingMode.Ignore };
        container.style.position = Position.Absolute;
        Add(container);
        var label = (container, AddLine(BodyText), AddLine(SmallText));
        labels.Add(label);
        return label;

        Label AddLine(int fontSize)
        {
            var line = MakeLabel(string.Empty, fontSize, Color.white);
            line.style.height = LineHeight;
            line.style.marginLeft = line.style.marginRight = line.style.marginTop = line.style.marginBottom = 0;
            line.style.unityTextAlign = TextAnchor.MiddleCenter;
            line.style.textShadow = new TextShadow { offset = new Vector2(1, 1), blurRadius = 2, color = Color.black };
            Truncate(line);
            container.Add(line);
            return line;
        }
    }

    private string FormatInfo(Target target, float distance, bool always, bool scanning)
    {
        details.Clear();
        var continuous = settings.Always.Categories[(int)target.Kind];
        var scan = settings.Scan.Categories[(int)target.Kind];
        bool Shows(LabelSettings.Detail field) => always && continuous.Shows(field) || scanning && scan.Shows(field);

        if (Shows(LabelSettings.Detail.Status) && target.Status is { } status)
            details.Add(status);
        if (Shows(LabelSettings.Detail.Health))
        {
            if (target.Source is PlayerAvatar avatar && PlayerRoster.TryReadHealth(avatar) is { } hp)
                details.Add(text.Format("labelsHealthValue", hp.Current, hp.Max));
            else if (target.Health is { } enemyHealth && enemyHealthSync.Read(enemyHealth) is { } enemyHp)
                details.Add(text.Format("labelsHealthValue", enemyHp.Current, enemyHp.Max));
        }
        if (Shows(LabelSettings.Detail.Value) && target.Source is PhysGrabObject obj
            && SceneItems.ReadValue(obj) is { } value)
            details.Add("$" + SemiFunc.DollarGetString(value));
        if (Shows(LabelSettings.Detail.Battery) && target.Source is PhysGrabObject item
            && item.TryGetComponent<ItemBattery>(out var battery))
            details.Add(text.Format("labelsBatteryValue", Mathf.RoundToInt(battery.batteryLife)));
        if (Shows(LabelSettings.Detail.Distance))
            details.Add(text.Format("sceneItemDistance", Mathf.RoundToInt(distance)));
        return string.Join(" · ", details);
    }
}
