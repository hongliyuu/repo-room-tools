using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using RoomTools.Features.Players;
using UnityEngine;

namespace RoomTools.Game;

internal sealed class ItemUtilityRules
{
    internal const int MinimumHealingPerSecond = 1;
    internal const int MaximumHealingPerSecond = 100;
    internal const int MaximumCargoRangeMultiplier = 30;
    private const float LandingProbeDepth = 6f;
    private const float LandingProbeLift = 0.35f;
    private const float WheelStepProbeLift = 0.45f;
    private const float WheelDropTolerance = 0.45f;
    private const float DrivingGroundClearance = 0.25f;
    private const float StairLookAhead = 0.8f;
    private const float StairSampleSpacing = 0.2f;
    private const float MaximumStepRise = 0.4f;
    private const float MinimumStairRise = 0.03f;
    private const float SingleStepRise = 0.22f;
    private const float LiftSpeed = 2f;
    private const float LandingSpeed = 0.8f;
    private const float LiftAcceleration = 8f;
    private const float HoverLevelSpeed = 6f;
    private const float GrabLiftDeadZone = 0.05f;
    private const float HoverReturnSpeed = 1.25f;
    private const float HoverHeightGain = 9f;
    private const float DeepGroundCheckDrop = 1.5f;
    private static readonly int TerrainLayer = LayerMask.NameToLayer("Default");
    private static readonly Action<ItemBattery, int, bool, bool> SyncBattery =
        AccessTools.MethodDelegate<Action<ItemBattery, int, bool, bool>>(
            AccessTools.DeclaredMethod(typeof(ItemBattery), "BatteryFullPercentChange"));
    private readonly RaycastHit[] landingHits = new RaycastHit[24];
    private readonly Collider[] landingOverlaps = new Collider[24];
    private readonly ConditionalWeakTable<Rigidbody, HoverState> hoverStates = new();
    internal VehicleLiftInput LiftInput { get; }
    private ChargingStation? healingStation;
    private double nextHealingAt;

    internal static ItemUtilityRules? Instance { private get; set; }
    internal ConfigEntry<bool> Tools { get; }
    internal ConfigEntry<bool> Weapons { get; }
    internal ConfigEntry<bool> Drones { get; }
    internal ConfigEntry<bool> Vehicles { get; }
    internal ConfigEntry<bool> HoverCarts { get; }
    internal ConfigEntry<bool> HoverVehicles { get; }
    internal ConfigEntry<bool> DrivingLift { get; }
    internal ConfigEntry<int> CargoRangeMultiplier { get; }
    internal ConfigEntry<bool> LimitSize { get; }
    internal ConfigEntry<bool> UseOriginalCargoValueLimit { get; }
    internal ConfigEntry<bool> FreeCharging { get; }
    internal ConfigEntry<bool> StationHealing { get; }
    internal ConfigEntry<int> HealingPerSecond { get; }

    internal ItemUtilityRules(ConfigFile config)
    {
        LiftInput = new VehicleLiftInput(this);
        Tools = config.Bind("Items", "UnlimitedToolBattery", false, "Keep tool batteries charged.");
        Weapons = config.Bind("Items", "UnlimitedWeaponBattery", false, "Keep weapon batteries charged.");
        Drones = config.Bind("Items", "UnlimitedDroneBattery", false, "Keep drone batteries charged.");
        Vehicles = config.Bind("Vehicles", "UnlimitedBattery", false, "Keep vehicle batteries charged.");
        HoverCarts = config.Bind("Vehicles", "HoverCarts", false, "Keep hand carts hovering over gaps.");
        HoverVehicles = config.Bind("Vehicles", "HoverVehicles", false, "Keep driveable vehicles hovering over gaps.");
        DrivingLift = config.Bind("Vehicles", "DrivingLift", false, "Hold Space to rise and Ctrl to descend while driving.");
        CargoRangeMultiplier = config.Bind("Vehicles", "CargoRangeMultiplier", 1,
            new ConfigDescription("Horizontal detection range multiplier for enclosed cargo compartments.",
                new AcceptableValueRange<int>(1, MaximumCargoRangeMultiplier)));
        LimitSize = config.Bind("Vehicles", "LimitCargoSize", true, "Use original cargo size checks.");
        UseOriginalCargoValueLimit = config.Bind("Vehicles", "UseOriginalCargoValueLimit", true, "Use the original cargo value limit.");
        FreeCharging = config.Bind("ChargingStation", "FreeCharging", false, "Recharge items without spending station charge.");
        StationHealing = config.Bind("ChargingStation", "HealPlayers", false, "Heal players in the charging area.");
        HealingPerSecond = config.Bind("ChargingStation", "HealingPerSecond", 10,
            new ConfigDescription("Health restored per second to each player in the charging area.",
                new AcceptableValueRange<int>(MinimumHealingPerSecond, MaximumHealingPerSecond)));
    }

    internal bool Available => Instance == this;
    internal bool CanConfigure => Available && (RoomControls.CurrentRoom == null || RoomControls.HostRoom != null);
    private static ItemUtilityRules? HostRules => Instance != null && GameManager.instance
        && SemiFunc.IsMasterClientOrSingleplayer() ? Instance : null;

    private void HealAtStation(ChargingStation station, Transform area)
    {
        if (station != ChargingStation.instance)
            return;

        if (!StationHealing.Value || !area || !RoundControls.CanEdit || SemiFunc.RunIsShop())
        {
            healingStation = null;
            return;
        }

        double now = Time.timeAsDouble;
        if (healingStation != station)
        {
            healingStation = station;
            nextHealingAt = now + 1d;
        }
        if (now < nextHealingAt)
            return;
        nextHealingAt = now + 1d;

        Vector3 size = area.lossyScale;
        var bounds = new Bounds(Vector3.zero, new Vector3(Mathf.Abs(size.x), Mathf.Abs(size.y), Mathf.Abs(size.z)));
        Quaternion inverse = Quaternion.Inverse(area.rotation);
        Vector3 up = inverse * Vector3.up;
        int rate = HealingPerSecond.Value;
        foreach (var player in SemiFunc.PlayerGetAll())
        {
            if (!player)
                continue;

            // Test the player's body above their feet against the raised charging volume.
            Vector3 feet = inverse * (player.transform.position - area.position);
            bool inArea = bounds.Contains(feet)
                || (bounds.IntersectRay(new Ray(feet, up), out float height) && height <= 1.2f);
            if (!inArea || PlayerRoster.GetLife(player) != PlayerLife.Alive
                || PlayerRoster.TryReadHealth(player) is not { } health || health.Current <= 0 || health.Current >= health.Max)
                continue;

            player.playerHealth.HealOther(Mathf.Min(rate, health.Max - health.Current), false);
        }
    }

    internal void Install(Harmony harmony)
    {
        harmony.PatchAll(typeof(Battery));
        harmony.PatchAll(typeof(BatteryDrain));
        harmony.PatchAll(typeof(RevolverBattery));
        harmony.PatchAll(typeof(DuckBattery));
        harmony.PatchAll(typeof(VehicleBattery));
        harmony.PatchAll(typeof(CartHover));
        harmony.PatchAll(typeof(VehicleHover));
        harmony.PatchAll(typeof(HoverGroundCheck));
        harmony.PatchAll(typeof(HoverDownforce));
        harmony.PatchAll(typeof(CargoRange));
        harmony.PatchAll(typeof(CargoRange.SizeFilter));
        harmony.PatchAll(typeof(Cargo));
        harmony.PatchAll(typeof(CargoIntake));
        harmony.PatchAll(typeof(CargoIntake.KeepHatchOpen));
        harmony.PatchAll(typeof(CargoCompletion));
        harmony.PatchAll(typeof(CargoFull));
        harmony.PatchAll(typeof(Station));
        LiftInput.Install();
        Instance = this;
    }

    private sealed class HoverState
    {
        internal float Height;
        internal bool Suspended;
        internal bool CartLifting;
        internal bool ManualLift;
        internal bool DrivingHover;
        internal bool HasWheelSupport;
        internal float RideHeight;
        internal float? FloorHeight;
        internal float TakeoffGround;
        internal float VerticalSpeed;
    }

    private enum Landing { Gap, Ground, Pit }

    private void UpdateHoverState(PhysGrabObject obj, Rigidbody body, bool enabled, ItemVehicle? vehicle = null,
        float throttle = 0f)
    {
        if (!body)
            return;
        int direction = vehicle ? LiftInput.DirectionFor(vehicle) : 0;
        bool hasManualLift = hoverStates.TryGetValue(body, out var existing) && existing.ManualLift;
        if ((!enabled && !hasManualLift && direction <= 0) || !obj || obj.dead || body.isKinematic || obj.colliders == null)
        {
            hoverStates.Remove(body);
            return;
        }

        Bounds? shape = null;
        foreach (var part in obj.colliders)
        {
            if (!part || !part.TryGetComponent<Collider>(out var collider) || !collider.enabled
                || collider.isTrigger || collider.attachedRigidbody != body)
                continue;
            var bounds = shape ?? collider.bounds;
            bounds.Encapsulate(collider.bounds);
            shape = bounds;
        }
        if (shape is not { } footprint)
        {
            hoverStates.Remove(body);
            return;
        }

        var state = hoverStates.GetValue(body, static activeBody => new HoverState { Height = activeBody.position.y });
        if (!state.ManualLift && (direction > 0 || (direction < 0 && state.Suspended && !state.HasWheelSupport)))
        {
            state.ManualLift = true;
            state.TakeoffGround = state.FloorHeight ?? footprint.min.y;
        }
        if (state.ManualLift)
        {
            float grabLift = direction == 0 && !ItemVehicle.GetSeatedDriverForPhysObject(obj)
                ? GrabLiftSpeed(obj, allowLowering: true) : 0f;
            if (UpdateDrivingLift(body, footprint, vehicle, state, direction, grabLift))
            {
                state.Suspended = true;
                return;
            }
            state.Height = body.position.y;
            state.RideHeight = body.position.y - footprint.min.y;
            state.FloorHeight = null;
        }

        if (enabled && vehicle)
            UpdateVehicleFloor(body, footprint, vehicle, state, throttle, direction);
        else
        {
            state.Suspended = enabled && IsCartOverGap(footprint);
        }
        if (!enabled)
            hoverStates.Remove(body);
        if (!state.Suspended)
        {
            state.CartLifting = false;
            state.VerticalSpeed = 0f;
            state.Height = body.position.y;
        }
    }

    private void UpdateVehicleFloor(Rigidbody body, Bounds footprint, ItemVehicle vehicle, HoverState state,
        float throttle, int liftDirection)
    {
        bool driving = vehicle.seats is { Length: > 0 } seats && seats[0].seatedPlayer;
        if (!state.DrivingHover && driving)
            state.RideHeight = body.position.y - footprint.min.y + DrivingGroundClearance;
        state.DrivingHover = driving;

        var motion = Vector3.ProjectOnPlane(body.linearVelocity, Vector3.up);
        var travel = motion * Time.fixedDeltaTime;
        float minimumFloor = (state.FloorHeight ?? footprint.min.y) - WheelDropTolerance;
        bool supported = TryGetVehicleFloor(footprint, vehicle, Vector3.zero, minimumFloor, out float floor, out float upperFloor)
            && (travel.sqrMagnitude <= 0.0001f || TryGetVehicleFloor(footprint, vehicle, travel, minimumFloor, out _, out _));
        state.Suspended = !supported || driving;
        if (!supported && state.HasWheelSupport && driving)
        {
            state.Height = body.position.y;
            state.VerticalSpeed = 0f;
        }
        state.HasWheelSupport = supported;
        if (!supported)
            return;

        state.FloorHeight = floor;
        if (!state.Suspended)
            return;

        if (liftDirection < 0)
        {
            float groundedHeight = body.position.y - footprint.min.y;
            state.RideHeight = Mathf.MoveTowards(state.RideHeight, groundedHeight, LandingSpeed * Time.fixedDeltaTime);
            state.Height = upperFloor + state.RideHeight;
            return;
        }

        var forward = motion.sqrMagnitude > 0.16f ? motion.normalized
            : Vector3.ProjectOnPlane(vehicle.transform.forward, Vector3.up).normalized * Mathf.Sign(throttle);
        float targetFloor = Mathf.Abs(throttle) > 0.05f ? FindClimbHeight(footprint, vehicle, forward, floor) : floor;
        state.Height = Mathf.Max(upperFloor, targetFloor) + state.RideHeight;
    }

    private float FindClimbHeight(Bounds footprint, ItemVehicle vehicle, Vector3 direction, float floor)
    {
        var origin = footprint.center;
        float lookAhead = StairLookAhead;
        if (vehicle.wheelFront && vehicle.wheelBack)
        {
            float front = Vector3.Dot(vehicle.wheelFront.position - origin, direction);
            float back = Vector3.Dot(vehicle.wheelBack.position - origin, direction);
            lookAhead += Mathf.Max(0f, Mathf.Max(front, back));
        }
        float previous = floor;
        int rises = 0;
        int raisedSamples = 0;
        int samples = Mathf.CeilToInt(lookAhead / StairSampleSpacing);
        for (int index = 1; index <= samples; index++)
        {
            var sample = origin + direction * (index * StairSampleSpacing);
            sample.y = previous + MaximumStepRise + 0.02f;
            var support = ProbeLanding(sample, MaximumStepRise + 0.1f, previous - 0.08f);
            if (support.Surface != Landing.Ground)
                break;
            if (support.Height - floor >= MinimumStairRise)
                raisedSamples++;
            if (support.Height - previous >= MinimumStairRise)
                rises++;
            previous = Mathf.Max(previous, support.Height);
        }
        return raisedSamples >= 2 && (rises >= 2 || previous - floor <= SingleStepRise) ? previous : floor;
    }

    private bool UpdateDrivingLift(Rigidbody body, Bounds footprint, ItemVehicle? vehicle, HoverState state,
        int direction, float grabLift)
    {
        float step = Time.fixedDeltaTime;
        float target = direction > 0 ? LiftSpeed : direction < 0 ? -LandingSpeed : grabLift;
        float speed = Mathf.MoveTowards(state.VerticalSpeed, target, LiftAcceleration * step);
        if (speed > 0f && HasTerrainInTravel(body, Vector3.up, speed * step + 0.03f))
            speed = 0f;
        if (speed < 0f && target >= 0f)
            speed = 0f;
        if (speed <= 0f && target < 0f)
        {
            var center = new Vector3(footprint.center.x, footprint.min.y + LandingProbeLift, footprint.center.z);
            var projected = body.linearVelocity * step;
            projected.y = 0f;
            float nearbyGround = state.TakeoffGround - DeepGroundCheckDrop;
            bool canLand = HasSafeLanding(footprint, center, vehicle, nearbyGround);
            if (canLand && projected.sqrMagnitude > 0.0001f)
                canLand = HasSafeLanding(footprint, center + projected, vehicle, nearbyGround);
            if (!canLand)
                speed = 0f;
            else if (HasTerrainInTravel(body, Vector3.down, 0.08f)
                || ProbeLanding(center, LandingProbeLift + 0.04f).Surface == Landing.Ground)
            {
                state.ManualLift = false;
                return false;
            }
        }
        state.VerticalSpeed = speed;
        return true;
    }

    private bool HasSafeLanding(Bounds footprint, Vector3 center, ItemVehicle? vehicle, float nearbyGround)
    {
        if (ProbeLanding(center, float.PositiveInfinity, nearbyGround, allowLowerRoom: true).Surface != Landing.Ground)
            return false;

        if (vehicle && vehicle.wheelFront && vehicle.wheelBack)
        {
            var offset = center - new Vector3(footprint.center.x, footprint.min.y + LandingProbeLift, footprint.center.z);
            var front = ProbeLanding(vehicle.wheelFront.position + offset + Vector3.up * LandingProbeLift,
                float.PositiveInfinity, nearbyGround, allowLowerRoom: true);
            var back = ProbeLanding(vehicle.wheelBack.position + offset + Vector3.up * LandingProbeLift,
                float.PositiveInfinity, nearbyGround, allowLowerRoom: true);
            if (front.Surface != Landing.Ground || back.Surface != Landing.Ground)
                return false;
        }

        return !TouchesPit(footprint, center);
    }

    // Raycasts skip a pit trigger if the vehicle is already inside it.
    private bool TouchesPit(Bounds footprint, Vector3 center)
    {
        var hullCenter = new Vector3(center.x, footprint.center.y - 0.03f, center.z);
        var midline = new Vector3(footprint.extents.x * 0.5f, footprint.extents.y, footprint.extents.z * 0.5f);
        int count = Physics.OverlapBoxNonAlloc(hullCenter, midline, landingOverlaps,
            Quaternion.identity, Physics.AllLayers, QueryTriggerInteraction.Collide);
        if (count == landingOverlaps.Length)
            return Physics.OverlapBox(hullCenter, midline, Quaternion.identity,
                Physics.AllLayers, QueryTriggerInteraction.Collide).Any(IsPitTrigger);
        for (int index = 0; index < count; index++)
            if (IsPitTrigger(landingOverlaps[index]))
                return true;
        return false;
    }

    private static bool HasTerrainInTravel(Rigidbody body, Vector3 direction, float distance)
    {
        // A body sweep can also hit the seated player or cargo. Only terrain should stop lift travel.
        foreach (var hit in body.SweepTestAll(direction, distance, QueryTriggerInteraction.Ignore))
            if (hit.collider && !hit.rigidbody && hit.collider.gameObject.layer == TerrainLayer
                && Vector3.Dot(hit.normal, -direction) >= 0.5f)
                return true;
        return false;
    }

    private bool TryGetVehicleFloor(Bounds footprint, ItemVehicle vehicle, Vector3 offset, float minimumFloor,
        out float floor, out float upperFloor)
    {
        float probeHeight = footprint.min.y + LandingProbeLift;
        var center = new Vector3(footprint.center.x, probeHeight, footprint.center.z) + offset;
        if (!vehicle.wheelFront || !vehicle.wheelBack)
        {
            var middle = ProbeLanding(center, nearbyGround: minimumFloor);
            floor = upperFloor = middle.Height;
            return middle.Surface == Landing.Ground && !TouchesPit(footprint, center);
        }

        var front = vehicle.wheelFront.position + offset;
        var back = vehicle.wheelBack.position + offset;
        front.y = Mathf.Max(front.y + LandingProbeLift, probeHeight);
        back.y = Mathf.Max(back.y + LandingProbeLift, probeHeight);
        var frontFloor = ProbeWheelFloor(front, minimumFloor);
        var backFloor = ProbeWheelFloor(back, minimumFloor);
        floor = Mathf.Min(frontFloor.Height, backFloor.Height);
        upperFloor = Mathf.Max(frontFloor.Height, backFloor.Height);
        return frontFloor.Surface == Landing.Ground && backFloor.Surface == Landing.Ground && !TouchesPit(footprint, center);
    }

    private (Landing Surface, float Height) ProbeWheelFloor(Vector3 origin, float minimumFloor)
    {
        var floor = ProbeLanding(origin, nearbyGround: minimumFloor);
        if (floor.Surface != Landing.Gap)
            return floor;

        // A wheel probe can start inside a stair riser. Look just above it, without crossing an overhang.
        var raised = origin + Vector3.up * WheelStepProbeLift;
        if (Physics.Linecast(origin, raised, 1 << TerrainLayer, QueryTriggerInteraction.Ignore))
            return floor;
        var step = ProbeLanding(raised, WheelStepProbeLift, minimumFloor);
        return step.Surface == Landing.Ground ? step : floor;
    }

    private bool IsCartOverGap(Bounds footprint)
    {
        var center = new Vector3(footprint.center.x, footprint.min.y + LandingProbeLift, footprint.center.z);
        var middle = ProbeLanding(center).Surface;
        if (middle != Landing.Gap)
            return middle == Landing.Pit;

        var side = Vector3.right * (footprint.extents.x * 0.6f);
        var end = Vector3.forward * (footprint.extents.z * 0.6f);
        return ProbeLanding(center + side).Surface != Landing.Ground && ProbeLanding(center - side).Surface != Landing.Ground
            && ProbeLanding(center + end).Surface != Landing.Ground && ProbeLanding(center - end).Surface != Landing.Ground;
    }

    private (Landing Surface, float Height) ProbeLanding(Vector3 origin, float distance = LandingProbeDepth + LandingProbeLift,
        float nearbyGround = float.NegativeInfinity, bool allowLowerRoom = false)
    {
        var hits = landingHits;
        int count = Physics.RaycastNonAlloc(origin, Vector3.down, hits, distance, Physics.AllLayers, QueryTriggerInteraction.Collide);
        if (count == hits.Length)
        {
            hits = Physics.RaycastAll(origin, Vector3.down, distance, Physics.AllLayers, QueryTriggerInteraction.Collide);
            count = hits.Length;
        }

        float floorDistance = float.PositiveInfinity;
        float pitDistance = float.PositiveInfinity;
        for (int index = 0; index < count; index++)
        {
            var hit = hits[index];
            var collider = hit.collider;
            if (collider.isTrigger)
            {
                if (IsPitTrigger(collider))
                    pitDistance = Mathf.Min(pitDistance, hit.distance);
            }
            else if (collider.gameObject.layer == TerrainLayer && !hit.rigidbody
                && hit.normal.y >= 0.6f)
            {
                floorDistance = Mathf.Min(floorDistance, hit.distance);
            }
        }
        // A pit trigger can sit above solid geometry at the bottom of the shaft.
        if (floorDistance < pitDistance)
        {
            var floor = origin + Vector3.down * floorDistance;
            if (floor.y >= nearbyGround || (allowLowerRoom
                && SemiFunc.GetRoomVolumeAtPosition(floor + Vector3.up * 0.5f, out _, out _)))
                return (Landing.Ground, floor.y);
            return (Landing.Gap, floor.y);
        }
        return (float.IsPositiveInfinity(pitDistance) ? Landing.Gap : Landing.Pit, float.NaN);
    }

    internal static bool IsPitTrigger(Collider collider) => collider && collider.isTrigger
        && (collider.GetComponentInParent<HurtCollider>() is { deathPit: true, isActiveAndEnabled: true }
            || collider.GetComponentInParent<DeathPitForce>() is { isActiveAndEnabled: true });

    private bool IsHovering(Rigidbody body) =>
        body && !body.isKinematic && hoverStates.TryGetValue(body, out var state) && state.Suspended;

    internal static void ForgetHover(Rigidbody body) => Instance?.hoverStates.Remove(body);

    private static float GrabLift(PhysGrabObject obj, bool allowLowering = false)
    {
        float lift = 0f;
        if (obj.playerGrabbing is { } grabbers)
            foreach (var grabber in grabbers)
            {
                if (!grabber || !grabber.grabbed || !grabber.physGrabPoint)
                    continue;
                float rise = grabber.physGrabPointPullerPosition.y - grabber.physGrabPoint.position.y;
                if (allowLowering ? Mathf.Abs(rise) > Mathf.Abs(lift) : rise > lift)
                    lift = rise;
            }
        return lift;
    }

    private static float GrabLiftSpeed(PhysGrabObject obj, bool allowLowering = false)
    {
        float lift = GrabLift(obj, allowLowering);
        if (lift < -GrabLiftDeadZone)
            return Mathf.Max((lift + GrabLiftDeadZone) * HoverHeightGain, -LandingSpeed);
        return Mathf.Clamp((lift - GrabLiftDeadZone) * HoverHeightGain, 0f, LiftSpeed);
    }

    private void ApplyCartHover(Rigidbody body, PhysGrabObject cart, Transform handle, PhysGrabber? handleGrabber)
    {
        if (!cart || !body || body.isKinematic || !hoverStates.TryGetValue(body, out var state) || !state.Suspended)
            return;

        float step = Time.fixedDeltaTime;
        if (state.CartLifting)
            state.Height = Mathf.Max(state.Height, body.position.y);

        // Vanilla steering suppresses grab forces at the handle. Use the same aim target as a normal grab.
        float lift = handleGrabber && handleGrabber.grabbed && handle
            ? handleGrabber.physGrabPointPullerPosition.y - handle.position.y : GrabLift(cart);
        bool lifting = lift > GrabLiftDeadZone;
        float error = state.Height - body.position.y;
        float targetSpeed = lifting
            ? Mathf.Min((lift - GrabLiftDeadZone) * HoverHeightGain, LiftSpeed)
            : Mathf.Clamp(error * HoverHeightGain, -HoverReturnSpeed, HoverReturnSpeed);
        float speed = Mathf.MoveTowards(state.VerticalSpeed, targetSpeed, LiftAcceleration * step);
        if (speed > 0f && HasTerrainInTravel(body, Vector3.up, speed * step + 0.03f))
            speed = 0f;
        state.CartLifting = speed > 0f && (lifting || state.CartLifting);
        state.VerticalSpeed = speed;

        // The cart already handles steering and rotation. Only replace its vertical movement over a gap.
        body.AddForce(Vector3.up * -body.GetAccumulatedForce(step).y, ForceMode.Force);
        var velocity = body.linearVelocity;
        float gravityStep = body.useGravity ? -Physics.gravity.y * step : 0f;
        body.linearVelocity = new Vector3(velocity.x, gravityStep + state.VerticalSpeed, velocity.z);
    }

    private void ApplyVehicleHover(Rigidbody body, PhysGrabObject obj)
    {
        if (!body || body.isKinematic || !hoverStates.TryGetValue(body, out var state) || !state.Suspended)
            return;

        float step = Time.fixedDeltaTime;
        if (!state.ManualLift)
        {
            if (!state.DrivingHover)
                state.Height = Mathf.Max(state.Height, body.position.y);
            float target = obj && !ItemVehicle.GetSeatedDriverForPhysObject(obj) ? GrabLiftSpeed(obj) : 0f;
            float error = (state.Height - body.position.y) * HoverHeightGain;
            float correction = Mathf.Clamp(error, state.DrivingHover && state.HasWheelSupport ? -LandingSpeed : 0f,
                state.DrivingHover ? LiftSpeed : HoverReturnSpeed);
            float speed = Mathf.MoveTowards(state.VerticalSpeed, target > 0f ? target : correction, LiftAcceleration * step);
            state.VerticalSpeed = speed > 0f && HasTerrainInTravel(body, Vector3.up, speed * step + 0.03f) ? 0f : speed;
        }

        // Leave collision resolution to Unity and cancel the native suspension forces only while hovering.
        float gravity = body.useGravity ? Physics.gravity.y * body.mass : 0f;
        body.AddForce(Vector3.down * (body.GetAccumulatedForce(step).y + gravity), ForceMode.Force);
        var velocity = body.linearVelocity;
        body.linearVelocity = new Vector3(velocity.x, state.VerticalSpeed, velocity.z);

        var queuedTorque = body.GetAccumulatedTorque(step);
        body.AddTorque(new Vector3(-queuedTorque.x, 0f, -queuedTorque.z), ForceMode.Force);
        var leveling = Vector3.Cross(body.rotation * Vector3.up, Vector3.up) * HoverLevelSpeed;
        body.angularVelocity = leveling + Vector3.up * body.angularVelocity.y;
    }

    private static bool UnlimitedBattery(ItemBattery battery, ItemAttributes attributes)
    {
        var rules = HostRules;
        if (rules == null)
            return false;
        if (battery.TryGetComponent<ItemRubberDuck>(out _))
            return rules.Weapons.Value;
        if (!attributes || !attributes.item)
            return false;

        return attributes.item.itemType switch
        {
            SemiFunc.itemType.drone => rules.Drones.Value,
            SemiFunc.itemType.gun or SemiFunc.itemType.melee or SemiFunc.itemType.launcher => rules.Weapons.Value,
            SemiFunc.itemType.vehicle or SemiFunc.itemType.pocket_cart or SemiFunc.itemType.cart => rules.Vehicles.Value,
            SemiFunc.itemType.tool or SemiFunc.itemType.tracker or SemiFunc.itemType.orb => rules.Tools.Value,
            _ => false
        };
    }

    internal static void RefillBattery(ItemBattery battery)
    {
        battery.batteryLife = 100f;
        SyncBattery(battery, battery.batteryBars, false, false);
    }

    [HarmonyPatch]
    private static class Battery
    {
        private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(ItemBattery), "Update");
            yield return AccessTools.DeclaredMethod(typeof(ItemBattery), "BatteryStateUpdate");
        }

        private static void Prefix(ItemBattery __instance, ItemAttributes ___itemAttributes, int ___batteryLifeInt)
        {
            if ((__instance.batteryLife < 100f || ___batteryLifeInt != __instance.batteryBars)
                && LevelGenerator.Instance && LevelGenerator.Instance.Generated && UnlimitedBattery(__instance, ___itemAttributes))
                RefillBattery(__instance);
        }
    }

    [HarmonyPatch]
    private static class BatteryDrain
    {
        private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(ItemBattery), "DrainContinuous");
            yield return AccessTools.DeclaredMethod(typeof(ItemBattery), nameof(ItemBattery.RemoveFullBar));
        }

        private static bool Prefix(ItemBattery __instance, ItemAttributes ___itemAttributes) =>
            !UnlimitedBattery(__instance, ___itemAttributes);
    }

    [HarmonyPatch(typeof(ItemRubberDuck), "Quack")]
    private static class DuckBattery
    {
        private static void Prefix(ItemBattery ___itemBattery, out bool __state)
        {
            __state = false;
            if (!___itemBattery || HostRules?.Weapons.Value != true)
                return;

            __state = true;
            if (___itemBattery.batteryLife < 100f)
                RefillBattery(___itemBattery);
        }

        private static void Postfix(ItemBattery ___itemBattery, bool __state)
        {
            // Quack subtracts directly from batteryLife instead of calling ItemBattery's drain methods.
            if (__state && ___itemBattery)
                ___itemBattery.batteryLife = 100f;
        }
    }

    [HarmonyPatch(typeof(ItemGunRevolver), "TriggerPull")]
    private static class RevolverBattery
    {
        private static void Prefix(ref int ___previousBatteryRounds, int ___loadedChambers)
        {
            if (HostRules?.Weapons.Value == true && ___loadedChambers != 0b111111)
                ___previousBatteryRounds = -1;
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> source)
        {
            var field = AccessTools.Field(typeof(RoundDirector), "debugInfiniteBattery");
            var read = AccessTools.Method(typeof(RevolverBattery), nameof(KeepChamberLoaded));
            foreach (var instruction in source)
            {
                if (instruction.LoadsField(field))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = read;
                }
                yield return instruction;
            }
        }

        private static readonly AccessTools.FieldRef<RoundDirector, bool> NativeInfinite =
            AccessTools.FieldRefAccess<RoundDirector, bool>("debugInfiniteBattery");

        private static bool KeepChamberLoaded(RoundDirector director) =>
            NativeInfinite(director) || HostRules?.Weapons.Value == true;
    }

    [HarmonyPatch(typeof(ItemVehicle), "UpdateDestructionState")]
    private static class VehicleBattery
    {
        private static void Prefix(ItemBattery ___itemBattery, bool ___isFullyDestroyed)
        {
            if (!___isFullyDestroyed && ___itemBattery && ___itemBattery.batteryLife < 100f
                && LevelGenerator.Instance && LevelGenerator.Instance.Generated && HostRules?.Vehicles.Value == true)
                RefillBattery(___itemBattery);
        }
    }

    [HarmonyPatch(typeof(PhysGrabCart), "FixedUpdate")]
    private static class CartHover
    {
        private static void Postfix(PhysGrabCart __instance, PhysGrabObject ___physGrabObject, Rigidbody ___rb,
            bool ___cartBeingPulled, PhysGrabObjectGrabArea ___physGrabObjectGrabArea)
        {
            if (HostRules is { } rules)
            {
                rules.UpdateHoverState(___physGrabObject, ___rb, rules.HoverCarts.Value);
                var grabbers = ___physGrabObjectGrabArea ? ___physGrabObjectGrabArea.listOfAllGrabbers : null;
                var handleGrabber = ___cartBeingPulled && grabbers is { Count: > 0 } ? grabbers[0] : null;
                rules.ApplyCartHover(___rb, ___physGrabObject, __instance.cartGrabPoint, handleGrabber);
            }
        }
    }

    [HarmonyPatch(typeof(ItemVehicle), "FixedUpdate")]
    private static class VehicleHover
    {
        private static void Prefix(ItemVehicle __instance, PhysGrabObject ___physGrabObject, bool ___isFullyDestroyed,
            float ___inputY)
        {
            if (HostRules is { } rules)
            {
                if (___isFullyDestroyed)
                {
                    if (__instance.rb)
                        rules.hoverStates.Remove(__instance.rb);
                    return;
                }

                rules.UpdateHoverState(___physGrabObject, __instance.rb, rules.HoverVehicles.Value, __instance, ___inputY);
            }
        }

        private static void Postfix(ItemVehicle __instance, PhysGrabObject ___physGrabObject, bool ___isFullyDestroyed)
        {
            if (!___isFullyDestroyed)
                HostRules?.ApplyVehicleHover(__instance.rb, ___physGrabObject);
        }
    }

    [HarmonyPatch(typeof(ItemVehicle), "PerformGroundCheck")]
    private static class HoverGroundCheck
    {
        private static void Postfix(ItemVehicle __instance, ref bool ___isFrontGrounded, ref bool ___isBackGrounded,
            ref bool ___groundSlopeValid)
        {
            var rules = HostRules;
            if (rules?.IsHovering(__instance.rb) == true)
            {
                ___isFrontGrounded = ___isBackGrounded = true;
                ___groundSlopeValid = false;
            }
        }
    }

    [HarmonyPatch]
    private static class HoverDownforce
    {
        private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(ItemVehicle), "ApplyWheelGrounding");
            yield return AccessTools.DeclaredMethod(typeof(ItemVehicle), "ApplySlopeDownforce");
        }

        private static bool Prefix(ItemVehicle __instance) => HostRules?.IsHovering(__instance.rb) != true;
    }

    [HarmonyPatch(typeof(PhysGrabObjectComponentInsideBoxChecker), "Update")]
    private static class CargoRange
    {
        private const float MovingScanInterval = 0.04f;
        private const float GroundClearance = 0.55f;

        private static ItemValuableBox? CargoFor(PhysGrabObjectComponentInsideBoxChecker checker)
        {
            var cargo = checker.GetComponentInParent<ItemValuableBox>();
            if (cargo && cargo.boxChecker == checker)
                return cargo;
            var vehicle = checker.GetComponentInParent<ItemVehicle>();
            return vehicle ? vehicle.GetComponentsInChildren<ItemValuableBox>().FirstOrDefault(box => box.boxChecker == checker) : null;
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> source)
        {
            var original = AccessTools.Method(typeof(Physics), nameof(Physics.OverlapBox),
                new[] { typeof(Vector3), typeof(Vector3), typeof(Quaternion), typeof(int) });
            var scan = AccessTools.Method(typeof(CargoRange), nameof(Scan));
            var instructions = source.ToList();
            int index = instructions.FindIndex(instruction => instruction.Calls(original));
            if (index < 0 || instructions.Count(instruction => instruction.Calls(original)) != 1)
                throw new InvalidOperationException("Could not find the native cargo scan.");

            instructions[index].opcode = OpCodes.Ldarg_0;
            instructions[index].operand = null;
            instructions.Insert(index + 1, new CodeInstruction(OpCodes.Call, scan));

            var interval = AccessTools.Field(typeof(PhysGrabObjectComponentInsideBoxChecker.LayerMasks), "checkInterval");
            index = instructions.FindIndex(instruction => instruction.LoadsField(interval));
            if (index < 0)
                throw new InvalidOperationException("Could not find the native cargo scan interval.");
            instructions.InsertRange(index + 1, new[]
            {
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(CargoRange), nameof(ScanInterval)))
            });
            return instructions;
        }

        private static float ScanInterval(float original, PhysGrabObjectComponentInsideBoxChecker checker) =>
            HostRules != null && CargoFor(checker) ? Mathf.Min(original, MovingScanInterval) : original;

        private static Collider[] Scan(Vector3 center, Vector3 extents, Quaternion rotation, int mask,
            PhysGrabObjectComponentInsideBoxChecker checker)
        {
            if (HostRules is { } rules && CargoFor(checker) is { } cargo)
            {
                int multiplier = rules.CargoRangeMultiplier.Value;
                extents.x *= multiplier;
                extents.z *= multiplier;
                if (cargo.GetComponentInParent<ItemVehicle>() is { } vehicle && vehicle.rb)
                {
                    var up = rotation * Vector3.up;
                    float floor = Vector3.Dot(vehicle.rb.worldCenterOfMass, up);
                    if (vehicle.wheelFront)
                        floor = Mathf.Min(floor, Vector3.Dot(vehicle.wheelFront.position, up));
                    if (vehicle.wheelBack)
                        floor = Mathf.Min(floor, Vector3.Dot(vehicle.wheelBack.position, up));
                    // Extend only the bottom of the intake so it reaches ground-level cargo.
                    float depth = Mathf.Max(0f, Vector3.Dot(center, up) - floor + GroundClearance - extents.y);
                    center -= up * (depth * 0.5f);
                    extents.y += depth * 0.5f;
                }
            }
            return Physics.OverlapBox(center, extents, rotation, mask);
        }

        [HarmonyPatch(typeof(PhysGrabObjectComponentInsideBoxChecker), "MatchesValuableTypeFilter")]
        internal static class SizeFilter
        {
            private static bool Prefix(PhysGrabObjectComponentInsideBoxChecker __instance, PhysGrabObject __0, ref bool __result)
            {
                if (HostRules?.LimitSize.Value != false || !CargoFor(__instance))
                    return true;
                __result = __0.TryGetComponent<ValuableObject>(out _);
                return false;
            }
        }
    }

    [HarmonyPatch]
    private static class Cargo
    {
        private static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(ItemValuableBox), "OnObjectsFound");
            yield return AccessTools.DeclaredMethod(typeof(ItemValuableBox), "StateIdle");
            yield return AccessTools.DeclaredMethod(typeof(ItemValuableBox), "StateOpen");
            yield return AccessTools.DeclaredMethod(typeof(ItemValuableBox), "StateAbsorbing");
        }

        private static void Prefix(ItemValuableBox __instance, out (float Value, ValuableVolume.Type Size)? __state)
        {
            __state = null;
            var rules = HostRules;
            if (rules == null || (rules.LimitSize.Value && rules.UseOriginalCargoValueLimit.Value))
                return;

            __state = (__instance.valueLimit, __instance.typeLimit);
            if (!rules.LimitSize.Value)
                __instance.typeLimit = ValuableVolume.Type.VeryTall;
            if (!rules.UseOriginalCargoValueLimit.Value)
                __instance.valueLimit = float.MaxValue;
        }

        private static void Finalizer(ItemValuableBox __instance, (float Value, ValuableVolume.Type Size)? __state)
        {
            if (__state is { } original)
                (__instance.valueLimit, __instance.typeLimit) = original;
        }
    }

    [HarmonyPatch(typeof(ItemValuableBox), "OnObjectsFound")]
    private static class CargoIntake
    {
        private static readonly Action<ItemValuableBox, PhysGrabObject> StartAbsorb =
            AccessTools.MethodDelegate<Action<ItemValuableBox, PhysGrabObject>>(
                AccessTools.DeclaredMethod(typeof(ItemValuableBox), "StartAbsorb"));
        private static readonly Action<ItemValuableBox, ItemValuableBox.State> SetState =
            AccessTools.MethodDelegate<Action<ItemValuableBox, ItemValuableBox.State>>(
                AccessTools.DeclaredMethod(typeof(ItemValuableBox), "StateSet"));
        private static readonly System.Reflection.FieldInfo ActiveAbsorptions =
            AccessTools.Field(typeof(ItemValuableBox), "activeAbsorptions");
        private static readonly System.Reflection.FieldInfo PendingValue =
            AccessTools.Field(AccessTools.Inner(typeof(ItemValuableBox), "AbsorbingValuable"), "valueToAdd");
        private static readonly AccessTools.FieldRef<ValuableObject, float> CargoValue =
            AccessTools.FieldRefAccess<ValuableObject, float>("dollarValueCurrent");
        private static readonly AccessTools.FieldRef<RoomVolumeCheck, bool> InExtraction =
            AccessTools.FieldRefAccess<RoomVolumeCheck, bool>("inExtractionPoint");
        private static readonly AccessTools.FieldRef<ValuableObject, bool> CommittedToExtraction =
            AccessTools.FieldRefAccess<ValuableObject, bool>("committedToExtraction");

        private static void Postfix(ItemValuableBox __instance, List<PhysGrabObject> ___validObjectsInBox,
            HashSet<PhysGrabObject> ___claimedValuables, bool ___inExtractionPoint, RoomVolumeCheck ___roomVolumeCheck,
            float ___currentValue)
        {
            if (HostRules is not { } rules || ___validObjectsInBox.Count == 0
                || ___inExtractionPoint || (___roomVolumeCheck && InExtraction(___roomVolumeCheck))
                || __instance.currentState is not (ItemValuableBox.State.Idle or ItemValuableBox.State.Open
                    or ItemValuableBox.State.Absorbing or ItemValuableBox.State.Close))
                return;

            float remaining = rules.UseOriginalCargoValueLimit.Value
                ? __instance.valueLimit - ___currentValue : float.PositiveInfinity;
            if (rules.UseOriginalCargoValueLimit.Value && ActiveAbsorptions.GetValue(__instance) is System.Collections.IList pending)
                foreach (var absorption in pending)
                    remaining -= (float)PendingValue.GetValue(absorption);

            bool started = false;
            for (int index = ___validObjectsInBox.Count - 1; index >= 0; index--)
            {
                var item = ___validObjectsInBox[index];
                if (!item || item.dead || SceneItems.IsHeld(item) || !item.TryGetComponent<ValuableObject>(out var valuable)
                    || CommittedToExtraction(valuable))
                    continue;
                float value = CargoValue(valuable);
                if (value > remaining || !___claimedValuables.Add(item))
                    continue;
                remaining -= value;
                StartAbsorb(__instance, item);
                started = true;
            }
            ___validObjectsInBox.Clear();

            if (started && __instance.currentState != ItemValuableBox.State.Open)
                SetState(__instance, ItemValuableBox.State.Open);
        }

        [HarmonyPatch(typeof(ItemValuableBox), "StateOpen")]
        internal static class KeepHatchOpen
        {
            private static void Prefix(ItemValuableBox __instance, out float __state)
            {
                __state = __instance.minimumOpenDuration;
                if (HostRules != null && ActiveAbsorptions.GetValue(__instance) is System.Collections.IList { Count: > 0 })
                    __instance.minimumOpenDuration = float.PositiveInfinity;
            }

            private static void Finalizer(ItemValuableBox __instance, float __state) =>
                __instance.minimumOpenDuration = __state;
        }
    }

    [HarmonyPatch(typeof(ItemValuableBox), "UpdateAbsorptions")]
    private static class CargoCompletion
    {
        private static void Prefix(ItemValuableBox __instance, out float __state)
        {
            __state = __instance.valueLimit;
            if (HostRules != null)
                // StateOpen admits one item at a time. Honor its admission even if the rule changed mid-animation.
                __instance.valueLimit = float.MaxValue;
        }

        private static void Finalizer(ItemValuableBox __instance, float __state) =>
            __instance.valueLimit = __state;
    }

    [HarmonyPatch(typeof(ItemValuableBox), "StateFull")]
    private static class CargoFull
    {
        private static readonly System.Reflection.MethodInfo? SetState =
            AccessTools.DeclaredMethod(typeof(ItemValuableBox), "StateSet", new[] { typeof(ItemValuableBox.State) });

        private static void Postfix(ItemValuableBox __instance)
        {
            if (HostRules?.UseOriginalCargoValueLimit.Value == false)
                SetState?.Invoke(__instance, new object[] { ItemValuableBox.State.Idle });
        }
    }

    [HarmonyPatch(typeof(ChargingStation), "ChargeAreaCheck")]
    private static class Station
    {
        private static void Prefix(ref float ___chargeFloat, ref float ___batteryChargeCost,
            out (float Charge, float Cost)? __state)
        {
            __state = null;
            if (HostRules?.FreeCharging.Value != true)
                return;

            __state = (___chargeFloat, ___batteryChargeCost);
            // ChargeItems uses the reserve as its lower bound before computing the charge.
            ___chargeFloat = Mathf.Max(___chargeFloat, 0.0001f);
            ___batteryChargeCost = 0f;
        }

        private static void Postfix(ChargingStation __instance, Transform ___chargeArea) =>
            HostRules?.HealAtStation(__instance, ___chargeArea);

        private static void Finalizer(ref float ___chargeFloat, ref float ___batteryChargeCost,
            (float Charge, float Cost)? __state)
        {
            if (__state is { } original)
                (___chargeFloat, ___batteryChargeCost) = original;
        }
    }
}
