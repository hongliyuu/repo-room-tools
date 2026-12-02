using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using RoomTools.Game;
using UnityEngine;

namespace RoomTools.Features.Vehicles;

internal sealed class VehicleRules
{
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
    private readonly RaycastHit[] landingHits = new RaycastHit[24];
    private readonly Collider[] landingOverlaps = new Collider[24];
    private readonly ConditionalWeakTable<Rigidbody, HoverState> hoverStates = new();
    internal VehicleLiftInput LiftInput { get; }
    private static VehicleRules? Instance { get; set; }
    internal ConfigEntry<bool> HoverCarts { get; }
    internal ConfigEntry<bool> HoverVehicles { get; }
    internal ConfigEntry<bool> DrivingLift { get; }

    internal VehicleRules(ConfigFile config)
    {
        LiftInput = new VehicleLiftInput(this);
        HoverCarts = config.Bind("Vehicles", "HoverCarts", false, "Keep hand carts hovering over gaps.");
        HoverVehicles = config.Bind("Vehicles", "HoverVehicles", false, "Keep driveable vehicles hovering over gaps.");
        DrivingLift = config.Bind("Vehicles", "DrivingLift", false, "Hold Space to rise and Ctrl to descend while driving.");
    }

    internal bool Available => Instance == this;
    internal bool CanConfigure => Available && (RoomControls.CurrentRoom == null || RoomControls.HostRoom != null);
    private static VehicleRules? HostRules => Instance != null && GameManager.instance
        && SemiFunc.IsMasterClientOrSingleplayer() ? Instance : null;

    // 安装悬浮补丁后接收驾驶输入，卸载时配对解除订阅。
    internal void Install(Harmony harmony)
    {
        harmony.PatchAll(typeof(CartHover));
        harmony.PatchAll(typeof(VehicleHover));
        harmony.PatchAll(typeof(HoverGroundCheck));
        harmony.PatchAll(typeof(HoverDownforce));
        LiftInput.Install();
        Instance = this;
    }

    internal void Uninstall()
    {
        LiftInput.Dispose();
        Instance = null;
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

    // 在原版物理步前探测地面、深坑和驾驶输入，确定是否接管车体的垂直运动。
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
                Physics.AllLayers, QueryTriggerInteraction.Collide).Any(SceneItems.IsPitTrigger);
        for (int index = 0; index < count; index++)
            if (SceneItems.IsPitTrigger(landingOverlaps[index]))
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
                if (SceneItems.IsPitTrigger(collider))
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

        // 原版转向会抑制把手的抓取力，悬浮抬升改为读取抓取目标相对于把手的高度。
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

        // 沿用推车原版的转向和旋转，只在跨空隙时接管垂直运动。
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

        // 悬浮时抵消原版悬挂的垂直作用力，碰撞仍交给 Unity 处理。
        float gravity = body.useGravity ? Physics.gravity.y * body.mass : 0f;
        body.AddForce(Vector3.down * (body.GetAccumulatedForce(step).y + gravity), ForceMode.Force);
        var velocity = body.linearVelocity;
        body.linearVelocity = new Vector3(velocity.x, state.VerticalSpeed, velocity.z);

        var queuedTorque = body.GetAccumulatedTorque(step);
        body.AddTorque(new Vector3(-queuedTorque.x, 0f, -queuedTorque.z), ForceMode.Force);
        var leveling = Vector3.Cross(body.rotation * Vector3.up, Vector3.up) * HoverLevelSpeed;
        body.angularVelocity = leveling + Vector3.up * body.angularVelocity.y;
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
}
