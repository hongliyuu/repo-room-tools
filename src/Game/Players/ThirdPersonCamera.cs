using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace RoomTools.Game;

internal sealed class ThirdPersonCamera
{
    private const float CameraRadius = 0.18f;
    private const float MinimumClearDistance = 0.4f;
    internal const int MinimumDistance = 10;
    internal const int MaximumDistance = 45;

    private static ThirdPersonCamera? instance;
    private static AccessTools.FieldRef<CameraPosition, bool> overrideActive = null!;
    private static AccessTools.FieldRef<CameraPosition, Vector3> overrideTarget = null!;
    private static AccessTools.FieldRef<CameraPosition, float> overrideTimer = null!;
    private static AccessTools.FieldRef<PhysGrabber, LayerMask> grabMask = null!;
    private static AccessTools.FieldRef<PlayerAvatarVisuals, PlayerAvatarRightArm> rightArm = null!;
    private readonly int terrain = LayerMask.GetMask("Default", "Ground", "Wall", "StaticGrabObject", "PhysGrabObjectHinge");
    private readonly RaycastHit[] selectionHits = new RaycastHit[24];
    private CameraPosition? ownedCamera;
    private Vector3 lastTarget;
    private float clearDistance;
    private bool active;

    internal ThirdPersonCamera(ConfigFile config)
    {
        Enabled = config.Bind("ThirdPerson", "Enabled", false,
            "Allow the third-person shortcut during gameplay.");
        Distance = config.Bind("ThirdPerson", "DistanceDecimeters", 30,
            new ConfigDescription("Third-person camera distance in tenths of a meter.",
                new AcceptableValueRange<int>(MinimumDistance, MaximumDistance)));
        Shortcut = config.Bind("Input", "ToggleThirdPerson", new KeyboardShortcut(KeyCode.V));
    }

    internal ConfigEntry<bool> Enabled { get; }
    internal ConfigEntry<int> Distance { get; }
    internal ConfigEntry<KeyboardShortcut> Shortcut { get; }
    internal bool Active => active;
    internal bool Available => instance == this;

    // 开关只控制快捷键是否可用；快捷键负责进入或退出第三人称。
    internal void SetEnabled(bool enabled)
    {
        Enabled.Value = enabled;
        if (!enabled)
        {
            active = false;
            Reset();
        }
    }

    internal bool Toggle()
    {
        if (!Available || !Enabled.Value)
            return false;
        if (active)
        {
            Reset();
            return true;
        }
        if (!CanUse(CameraPosition.instance))
            return false;
        active = true;
        return true;
    }

    internal void Install(Harmony harmony)
    {
        overrideActive = AccessTools.FieldRefAccess<CameraPosition, bool>("overridePositionActive");
        overrideTarget = AccessTools.FieldRefAccess<CameraPosition, Vector3>("overridePositionTarget");
        overrideTimer = AccessTools.FieldRefAccess<CameraPosition, float>("overridePositionTimer");
        grabMask = AccessTools.FieldRefAccess<PhysGrabber, LayerMask>("mask");
        rightArm = AccessTools.FieldRefAccess<PlayerAvatarVisuals, PlayerAvatarRightArm>("playerAvatarRightArm");
        harmony.Patch(AccessTools.DeclaredMethod(typeof(CameraPosition), "Update"),
            prefix: new HarmonyMethod(typeof(ThirdPersonCamera), nameof(BeforeCameraUpdate)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(PhysGrabber), "RayCheck", new[] { typeof(bool) }),
            transpiler: new HarmonyMethod(typeof(ThirdPersonCamera), nameof(AlignGrabRay)));
        instance = this;
    }

    internal void Reset()
    {
        active = false;
        Release();
    }

    // 临时不可用（看地图、开车、倒地、被其他相机接管、贴墙、切关）只交还镜头，退出第三人称只走 Reset。
    internal void Release()
    {
        if (Owns(ownedCamera))
            overrideTimer(ownedCamera!) = 0f;
        ownedCamera = null;
        clearDistance = 0f;
    }

    internal void Uninstall()
    {
        Reset();
        if (instance == this)
            instance = null;
    }

    private bool Owns(CameraPosition? camera) => camera && camera == ownedCamera
        && overrideActive(camera) && overrideTarget(camera).Equals(lastTarget);

    private static void BeforeCameraUpdate(CameraPosition __instance) => instance?.UpdateCamera(__instance);

    private static bool CanUse(CameraPosition? camera)
    {
        var view = instance;
        var controller = PlayerController.instance;
        var avatar = controller ? controller.playerAvatarScript : null;
        var aim = CameraAim.Instance;
        var anchor = camera ? camera.playerTransform : null;
        return view != null && camera && camera.isActiveAndEnabled && aim is not null && aim && anchor is not null && anchor
            && SceneItems.CanRead
            && GameDirector.instance && GameDirector.instance.currentState == GameDirector.gameState.Main
            && avatar is not null && avatar && avatar == PlayerAvatar.instance
            && PlayerRoster.GetLife(avatar) == PlayerLife.Alive
            && avatar.localCamera && avatar.playerAvatarVisuals && rightArm(avatar.playerAvatarVisuals)
            && AudioManager.instance && LevelGenerator.Instance
            && !(Map.Instance && Map.Instance.Active && !MapOverlayState.Active) && !SemiFunc.InputHold(InputKey.Map)
            && !ItemVehicle.GetVehicleForPlayer(avatar);
    }

    private void UpdateCamera(CameraPosition camera)
    {
        if (camera != CameraPosition.instance)
            return;

        if (!Enabled.Value || !active)
        {
            Reset();
            return;
        }

        if (!CanUse(camera))
        {
            Release();
            return;
        }

        var avatar = PlayerAvatar.instance;
        var aim = CameraAim.Instance!;
        var anchor = camera.playerTransform!;

        if (overrideActive(camera) && !Owns(camera))
        {
            Release();
            return;
        }

        var pivot = anchor.parent ? anchor.parent.TransformPoint(anchor.localPosition + camera.playerOffset)
            : anchor.position + camera.playerOffset;
        var offset = -aim.transform.forward * (Distance.Value * 0.1f) + aim.transform.right * 0.4f;
        var direction = offset.normalized;
        float maximum = offset.magnitude;
        if (Physics.CheckSphere(pivot, CameraRadius, terrain, QueryTriggerInteraction.Ignore))
            maximum = 0f;
        else if (Physics.SphereCast(pivot, CameraRadius, direction, out var wall, maximum, terrain, QueryTriggerInteraction.Ignore))
            maximum = Mathf.Max(0f, wall.distance - 0.08f);

        if (maximum < MinimumClearDistance)
        {
            Release();
            return;
        }

        // Retract immediately at walls, then extend smoothly as space opens up.
        clearDistance = Owns(camera)
            ? Mathf.Min(maximum, Mathf.MoveTowards(clearDistance, maximum, Time.unscaledDeltaTime * 7f))
            : Mathf.Min(maximum, 0.7f);
        lastTarget = pivot + direction * clearDistance;
        camera.OverridePosition(lastTarget, 0.12f);
        ownedCamera = camera;
        avatar.playerAvatarVisuals.ShowSelfOverride(0.12f);
    }

    private static IEnumerable<CodeInstruction> AlignGrabRay(IEnumerable<CodeInstruction> source)
    {
        var instructions = source.ToList();
        var cameraOrigin = AccessTools.Method(typeof(PlayerLocalCamera), nameof(PlayerLocalCamera.GetOverrideTransform));
        var forward = AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.forward));
        int index = instructions.FindIndex(instruction => instruction.Calls(cameraOrigin));
        int direction = index + 3;
        if (index < 0 || direction >= instructions.Count || !instructions[direction].Calls(forward))
            throw new InvalidOperationException("Could not locate the native grab ray direction.");

        var loadGrabber = instructions[direction];
        loadGrabber.opcode = OpCodes.Ldarg_0;
        loadGrabber.operand = null;
        instructions.Insert(direction + 1, CodeInstruction.Call(typeof(ThirdPersonCamera), nameof(GrabDirection)));
        return instructions;
    }

    private static Vector3 GrabDirection(Transform origin, PhysGrabber grabber)
    {
        var view = instance;
        if (view == null || !view.Owns(CameraPosition.instance) || !view.Enabled.Value || grabber != PhysGrabber.instance)
            return origin.forward;
        var camera = Camera.main;
        if (!camera)
            return origin.forward;

        var ray = camera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
        // Start at the player's depth so objects behind them can't win the selection.
        float depth = Mathf.Max(0f, Vector3.Dot(origin.position - ray.origin, ray.direction));
        var start = ray.GetPoint(depth);
        float range = Mathf.Max(10f, grabber.grabRange);
        int count = Physics.RaycastNonAlloc(new Ray(start, ray.direction), view.selectionHits, range, grabMask(grabber),
            QueryTriggerInteraction.Ignore);
        var target = start + ray.direction * range;
        for (int i = 0; i < count; i++)
        {
            var hit = view.selectionHits[i];
            if (hit.distance >= range || hit.collider.GetComponentInParent<PlayerAvatar>() == grabber.playerAvatar)
                continue;
            range = hit.distance;
            target = hit.point;
        }
        var direction = target - origin.position;
        return direction.sqrMagnitude > 0.0001f ? direction.normalized : origin.forward;
    }
}
