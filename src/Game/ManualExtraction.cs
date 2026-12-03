using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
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
    private static readonly System.Reflection.MethodInfo? Blink = AccessTools.DeclaredMethod(typeof(CosmeticWorldObject),
        "BlinkStart", new[] { typeof(CosmeticWorldObject.BlinkType), typeof(bool) });
    private static readonly AccessTools.FieldRef<CosmeticWorldObject, bool> BoxInExtraction =
        AccessTools.FieldRefAccess<CosmeticWorldObject, bool>("inExtraction");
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
    internal ConfigEntry<bool> UnlimitedSpawnedBoxes { get; }

    internal ManualExtraction(ConfigFile config, ManualLogSource logger, RoomActivity activity)
    {
        this.logger = logger;
        this.activity = activity;
        Enabled = config.Bind("Round", "ManualExtraction", true, "Confirm extraction by grabbing the button beside the active point.");
        UnlimitedSpawnedBoxes = config.Bind("Round", "UnlimitedSpawnedBoxes", false,
            "Let RoomTools-spawned cosmetic boxes bypass the vanilla extraction limit. Only clients with RoomTools receive the reward.");
    }

    internal void Install(Harmony harmony)
    {
        harmony.PatchAll(typeof(HaulCheck));
        harmony.PatchAll(typeof(ButtonExtraction));
        harmony.PatchAll(typeof(ButtonCrushProtection));
        harmony.PatchAll(typeof(ButtonProgress));
        harmony.PatchAll(typeof(FinishPendingCancellation));
        harmony.PatchAll(typeof(SpawnedBoxExtraction));
        harmony.PatchAll(typeof(UnlimitedSpawnedBoxExtraction));
        instance = this;
    }

    internal string? BlockReason => RoomControls.CurrentRoom != null && RoomControls.HostRoom == null
        && !RoomAdmins.CanAdminRequest ? "midRunHostOnly"
        : Chainloader.PluginInfos.ContainsKey("Vippy.BigFriendlyButton") ? "manualExtractionExternal"
        : instance != this ? "manualExtractionUnavailable" : null;

    internal bool CanConfigureBoxLimit => RoomControls.CurrentRoom == null || RoomControls.HostRoom != null
        || RoomAdmins.CanAdminRequest;

    internal static PhysGrabObject? LocalButton => instance?.button;

    internal static bool IsButton(Component item) => (instance?.button is { } active && active
        && item.gameObject == active.gameObject) || (item.TryGetComponent<PhotonView>(out var view)
        && view.InstantiationData is { } data
        && (data.Length == 1 && ButtonMarker.Equals(data[0]) || data.Length == 4 && ButtonMarker.Equals(data[3])));

    // 按钮跟随当前可操作的提取点。点位变化时回收旧按钮，放置失败时限速重试。
    internal void Refresh()
    {
        var active = Enabled.Value && BlockReason == null ? RoundControls.ManualExtractionPoint : null;
        if (!ReferenceEquals(point, active))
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

    // 原版对象和联机视图都就绪后，再把生成结果交给按钮刷新。
    private string? CreateButton(ExtractionPoint active)
    {
        if (!ValuableDirector.instance)
            return "the item catalog is not ready";

        bool online = GameManager.Multiplayer();
        var prefab = SpawnCatalog.ReadCosmeticBoxes().Where(setup => setup.rarity == SemiFunc.Rarity.Common)
            .Select(setup => setup.prefab)
            .FirstOrDefault(reference => reference.Prefab.TryGetComponent<PhysGrabObject>(out _)
                && (!online || reference.Prefab.TryGetComponent<PhotonView>(out _)));
        if (prefab == null)
            return "the common cosmetic box prefab is unavailable";

        (buttonPosition, buttonRotation, var panelScale) = ButtonPose(active, prefab.Prefab);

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
        var spawnedButton = spawned.GetComponent<PhysGrabObject>();
        var spawnedBox = spawned.GetComponent<CosmeticWorldObject>();
        var view = online ? spawned.GetComponent<PhotonView>() : null;
        if (spawnedButton && spawnedBox && (!online || (view && view.ViewID != 0)))
        {
            (button, box, buttonView) = (spawnedButton, spawnedBox, view);
            logger.LogInfo($"Manual extraction button placed using {prefab.PrefabName} at {buttonPosition:F2}, yaw={buttonRotation.eulerAngles.y:F0}, scale={spawned.transform.localScale:F2}.");
            FlashBox(box);
            return null;
        }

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

    // 以撤离台自身的入口和右沿定位按钮，所有点位使用相同的偏移和朝向。
    private static (Vector3 Position, Quaternion Rotation, Vector3 Scale) ButtonPose(ExtractionPoint point, GameObject prefab)
    {
        var outward = -Vector3.ProjectOnPlane(point.transform.forward, Vector3.up).normalized;
        var rampPosition = RoundControls.ExtractionEntrance(point);

        int roomLayer = LayerMask.NameToLayer("RoomVolume");
        var volume = point.roomVolume ? point.roomVolume.GetComponentsInChildren<BoxCollider>(true)
            .FirstOrDefault(collider => collider.gameObject.layer == roomLayer) : null;
        var platform = rampPosition;
        float forwardEdge = 0f;
        float rightEdge = 1.4f;
        if (volume)
        {
            // 使用原版触发区的几何尺寸，启用状态和周围碰撞体都不会改变按钮位置。
            platform = volume.transform.TransformPoint(volume.center);
            var entranceDirection = Vector3.ProjectOnPlane(rampPosition - platform, Vector3.up);
            if (point.ramp && entranceDirection.sqrMagnitude > 0.05f)
                outward = entranceDirection.normalized;
            forwardEdge = RoundControls.ProjectBoxExtent(volume, outward);
            rightEdge = RoundControls.ProjectBoxExtent(volume, Vector3.Cross(Vector3.up, outward));
            platform.y -= RoundControls.ProjectBoxExtent(volume, Vector3.up);
        }

        var right = Vector3.Cross(Vector3.up, outward);
        var edge = platform + outward * (forwardEdge - 0.22f) + right * (rightEdge + 0.16f);
        var scale = prefab.transform.localScale;
        var health = prefab.GetComponent<CosmeticWorldObject>().health;
        var localFace = health && health.forwardTransform
            ? prefab.transform.InverseTransformDirection(health.forwardTransform.forward) : Vector3.forward;
        if (Mathf.Abs(localFace.x) > Mathf.Abs(localFace.z))
        {
            scale.x *= PanelDepthScale;
            localFace = Vector3.right * Mathf.Sign(localFace.x);
        }
        else
        {
            scale.z *= PanelDepthScale;
            localFace = localFace.z < 0f ? Vector3.back : Vector3.forward;
        }
        var rotation = Quaternion.LookRotation(outward) * Quaternion.Inverse(Quaternion.LookRotation(localFace));
        if (SceneSpawning.FindBounds(prefab, rotation, scale) is { } bounds)
            edge += Vector3.up * (bounds.extents.y + 0.05f) - bounds.center;
        return (edge, rotation, scale);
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

    // 生成箱带有独立标记，和手动提取按钮、原版箱子区分。
    private static bool IsSpawnedBox(CosmeticWorldObject box) =>
        box && box.TryGetComponent(out PhotonView view) && view.ViewID != 0
        && view.InstantiationData is { Length: 1 } data
        && data[0] is string marker && marker == SceneSpawning.SpawnMarker;

    // 生成的箱子进入提取区后，等客机本地 inExtraction 同步再发 ExtractRPC。
    // 纯原版队友的 ExtractRPC 首行会检查 inExtraction，过早发送会直接返回、没有奖励。
    [HarmonyPatch(typeof(CosmeticWorldObject), nameof(CosmeticWorldObject.Extract))]
    private static class SpawnedBoxExtraction
    {
        private static readonly HashSet<int> Pending = new();
        private static readonly HashSet<int> Releasing = new();

        private static bool Prefix(CosmeticWorldObject __instance)
        {
            if (!GameManager.Multiplayer() || !PhotonNetwork.IsMasterClient
                || IsButton(__instance) || !IsSpawnedBox(__instance)
                || !__instance.TryGetComponent(out PhotonView view) || view.ViewID == 0)
                return true;

            if (Releasing.Remove(view.ViewID))
                return true;
            if (Pending.Contains(view.ViewID))
                return false;

            Pending.Add(view.ViewID);
            __instance.StartCoroutine(Delay(__instance, view.ViewID));
            return false;
        }

        private static IEnumerator Delay(CosmeticWorldObject box, int viewId)
        {
            yield return new WaitForSecondsRealtime(0.75f);
            try
            {
                if (box && BoxInExtraction(box))
                {
                    Releasing.Add(viewId);
                    box.Extract();
                }
            }
            finally
            {
                Pending.Remove(viewId);
                Releasing.Remove(viewId);
            }
        }
    }

    // 开关只对带标记的生成箱生效，跳过原版饰品箱数量上限。
    // 原版客机没有这个补丁，仍会按原版上限处理，所以提示里必须说明只对装了本模组的客户端生效。
    [HarmonyPatch(typeof(CosmeticWorldObject), "ExtractRPC")]
    private static class UnlimitedSpawnedBoxExtraction
    {
        private static bool Prefix(CosmeticWorldObject __instance, PhotonMessageInfo _info)
        {
            if (instance is not { } manual
                || RoomStateSync.Read(manual.UnlimitedSpawnedBoxes) is not true
                || !IsSpawnedBox(__instance)
                || !SemiFunc.MasterOnlyRPC(_info))
                return true;

            if (CosmeticWorldObjectUI.instance is { } ui)
                ui.Add(__instance.rarity);
            if (RoundDirector.instance is { } director)
                director.CosmeticWorldObjectExtracted(__instance.rarity);
            return false;
        }
    }
}
