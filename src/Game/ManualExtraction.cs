using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using Photon.Pun;
using RoomTools.Features.Players;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RoomTools.Game;

internal sealed class ManualExtraction
{
    private const string ButtonMarker = "hongliyuu.roomtools.extractionButton";
    private const float PanelDepthScale = 0.15f;
    private sealed class ShopButtonPosition
    {
        internal Vector3 Position;
    }

    private static readonly ConditionalWeakTable<ExtractionPoint, ShopButtonPosition> ShopPositions = new();
    private static readonly System.Reflection.MethodInfo? Blink = AccessTools.DeclaredMethod(typeof(CosmeticWorldObject),
        "BlinkStart", new[] { typeof(CosmeticWorldObject.BlinkType), typeof(bool) });
    private static ManualExtraction? instance;
    private readonly ManualLogSource logger;
    private readonly RoomActivity activity;
    private readonly HashSet<PhysGrabber> processedGrabs = new();
    private ExtractionPoint? point;
    private PhysGrabObject? button;
    private PhotonView? buttonView;
    private CosmeticWorldObject? box;
    private Vector3 buttonPosition;
    private Quaternion buttonRotation;
    private PlayerAvatar? confirmRequestedBy;
    private float nextPress;
    private float nextPlacement;
    private string? placementFailure;

    internal ConfigEntry<bool> Enabled { get; }

    internal ManualExtraction(ConfigFile config, ManualLogSource logger, RoomActivity activity)
    {
        this.logger = logger;
        this.activity = activity;
        Enabled = config.Bind("Round", "ManualExtraction", true, "Confirm extraction by grabbing the button beside the active point.");
    }

    internal void Install(Harmony harmony)
    {
        harmony.PatchAll(typeof(HaulCheck));
        harmony.PatchAll(typeof(ButtonExtraction));
        harmony.PatchAll(typeof(ButtonCrushProtection));
        harmony.PatchAll(typeof(ShopPose));
        harmony.PatchAll(typeof(ButtonProgress));
        harmony.PatchAll(typeof(FinishPendingCancellation));
        instance = this;
    }

    internal string? BlockReason => RoomControls.CurrentRoom != null && RoomControls.HostRoom == null ? "midRunHostOnly"
        : Chainloader.PluginInfos.ContainsKey("Vippy.BigFriendlyButton") ? "manualExtractionExternal"
        : instance != this ? "manualExtractionUnavailable" : null;

    internal static PhysGrabObject? LocalButton => instance?.button;

    internal static bool IsButton(Component item) => (instance?.button is { } active && active
        && item.gameObject == active.gameObject) || (item.TryGetComponent<PhotonView>(out var view)
        && view.InstantiationData is { } data
        && (data.Length == 1 && ButtonMarker.Equals(data[0]) || data.Length == 4 && ButtonMarker.Equals(data[3])));

    // 按钮跟随当前可操作的提取点。点位变化时回收旧按钮，放置失败时限速重试。
    internal void Refresh()
    {
        var active = Enabled.Value && BlockReason == null ? RoundControls.ManualExtractionPoint : null;
        if (point != active || !active)
        {
            RemoveButton();
            point = active;
            nextPlacement = 0f;
            placementFailure = null;
        }
        if (!active)
            return;

        if (!button || button.dead)
        {
            if (Time.unscaledTime < nextPlacement)
                return;
            nextPlacement = Time.unscaledTime + 1f;
            RemoveButton();
            string? failure;
            try
            {
                failure = CreateButton(active);
            }
            catch (Exception error)
            {
                RemoveButton();
                failure = $"spawn failed ({error.Message})";
            }
            if (failure != null)
            {
                if (failure != placementFailure)
                    logger.LogWarning($"Manual extraction button unavailable: {failure}. Automatic extraction remains active.");
                placementFailure = failure;
                return;
            }
            placementFailure = null;
        }

        if (!button || !button.rb)
            return;
        button.OverrideKinematic(0.25f);
        button.OverrideIndestructible(0.25f);
        if (button.rb.position != buttonPosition || button.rb.rotation != buttonRotation)
        {
            button.rb.position = buttonPosition;
            button.rb.rotation = buttonRotation;
            button.transform.SetPositionAndRotation(buttonPosition, buttonRotation);
        }
        if (box && RoundDirector.instance)
            RoundDirector.instance.cosmeticWorldObjects.Remove(box);
        var grabbers = button.playerGrabbing;
        processedGrabs.RemoveWhere(grabber => !grabbers.Contains(grabber));
        if (grabbers.Count == 0 || Time.time < nextPress)
            return;

        PlayerAvatar? pressedBy = null;
        foreach (var grabber in grabbers.ToArray())
        {
            if (!grabber)
                continue;
            if (processedGrabs.Add(grabber) && grabber.playerAvatar
                && PlayerRoster.GetLife(grabber.playerAvatar) == PlayerLife.Alive
                && (grabber.playerAvatar.transform.position - buttonPosition).sqrMagnitude <= 25f)
                pressedBy ??= grabber.playerAvatar;
            if (buttonView)
                grabber.OverrideGrabRelease(buttonView.ViewID, 0.16f);
            else
                grabber.ReleaseObject(-1, 0.16f);
        }

        nextPress = Time.time + 0.35f;
        if (!pressedBy || !RoundControls.CanPressExtraction(active))
            return;
        if (RoundControls.IsAwaitingDelivery(active))
            confirmRequestedBy = pressedBy;
        else
            RecordPress("cancelExtraction", active, pressedBy, RoundControls.TryCancelExtraction(active));
    }

    private void RecordPress(string action, ExtractionPoint target, PlayerAvatar actor, bool accepted) =>
        activity.AddRoundAction(action, accepted, RunManager.instance ? RunManager.instance.levelCurrent : null,
            "roomLevel", RoundControls.ExtractionNumber(target), actor);

    private string? CreateButton(ExtractionPoint active)
    {
        if (!ValuableDirector.instance || !active.roomVolume || !active.roomVolume.activeInHierarchy)
            return "the extraction volume or item catalog is not ready";

        bool online = GameManager.Multiplayer();
        var prefab = SpawnCatalog.ReadCosmeticBoxes().Where(setup => setup.rarity == SemiFunc.Rarity.Common)
            .Select(setup => setup.prefab)
            .FirstOrDefault(reference => reference.Prefab.TryGetComponent<PhysGrabObject>(out _)
                && (!online || reference.Prefab.TryGetComponent<PhotonView>(out _)));
        if (prefab == null)
            return "the common cosmetic box prefab is unavailable";

        // 常规位置找不到时，允许小一号的按钮贴墙，只检查玩家能否抓到正面。
        string? placement = FindButtonPosition(active, prefab.Prefab, compact: false, out buttonPosition, out buttonRotation, out var panelScale);
        if (placement != null)
            placement = FindButtonPosition(active, prefab.Prefab, compact: true, out buttonPosition, out buttonRotation, out panelScale);
        if (placement != null)
            return placement;

        if (online && RoomControls.HostRoom == null)
            return "the room host changed";

        // PhysGrabObject.Awake reads the first three spawn values as the local scale on every client.
        var spawned = online ? PhotonNetwork.InstantiateRoomObject(prefab.ResourcePath, buttonPosition, buttonRotation,
                0, new object[] { panelScale.x, panelScale.y, panelScale.z, ButtonMarker })
            : Object.Instantiate(prefab.Prefab, buttonPosition, buttonRotation);
        if (!spawned)
            return $"could not instantiate {prefab.PrefabName}";
        if (!online)
            spawned.transform.localScale = panelScale;
        button = spawned.GetComponent<PhysGrabObject>();
        box = spawned.GetComponent<CosmeticWorldObject>();
        buttonView = online ? spawned.GetComponent<PhotonView>() : null;
        if (button && box && (!online || (buttonView && buttonView.ViewID != 0)))
        {
            logger.LogInfo($"Manual extraction button placed using {prefab.PrefabName} at {buttonPosition:F2}, yaw={buttonRotation.eulerAngles.y:F0}, scale={spawned.transform.localScale:F2}.");
            FlashBox(box);
            return null;
        }

        button = null;
        buttonView = null;
        box = null;
        if (online)
            PhotonNetwork.Destroy(spawned);
        else
            Object.Destroy(spawned);
        return $"{prefab.PrefabName} spawned without the required components";
    }

    private static void FlashBox(CosmeticWorldObject target)
    {
        const CosmeticWorldObject.BlinkType effect = CosmeticWorldObject.BlinkType.Healed;
        if (target.blinkSetups?.Any(setup => setup != null && setup.type == effect) == true)
            Blink?.Invoke(target, new object[] { effect, true });
    }

    // 常规搜索给箱体留空，狭窄入口按按钮正面和玩家站位判断能否交互。
    private string? FindButtonPosition(ExtractionPoint point, GameObject prefab, bool compact, out Vector3 position,
        out Quaternion rotation, out Vector3 panelScale)
    {
        position = default;
        rotation = Quaternion.identity;
        panelScale = prefab.transform.localScale * (compact ? 0.65f : 1f);
        int terrain = LayerMask.GetMask("Default");
        int roomLayer = LayerMask.GetMask("RoomVolume");
        Physics.SyncTransforms();
        var volumes = point.roomVolume.GetComponentsInChildren<Collider>()
            .Where(collider => collider.enabled && collider.gameObject.layer == LayerMask.NameToLayer("RoomVolume"))
            .ToArray();
        if (volumes.Length == 0)
            return "the extraction area has no active room collider";

        var area = volumes[0].bounds;
        foreach (var volume in volumes)
            area.Encapsulate(volume.bounds);
        var platform = new Vector3(area.center.x, area.min.y, area.center.z);
        var front = point.ramp ? Vector3.ProjectOnPlane(point.ramp.position - platform, Vector3.up) : Vector3.zero;
        front = front.sqrMagnitude > 0.05f ? front.normalized : -Vector3.ProjectOnPlane(point.transform.forward, Vector3.up).normalized;
        var left = Vector3.Cross(Vector3.up, front);
        float forwardEdge = ProjectedExtent(front);
        float sideEdge = ProjectedExtent(left);
        var entrance = platform + front * forwardEdge;

        if (SceneSpawning.FindBounds(prefab, Quaternion.identity, panelScale) is not { } localBounds)
            return $"{prefab.name} has no supported collider";
        var health = prefab.GetComponent<CosmeticWorldObject>().health;
        Vector3? localButton = health && health.buttonTransform
            ? prefab.transform.InverseTransformPoint(health.buttonTransform.position) : null;
        var localFace = health && health.forwardTransform
            ? prefab.transform.InverseTransformDirection(health.forwardTransform.forward) : Vector3.forward;
        localFace.y = 0f;
        if (localButton is { } marker)
        {
            var buttonOffset = Vector3.Scale(marker, panelScale) - localBounds.center;
            buttonOffset.y = 0f;
            if (buttonOffset.sqrMagnitude > 0.001f)
                localFace = buttonOffset;
        }
        if (localFace.sqrMagnitude < 0.001f)
            localFace = Vector3.forward;
        if (Mathf.Abs(localFace.x) > Mathf.Abs(localFace.z))
        {
            panelScale.x *= PanelDepthScale;
            localFace = Vector3.right * Mathf.Sign(localFace.x);
        }
        else
        {
            panelScale.z *= PanelDepthScale;
            localFace = Vector3.forward * Mathf.Sign(localFace.z);
        }
        var faceRotation = Quaternion.Inverse(Quaternion.LookRotation(localFace));
        var entranceRotation = Quaternion.LookRotation(front);
        var approaches = new List<(Vector3 Direction, Quaternion Rotation, Bounds Bounds, float HalfDepth, Vector3 ButtonOffset)>();
        foreach (float yaw in new[] { 0f, -22.5f, 22.5f, -45f, 45f })
        {
            var turn = Quaternion.Euler(0f, yaw, 0f);
            var relativeRotation = turn * faceRotation;
            var facingRotation = entranceRotation * relativeRotation;
            if (SceneSpawning.FindBounds(prefab, facingRotation, panelScale) is { } footprint
                && SceneSpawning.FindBounds(prefab, relativeRotation, panelScale) is { } alignedFootprint)
                approaches.Add((turn * front, facingRotation, footprint, alignedFootprint.extents.z,
                    localButton is { } button ? facingRotation * Vector3.Scale(button, panelScale) : footprint.center));
        }
        int floors = 0;
        float margin = Mathf.Max(localBounds.extents.x, localBounds.extents.z) + 0.18f;
        foreach (var (frontEdge, side) in Candidates())
        {
            foreach (var approach in approaches)
            {
                if (Vector3.Dot(approach.Direction, left) * side < -0.05f)
                    continue;

                // 底座贴墙时，从按钮前方取地面高度，避免射线从墙内开始。
                var baseCenter = frontEdge - front * (approach.HalfDepth + 0.02f);
                var probe = compact ? frontEdge + approach.Direction * 0.16f : baseCenter;
                if (!Physics.Raycast(probe + Vector3.up, Vector3.down, out var floor, 2.5f, terrain,
                        QueryTriggerInteraction.Ignore) || floor.normal.y < 0.8f)
                    continue;
                floors++;
                var extents = approach.Bounds.extents;
                if (!compact && !SceneItems.HasLandingSupport(floor.point, extents, terrain))
                    continue;

                var center = new Vector3(baseCenter.x, floor.point.y + extents.y + 0.08f, baseCenter.z);
                var clearance = extents + new Vector3(0.12f, 0f, 0.12f);
                if (!compact && (Physics.CheckBox(center, clearance, Quaternion.identity, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                    || OverlapsExtraction(center, clearance)
                    || Physics.OverlapBox(center, clearance, Quaternion.identity, Physics.AllLayers, QueryTriggerInteraction.Collide)
                        .Any(SceneItems.IsPitTrigger)))
                    continue;

                var spawnPosition = center - approach.Bounds.center;
                var grabPoint = compact ? spawnPosition + approach.ButtonOffset : center;
                var standingProbe = compact
                    ? new Vector3(grabPoint.x, floor.point.y, grabPoint.z) + approach.Direction * 0.65f
                    : floor.point + approach.Direction * (margin + 0.45f);
                if (!Physics.Raycast(standingProbe + Vector3.up * 0.55f, Vector3.down, out var standingFloor, 1.1f,
                        terrain, QueryTriggerInteraction.Ignore) || standingFloor.normal.y < 0.8f
                    || (!compact && !SceneItems.HasLandingSupport(standingFloor.point, new Vector3(0.3f, 0f, 0.3f), terrain))
                    || OverlapsExtraction(standingFloor.point + Vector3.up * 0.45f, new Vector3(0.32f, 0.4f, 0.32f)))
                    continue;

                var feet = standingFloor.point;
                var upper = feet + Vector3.up * 1.15f;
                var lower = feet + Vector3.up * 0.35f;
                if (Physics.CheckCapsule(lower, upper, 0.32f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                    || Physics.OverlapCapsule(lower, upper, 0.32f, Physics.AllLayers, QueryTriggerInteraction.Collide)
                        .Any(SceneItems.IsPitTrigger)
                    || Physics.Linecast(upper, grabPoint, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    continue;

                position = spawnPosition;
                rotation = approach.Rotation;
                logger.LogDebug($"Extraction button front edge is {Vector3.Dot(entrance - frontEdge, front) + 0.02f:F2} m behind the trigger edge (compact={compact}).");
                return null;
            }
        }

        return $"no reachable button spot by the entrance corners (entrance={entrance:F2}, floor={floors})";

        float ProjectedExtent(Vector3 axis)
        {
            float extent = 0f;
            foreach (var volume in volumes)
            {
                if (volume is BoxCollider boxCollider)
                {
                    var transform = boxCollider.transform;
                    var size = boxCollider.size * 0.5f;
                    float projectedSize = Mathf.Abs(Vector3.Dot(axis, transform.TransformVector(Vector3.right * size.x)))
                        + Mathf.Abs(Vector3.Dot(axis, transform.TransformVector(Vector3.up * size.y)))
                        + Mathf.Abs(Vector3.Dot(axis, transform.TransformVector(Vector3.forward * size.z)));
                    extent = Mathf.Max(extent, Mathf.Abs(Vector3.Dot(axis, transform.TransformPoint(boxCollider.center) - platform)) + projectedSize);
                }
                else
                {
                    var bounds = volume.bounds;
                    float projectedSize = Mathf.Abs(axis.x) * bounds.extents.x + Mathf.Abs(axis.z) * bounds.extents.z;
                    extent = Mathf.Max(extent, Mathf.Abs(Vector3.Dot(axis, bounds.center - platform)) + projectedSize);
                }
            }
            return extent;
        }

        bool OverlapsExtraction(Vector3 center, Vector3 extents) =>
            Physics.OverlapBox(center, extents, Quaternion.identity, roomLayer, QueryTriggerInteraction.Collide)
                .Any(collider => collider.GetComponentInParent<RoomVolume>() is { Extraction: true });

        IEnumerable<(Vector3 FrontEdge, int Side)> Candidates()
        {
            // Try both rail ends at the same depth before moving along the rail.
            foreach (float setback in compact ? new[] { 0.45f, 0f, -0.4f, -0.8f, -1.2f }
                         : new[] { 0.45f, 0.35f, 0.55f, 0.25f, 0.65f, 0f })
            {
                foreach (int side in new[] { 1, -1 })
                {
                    var corner = entrance + left * (side * (sideEdge + margin)) - front * setback;
                    if (ShopPositions.TryGetValue(point, out var shop))
                    {
                        float lateral = Vector3.Dot(shop.Position - entrance, left);
                        if (lateral * side >= sideEdge && Mathf.Abs(lateral * side - sideEdge - margin) <= 0.25f)
                            yield return (entrance + left * lateral - front * setback, side);
                    }

                    foreach (float extraSide in compact ? new[] { 0f, -0.25f, 0.2f, 0.45f } : new[] { 0f, 0.2f, 0.45f })
                        yield return (corner + left * (side * extraSide), side);
                }
            }
        }
    }

    private void RemoveButton()
    {
        if (button)
        {
            if (buttonView && RoomControls.HostRoom != null)
                PhotonNetwork.Destroy(buttonView);
            else if (!buttonView)
                Object.Destroy(button.gameObject);
        }
        button = null;
        buttonView = null;
        box = null;
        processedGrabs.Clear();
        confirmRequestedBy = null;
        nextPress = 0f;
    }

    internal void Uninstall()
    {
        RemoveButton();
        if (instance == this)
            instance = null;
    }

    [HarmonyPatch(typeof(ExtractionPoint), "HaulChecker")]
    private static class HaulCheck
    {
        private static void Prefix(ExtractionPoint __instance, ref float ___successDelay, out PlayerAvatar? __state)
        {
            __state = null;
            if (instance is not { } manual || !manual.Enabled.Value || !manual.button || manual.button.dead
                || manual.point != __instance || !RoundControls.CanPressExtraction(__instance))
                return;

            // Keep the game's quota and event checks in charge of starting the countdown.
            __state = manual.confirmRequestedBy;
            ___successDelay = __state ? 0f : 1.5f;
            manual.confirmRequestedBy = null;
        }

        private static void Postfix(ExtractionPoint __instance, ExtractionPoint.State ___stateSetTo,
            ExtractionPoint.State ___currentState, PlayerAvatar? __state)
        {
            if (__state)
                instance?.RecordPress("manualExtraction", __instance, __state,
                    ___stateSetTo == ExtractionPoint.State.Success || ___currentState == ExtractionPoint.State.Success);
        }
    }

    [HarmonyPatch(typeof(ExtractionPoint), "ShopSetup")]
    private static class ShopPose
    {
        private static void Prefix(ExtractionPoint __instance)
        {
            if (__instance.shopStation && __instance.shopButton && __instance.shopButton.IsChildOf(__instance.shopStation))
                ShopPositions.GetOrCreateValue(__instance).Position = __instance.shopButton.position;
        }
    }

    [HarmonyPatch(typeof(ExtractionPoint), "StateExtracting")]
    private static class FinishPendingCancellation
    {
        private static bool Prefix(ExtractionPoint __instance, ExtractionPoint.State ___currentState,
            ExtractionPoint.State ___stateSetTo, bool ___tubeHit)
        {
            // The game applies the queued state after updating the current animation.
            if (___currentState != ExtractionPoint.State.Extracting || ___stateSetTo != ExtractionPoint.State.Cancel || ___tubeHit)
                return true;

            if (__instance.hurtColliders)
                __instance.hurtColliders.SetActive(false);
            return false;
        }
    }

    [HarmonyPatch(typeof(CosmeticWorldObject), "HealthLogic")]
    private static class ButtonProgress
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> source)
        {
            var instructions = source.ToList();
            var healthMax = AccessTools.Field(typeof(NotValuableObject), nameof(NotValuableObject.healthMax));
            int index = instructions.FindIndex(instruction => instruction.LoadsField(healthMax));
            if (index < 0 || index + 3 >= instructions.Count
                || instructions[index + 1].opcode != OpCodes.Conv_R4 || instructions[index + 2].opcode != OpCodes.Div
                || instructions[index + 3].opcode != OpCodes.Stloc_0)
                throw new InvalidOperationException("Could not locate the cosmetic box display ratio.");

            // The original code animates the meter and sends changes to vanilla clients.
            instructions.Insert(index + 3, new CodeInstruction(OpCodes.Ldarg_0));
            instructions.Insert(index + 4, CodeInstruction.Call(typeof(ButtonProgress), nameof(DisplayRatio)));
            return instructions;
        }

        private static float DisplayRatio(float health, CosmeticWorldObject target) =>
            instance is { } manual && manual.box == target && manual.point is { } extraction && extraction
                ? RoundControls.DeliveryProgress(extraction) : health;
    }

    [HarmonyPatch(typeof(CosmeticWorldObject), nameof(CosmeticWorldObject.Extract))]
    private static class ButtonExtraction
    {
        private static bool Prefix(CosmeticWorldObject __instance) => !IsButton(__instance);
    }

    [HarmonyPatch(typeof(HurtCollider), "CanHit")]
    private static class ButtonCrushProtection
    {
        // A crushing collider can destroy an object directly, bypassing impact protection.
        private static bool Prefix(GameObject hitObject, HurtCollider.HitType hitType) =>
            hitType != HurtCollider.HitType.PhysObject || instance is not { } manual
            || !manual.button || hitObject != manual.button.gameObject;
    }
}
