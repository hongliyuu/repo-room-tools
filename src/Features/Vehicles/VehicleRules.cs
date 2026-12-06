using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using RoomTools.Game;
using UnityEngine;

namespace RoomTools.Features.Vehicles;

internal sealed partial class VehicleRules
{
    private const float LandingProbeLift = 0.35f;
    private const float FloorDropTolerance = 0.6f;
    private const float RideClearance = 0.24f;
    private const float ParkClearance = 0.08f;
    private const float StairSampleDistance = 0.22f;
    private const int StairSampleCount = 9;
    private const float MaximumRiser = 0.38f;
    private const float MaximumClimbPreview = 1f;
    private const float MinimumRiser = 0.045f;
    private const float MaximumClimbPitch = 27f;
    private const float ClimbPitchSpeed = 100f;
    private const float LevelingSpeed = 9f;
    private const float TerrainSpeed = 2.4f;
    private const float TerrainAcceleration = 14f;
    private const float LiftSpeed = 2f;
    private const float LandingSpeed = 0.8f;
    private const float GroundContactDistance = 0.08f;
    private const float LiftAcceleration = 8f;
    private const float GrabLiftDeadZone = 0.05f;
    private const float HeightGain = 9f;
    private const float DeepGroundCheckDrop = 1.5f;
    private const float AutoRightStrength = 18f;

    private static readonly int TerrainLayer = LayerMask.NameToLayer("Default");
    private readonly RaycastHit[] landingHits = new RaycastHit[24];
    private readonly Collider[] landingOverlaps = new Collider[24];
    private readonly RaycastHit[] pitHits = new RaycastHit[32];
    private readonly ConditionalWeakTable<Rigidbody, HoverState> hoverStates = new();
    private readonly HashSet<Rigidbody> lockedBodies = new();
    private Vector3? cameraOffsetOriginal;
    internal VehicleLiftInput LiftInput { get; }
    private static VehicleRules? Instance { get; set; }
    internal ConfigEntry<bool> HoverCarts { get; }
    internal ConfigEntry<bool> HoverVehicles { get; }
    internal ConfigEntry<bool> DrivingLift { get; }
    internal ConfigEntry<bool> AutoRight { get; }
    internal ConfigEntry<int> CameraHeight { get; }

    internal VehicleRules(ConfigFile config)
    {
        LiftInput = new VehicleLiftInput(this);
        HoverCarts = config.Bind("Vehicles", "HoverCarts", false, "Keep hand carts hovering over gaps.");
        HoverVehicles = config.Bind("Vehicles", "HoverVehicles", false, "Keep driveable vehicles hovering over gaps.");
        DrivingLift = config.Bind("Vehicles", "DrivingLift", false, "Hold Space to rise and Ctrl to descend while driving.");
        AutoRight = config.Bind("Vehicles", "AutoRight", false, "Automatically right a tipped cargo vehicle.");
        CameraHeight = config.Bind("Vehicles", "CameraHeight", 0,
            new ConfigDescription("Driving camera height offset in centimeters.",
                new AcceptableValueRange<int>(-100, 200)));
    }

    internal bool Available => Instance == this;
    internal bool CanConfigure => Available && (RoomControls.CurrentRoom == null || RoomControls.HostRoom != null
        || RoomAdmins.CanAdminRequest);
    internal bool CanLift => DrivingLift.Value && SceneItems.CanMoveItems;
    private static VehicleRules? HostRules => Instance != null && GameManager.instance
        && SemiFunc.IsMasterClientOrSingleplayer() ? Instance : null;

    // 驾驶视角高度只改本地 CameraPosition 偏移，离开驾驶座后恢复原值。
    internal void ApplyCameraHeight()
    {
        var camera = CameraPosition.instance;
        if (!camera)
            return;
        var avatar = PlayerAvatar.instance;
        var vehicle = avatar ? ItemVehicle.GetVehicleForPlayer(avatar) : null;
        if (vehicle)
        {
            cameraOffsetOriginal ??= camera.playerOffset;
            var offset = camera.playerOffset;
            offset.y = cameraOffsetOriginal.Value.y + CameraHeight.Value * 0.01f;
            camera.playerOffset = offset;
        }
        else if (cameraOffsetOriginal is { } original)
        {
            camera.playerOffset = original;
            cameraOffsetOriginal = null;
        }
    }

    // 载货车翻倒时给车体一个回正力矩；只在房主物理侧执行。
    internal void ApplyAutoRight(ItemVehicle vehicle)
    {
        if (!AutoRight.Value || HostRules == null || !vehicle || !vehicle.rb)
            return;
        var grab = vehicle.GetComponent<PhysGrabObject>();
        if (grab && grab.dead)
            return;
        var body = vehicle.rb;
        var up = body.rotation * Vector3.up;
        var cross = Vector3.Cross(up, Vector3.up);
        if (cross.sqrMagnitude < 0.0025f)
            return;
        float angle = Vector3.Angle(up, Vector3.up);
        body.AddTorque(cross.normalized * (AutoRightStrength * Mathf.Clamp01(angle / 45f)),
            ForceMode.Acceleration);
        var angular = body.angularVelocity;
        body.angularVelocity = new Vector3(angular.x * 0.85f, angular.y, angular.z * 0.85f);
    }

    // 安装悬浮补丁后接收驾驶输入，卸载时配对解除订阅。
    internal void Install(Harmony harmony)
    {
        harmony.PatchAll(typeof(CartHover));
        harmony.PatchAll(typeof(VehicleHover));
        harmony.PatchAll(typeof(HoverGroundCheck));
        harmony.PatchAll(typeof(PitDamage));
        harmony.PatchAll(typeof(PitForce));
        LiftInput.Install();
        Instance = this;
        SceneItems.VehicleMoved += OnVehicleMoved;
    }

    internal void Uninstall()
    {
        SceneItems.VehicleMoved -= OnVehicleMoved;
        Reset();
        LiftInput.Dispose();
        Instance = null;
    }

}
