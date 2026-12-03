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

    private static readonly int TerrainLayer = LayerMask.NameToLayer("Default");
    private readonly RaycastHit[] landingHits = new RaycastHit[24];
    private readonly Collider[] landingOverlaps = new Collider[24];
    private readonly ConditionalWeakTable<Rigidbody, HoverState> hoverStates = new();
    private readonly HashSet<Rigidbody> lockedBodies = new();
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
    internal bool CanConfigure => Available && (RoomControls.CurrentRoom == null || RoomControls.HostRoom != null
        || RoomAdmins.CanAdminRequest);
    internal bool CanLift => DrivingLift.Value && SceneItems.CanMoveItems;
    private static VehicleRules? HostRules => Instance != null && GameManager.instance
        && SemiFunc.IsMasterClientOrSingleplayer() ? Instance : null;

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
    }

    internal void Uninstall()
    {
        Reset();
        LiftInput.Dispose();
        Instance = null;
    }

    private sealed class HoverState
    {
        internal float? FloorHeight;
        internal float? BottomOffset;
        internal float HoldHeight;
        internal float Pitch;
        internal Vector3? TargetUp;
        internal bool OverGap;
        internal bool Controlled;
        internal bool ManualLift;
        internal float TakeoffGround;
        internal float VerticalSpeed;
    }

    private enum Landing { Gap, Ground, Pit }

    // 地面探测和停靠高度都以实际参与刚体碰撞的车身为准。
    private static Bounds? GetFootprint(PhysGrabObject obj, Rigidbody body)
    {
        if (!obj || obj.dead || body.isKinematic || obj.colliders == null)
            return null;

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
        return shape;
    }

    // 自动悬浮和手动升降各自生成目标速度，驾驶席只决定输入和常规驾驶离地间距。
    private void UpdateVehicleHover(ItemVehicle vehicle, PhysGrabObject obj, Rigidbody body, float throttle)
    {
        bool enabled = HoverVehicles.Value;
        bool canLift = CanLift;
        if ((!enabled && !canLift) || GetFootprint(obj, body) is not { } footprint)
        {
            ReleaseBody(body);
            return;
        }

        var driver = VehicleLiftInput.Driver(vehicle);
        bool driving = driver is not null;
        int direction = canLift && driver is not null ? LiftInput.DirectionFor(vehicle, driver) : 0;
        var grabOffset = driving ? Vector3.zero : GetGrabOffset(obj);
        var request = driving ? vehicle.transform.forward * throttle : grabOffset;
        var state = hoverStates.GetValue(body, static _ => new HoverState());
        if (!canLift || (!driving && !(enabled && obj.grabbed)))
            state.ManualLift = false;
        if (!state.ManualLift && (direction > 0 || (direction < 0 && state.OverGap)))
        {
            state.ManualLift = true;
            state.TakeoffGround = state.FloorHeight ?? footprint.min.y;
            state.VerticalSpeed = 0f;
        }

        if (state.ManualLift)
        {
            float target = driving ? Mathf.Clamp(direction * LiftSpeed, -LandingSpeed, LiftSpeed)
                : Mathf.Clamp(grabOffset.y * HeightGain, -LandingSpeed, LiftSpeed);
            if (UpdateManualLift(body, footprint, state, target))
            {
                UpdateGapLock(body, state);
                return;
            }
        }

        if (!enabled)
        {
            ReleaseBody(body);
            return;
        }

        FollowTerrain(body, footprint, vehicle, state, request, grabOffset.y, driving, obj.grabbed);
        UpdateGapLock(body, state);
    }

    // 持续跟随脚下地面，只有识别到连续踏面才预抬。较大落差保留入坑时的车身高度。
    private void FollowTerrain(Rigidbody body, Bounds footprint, ItemVehicle vehicle, HoverState state,
        Vector3 request, float grabHeight, bool driving, bool grabbed)
    {
        var motion = Vector3.ProjectOnPlane(body.linearVelocity, Vector3.up);
        var travel = motion * Time.fixedDeltaTime;
        var axis = Vector3.ProjectOnPlane(vehicle.transform.forward, Vector3.up).normalized;
        var direction = motion.sqrMagnitude > 0.16f ? motion.normalized
            : Vector3.ProjectOnPlane(request, Vector3.up).normalized;
        // 未驾驶时抓住载具往上拖，抓取力主要是垂直的，没有水平方向可用来找台阶。
        // 这种情况下用车头方向兜底，否则永远进不了台阶预探和抬升分支。
        if (direction.sqrMagnitude <= 0.01f && grabbed && !driving)
            direction = axis;
        bool goingSomewhere = direction.sqrMagnitude > 0.5f;
        float reference = state.FloorHeight ?? footprint.min.y;
        float minimumFloor = reference - FloorDropTolerance;
        bool hasFloor = TryGetGround(footprint, Vector3.zero, float.NegativeInfinity, out float floor);
        bool nearby = hasFloor && floor >= minimumFloor;
        bool canSettle = hasFloor && !driving && !nearby && IsRoomFloor(footprint, floor);
        float step = Time.fixedDeltaTime;

        // 先记录是否会失去支撑，后续的台阶预抬和姿态都使用同一份地面基准。
        bool overGap = !nearby && !canSettle;
        float rimHeight = reference;
        if (!overGap && goingSomewhere && (driving || grabbed))
        {
            var leading = footprint.center + travel;
            var nose = Vector3.Dot(direction, axis) < 0f ? vehicle.wheelBack : vehicle.wheelFront;
            if (nose)
                leading = nose.position + travel;
            leading.y = Mathf.Max(leading.y, footprint.min.y) + LandingProbeLift;
            overGap = !TryProbeGround(leading, float.NegativeInfinity, out float leadingFloor, allowLowerRoom: false)
                || (!canSettle && leadingFloor < minimumFloor && !HasContinuousDescent(footprint.center, leading, floor));
        }
        else if (overGap && goingSomewhere)
        {
            var leading = Vector3.Dot(direction, axis) < 0f ? vehicle.wheelBack : vehicle.wheelFront;
            if (leading)
            {
                var rim = leading.position + direction * StairSampleDistance;
                rim.y = reference + MaximumRiser + LandingProbeLift;
                if (TryProbeGround(rim, reference, out float top, allowLowerRoom: false) && top <= reference + MaximumRiser)
                    rimHeight = top;
            }
        }

        if (overGap && !state.OverGap)
            state.HoldHeight = body.position.y;
        state.FloorHeight = overGap ? reference : floor;
        state.OverGap = overGap;

        float offset = body.position.y - footprint.min.y;
        state.BottomOffset ??= offset;
        if (Vector3.Dot(body.rotation * Vector3.up, Vector3.up) > 0.999f)
            state.BottomOffset = offset;

        float travelPitch = 0f;
        float riseAhead = 0f;
        if (goingSomewhere && (driving || grabbed))
            (riseAhead, travelPitch) = PreviewClimb(footprint, direction, overGap ? reference : floor);
        float desiredPitch = travelPitch * Vector3.Dot(direction, axis);
        state.Pitch = Mathf.MoveTowards(state.Pitch, desiredPitch, ClimbPitchSpeed * step);
        var up = Quaternion.AngleAxis(-state.Pitch, Vector3.Cross(Vector3.up, axis)) * Vector3.up;

        float clearance = driving ? RideClearance : ParkClearance;
        float height = (overGap ? rimHeight : floor) + riseAhead + (state.BottomOffset.Value + clearance) / up.y;
        if (overGap)
            height = riseAhead > 0f || rimHeight > reference ? Mathf.Max(state.HoldHeight, height) : state.HoldHeight;
        var error = height - body.position.y;
        if (!overGap && !driving && riseAhead <= 0f && (grabbed || error >= -GroundContactDistance))
        {
            // 安全地面上交回原版抓取和停靠。移动输入仍可在遇到下一级台阶时抬升。
            state.Controlled = false;
            state.TargetUp = null;
            state.VerticalSpeed = 0f;
            return;
        }

        state.Controlled = true;
        state.TargetUp = up;
        float target = Mathf.Clamp(error * HeightGain, -TerrainSpeed, TerrainSpeed);
        if (overGap)
        {
            float grab = Mathf.Clamp((grabHeight - GrabLiftDeadZone) * HeightGain, 0f, LiftSpeed);
            target = Mathf.Max(grab, target);
            if (state.VerticalSpeed > 0f || grab > 0f)
                state.HoldHeight = Mathf.Max(state.HoldHeight, body.position.y);
        }
        state.VerticalSpeed = Mathf.MoveTowards(state.VerticalSpeed, target, TerrainAcceleration * step);
        if (overGap && target == 0f)
            state.VerticalSpeed = 0f;
        else if (overGap)
            state.VerticalSpeed = Mathf.Max(0f, state.VerticalSpeed);
    }

    // 前轮和车底跨着多级台阶时，总落差可能超过防坠阈值，逐段检查是否有连续踏面。
    private bool HasContinuousDescent(Vector3 center, Vector3 leading, float floor)
    {
        var travel = Vector3.ProjectOnPlane(leading - center, Vector3.up);
        int samples = Mathf.Max(1, Mathf.CeilToInt(travel.magnitude / StairSampleDistance));
        float previous = floor;
        for (int index = 1; index <= samples; index++)
        {
            var point = center + travel * (index / (float)samples);
            point.y = previous + LandingProbeLift;
            var surface = ProbeLanding(point, LandingProbeLift + MaximumRiser, previous - MaximumRiser);
            if (surface.Surface != Landing.Ground)
                return false;
            previous = surface.Height;
        }
        return true;
    }

    // 从车身到行驶方向连续取样。相邻踏面高度必须连贯，墙壁和过深的落差会终止预抬。
    private (float Rise, float Pitch) PreviewClimb(Bounds footprint, Vector3 direction, float floor)
    {
        float nose = Mathf.Abs(direction.x) * footprint.extents.x + Mathf.Abs(direction.z) * footprint.extents.z;
        float previous = floor;
        float nearRise = 0f;
        float distanceToTop = 0f;
        int rises = 0;
        for (int index = 1; index <= StairSampleCount; index++)
        {
            float distance = index * StairSampleDistance;
            var sample = footprint.center + direction * distance;
            sample.y = previous + MaximumRiser + 0.035f;
            var surface = ProbeLanding(sample, MaximumRiser + 0.14f, previous - 0.09f);
            float delta = surface.Height - previous;
            if (surface.Surface != Landing.Ground || delta > MaximumRiser || surface.Height - floor > MaximumClimbPreview)
                break;

            if (delta >= MinimumRiser)
            {
                rises++;
                distanceToTop = distance;
            }
            previous = Mathf.Max(previous, surface.Height);
            if (distance <= nose + StairSampleDistance * 2f)
                nearRise = previous - floor;
        }

        if (rises < 2 || nearRise < MinimumRiser)
            return default;
        float grade = Mathf.Atan2(previous - floor, distanceToTop) * Mathf.Rad2Deg;
        return (nearRise * 0.65f, Mathf.Min(grade, MaximumClimbPitch));
    }

    // 手动下降允许到达更低的安全地面。松键时立即保高，遇到坑沿或死亡坑就停止下降。
    private bool UpdateManualLift(Rigidbody body, Bounds footprint, HoverState state, float target)
    {
        state.Controlled = true;
        state.TargetUp = Vector3.up;
        float step = Time.fixedDeltaTime;
        state.VerticalSpeed = target == 0f ? 0f : Mathf.MoveTowards(state.VerticalSpeed, target, LiftAcceleration * step);
        var travel = Vector3.ProjectOnPlane(body.linearVelocity, Vector3.up) * step;
        float minimum = state.TakeoffGround - DeepGroundCheckDrop;
        state.OverGap = !TryGetGround(footprint, Vector3.zero, minimum, out var floor, allowLowerRoom: true)
            || (travel.sqrMagnitude > 0.0001f && !TryGetGround(footprint, travel, minimum, out _, allowLowerRoom: true));
        state.HoldHeight = body.position.y;
        if (target >= 0f)
            return true;

        if (state.OverGap)
            state.VerticalSpeed = 0f;
        else if (footprint.min.y - floor <= GroundContactDistance || HasTerrainInTravel(body, Vector3.down, GroundContactDistance))
        {
            state.FloorHeight = floor;
            state.ManualLift = false;
            state.VerticalSpeed = 0f;
            return false;
        }
        return true;
    }

    private static bool IsRoomFloor(Bounds footprint, float height)
    {
        var point = new Vector3(footprint.center.x, height + 0.5f, footprint.center.z);
        return SemiFunc.GetRoomVolumeAtPosition(point, out _, out _);
    }

    // 射线起点在触发器内时会漏判，只检查车底附近，避免车身侧面擦到坑沿时误判。
    private bool TouchesPit(Bounds footprint, Vector3 center)
    {
        var hullCenter = new Vector3(center.x, footprint.min.y + LandingProbeLift * 0.5f, center.z);
        var midline = new Vector3(footprint.extents.x * 0.5f, LandingProbeLift * 0.5f, footprint.extents.z * 0.5f);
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

    // 抓取和驾驶使用同一套车底探测。落在台阶实体内的射线可从略高处重测。
    private bool TryGetGround(Bounds footprint, Vector3 offset, float minimum, out float height, bool allowLowerRoom = false)
    {
        var center = new Vector3(footprint.center.x, footprint.min.y + LandingProbeLift, footprint.center.z) + offset;
        height = 0f;
        if (TouchesPit(footprint, center))
            return false;

        return TryProbeGround(center, minimum, out height, allowLowerRoom);
    }



    private bool TryProbeGround(Vector3 origin, float minimum, out float height, bool allowLowerRoom)
    {
        var support = ProbeLanding(origin, float.PositiveInfinity, minimum, allowLowerRoom);
        if (support.Surface == Landing.Gap)
        {
            var raised = origin + Vector3.up * MaximumRiser;
            if (!Physics.Linecast(origin, raised, 1 << TerrainLayer, QueryTriggerInteraction.Ignore))
                support = ProbeLanding(raised, MaximumRiser, minimum, allowLowerRoom);
        }
        height = support.Height;
        return support.Surface == Landing.Ground;
    }

    private (Landing Surface, float Height) ProbeLanding(Vector3 origin, float distance,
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

    // 跨坑时锁住物理求解器的世界 Y 轴，其他 FixedUpdate 或碰撞也无法继续把车往下推。
    private void UpdateGapLock(Rigidbody body, HoverState state)
    {
        bool holdHeight = state.OverGap && state.VerticalSpeed == 0f;

        if (holdHeight)
        {
            if ((body.constraints & RigidbodyConstraints.FreezePositionY) == 0)
            {
                lockedBodies.Add(body);
                body.constraints |= RigidbodyConstraints.FreezePositionY;
            }
            var velocity = body.linearVelocity;
            if (velocity.y != 0f)
                body.linearVelocity = new Vector3(velocity.x, 0f, velocity.z);
        }
        else
            UnlockHeight(body);
    }

    private void UnlockHeight(Rigidbody body)
    {
        if (lockedBodies.Remove(body) && body)
            body.constraints &= ~RigidbodyConstraints.FreezePositionY;
    }

    private void ReleaseBody(Rigidbody body)
    {
        UnlockHeight(body);
        hoverStates.Remove(body);
    }

    internal static void ForgetHover(Rigidbody body)
    {
        if (body)
            Instance?.ReleaseBody(body);
    }

    // 传送、切关和卸载时撤回本插件加上的约束，保留原版的其他轴约束。
    internal void Reset()
    {
        foreach (var body in lockedBodies)
            if (body)
                body.constraints &= ~RigidbodyConstraints.FreezePositionY;
        lockedBodies.Clear();
        hoverStates.Clear();
        LiftInput.Reset();
    }

    private static Vector3 GetGrabOffset(PhysGrabObject obj)
    {
        var offset = Vector3.zero;
        if (obj.playerGrabbing is { } grabbers)
            foreach (var grabber in grabbers)
            {
                if (!grabber || !grabber.grabbed || !grabber.physGrabPoint)
                    continue;
                var pull = grabber.physGrabPointPullerPosition - grabber.physGrabPoint.position;
                if (pull.sqrMagnitude > offset.sqrMagnitude)
                    offset = pull;
            }
        return offset;
    }

    private void ApplyCartHover(Rigidbody body, PhysGrabObject cart, Transform handle, PhysGrabber? handleGrabber)
    {
        if (!HoverCarts.Value || GetFootprint(cart, body) is not { } footprint)
        {
            ReleaseBody(body);
            return;
        }

        // 原版推车转向会抑制把手的抓取力，从把手方向读取抬升意图。
        var pull = handleGrabber && handleGrabber.grabbed && handle
            ? handleGrabber.physGrabPointPullerPosition - handle.position : GetGrabOffset(cart);
        var state = hoverStates.GetValue(body, static _ => new HoverState());
        bool hasFloor = TryGetGround(footprint, Vector3.zero, float.NegativeInfinity, out float floor);
        bool leadingFloor = true;
        var motion = Vector3.ProjectOnPlane(body.linearVelocity, Vector3.up);
        if (motion.sqrMagnitude > 0.04f)
        {
            var direction = motion.normalized;
            var leading = footprint.center + direction * Mathf.Max(footprint.extents.x, footprint.extents.z) * 0.9f;
            leading.y = footprint.min.y + LandingProbeLift;
            leadingFloor = TryProbeGround(leading, float.NegativeInfinity, out _, allowLowerRoom: false);
        }

        state.OverGap = !hasFloor || !leadingFloor;
        if (!state.OverGap)
            state.FloorHeight = floor;
        state.Controlled = state.OverGap;
        // 允许向下拉低，避免跨坑抬升后只能等下一块地面。
        state.VerticalSpeed = Mathf.Clamp((pull.y - GrabLiftDeadZone) * HeightGain, -LandingSpeed, LiftSpeed);
        UpdateGapLock(body, state);
        ApplyHover(body, state);
    }

    // 用目标速度抵消原版物理步排队的垂直作用力，仍由 Unity 处理碰撞。
    private static void ApplyVerticalSpeed(Rigidbody body, float targetSpeed, float step)
    {
        float acceleration = body.GetAccumulatedForce(step).y / body.mass;
        if (body.useGravity)
            acceleration += Physics.gravity.y;
        float predictedSpeed = body.linearVelocity.y + acceleration * step;
        body.AddForce(Vector3.up * (targetSpeed - predictedSpeed), ForceMode.VelocityChange);
    }

    // 所有自动地面跟随和手动升降共用速度补偿，横向驱动力与碰撞仍由原版处理。
    private void ApplyHover(Rigidbody body, HoverState state)
    {
        if (body.isKinematic || !state.Controlled)
            return;

        float step = Time.fixedDeltaTime;
        if (state.TargetUp is { } up)
        {
            var torque = body.GetAccumulatedTorque(step);
            body.AddTorque(new Vector3(-torque.x, 0f, -torque.z), ForceMode.Force);
            var correction = Vector3.Cross(body.rotation * Vector3.up, up) * LevelingSpeed;
            body.angularVelocity = correction + Vector3.up * body.angularVelocity.y;
        }

        if ((body.constraints & RigidbodyConstraints.FreezePositionY) != 0)
            return;

        float speed = state.VerticalSpeed;
        if (speed > 0f && HasTerrainInTravel(body, Vector3.up, speed * step + 0.03f))
        {
            state.VerticalSpeed = speed = 0f;
            if (state.OverGap)
            {
                UpdateGapLock(body, state);
                return;
            }
        }
        ApplyVerticalSpeed(body, speed, step);
    }

    private bool IsHovering(Rigidbody body) =>
        body && !body.isKinematic && hoverStates.TryGetValue(body, out var state) && state.Controlled;

    // 原版死亡坑可绕过普通碰撞，直接销毁或对车体施力。
    private bool IsProtectedVehicle(PhysGrabObject? obj) => obj && !obj.dead && obj.rb && !obj.rb.isKinematic
        && ((HoverVehicles.Value && obj.GetComponent<ItemVehicle>()) || (HoverCarts.Value && obj.GetComponent<PhysGrabCart>()));

    [HarmonyPatch(typeof(HurtCollider), "CanHit")]
    private static class PitDamage
    {
        private static bool Prefix(HurtCollider __instance, GameObject hitObject, HurtCollider.HitType hitType)
        {
            if (!__instance.deathPit || hitType != HurtCollider.HitType.PhysObject || HostRules is not { } rules || !hitObject)
                return true;
            return !rules.IsProtectedVehicle(hitObject.GetComponentInParent<PhysGrabObject>());
        }
    }

    [HarmonyPatch(typeof(DeathPitForce), "OnTriggerEnter")]
    private static class PitForce
    {
        private static bool Prefix(Collider __0) => HostRules is not { } rules || !__0
            || !rules.IsProtectedVehicle(__0.GetComponentInParent<PhysGrabObject>());
    }

    [HarmonyPatch(typeof(PhysGrabCart), "FixedUpdate")]
    private static class CartHover
    {
        private static void Postfix(PhysGrabCart __instance, PhysGrabObject ___physGrabObject, Rigidbody ___rb,
            bool ___cartBeingPulled, PhysGrabObjectGrabArea ___physGrabObjectGrabArea)
        {
            if (!___rb)
                return;
            if (HostRules is not { } rules)
            {
                Instance?.ReleaseBody(___rb);
                return;
            }
            var grabbers = ___physGrabObjectGrabArea ? ___physGrabObjectGrabArea.listOfAllGrabbers : null;
            var handleGrabber = ___cartBeingPulled && grabbers is { Count: > 0 } ? grabbers[0] : null;
            rules.ApplyCartHover(___rb, ___physGrabObject, __instance.cartGrabPoint, handleGrabber);
        }
    }

    [HarmonyPatch(typeof(ItemVehicle), "FixedUpdate")]
    private static class VehicleHover
    {
        private static void Prefix(ItemVehicle __instance, PhysGrabObject ___physGrabObject, bool ___isFullyDestroyed,
            float ___inputY)
        {
            var body = __instance.rb;
            if (!body)
                return;
            if (___isFullyDestroyed || HostRules is not { } rules)
            {
                Instance?.ReleaseBody(body);
                return;
            }
            rules.UpdateVehicleHover(__instance, ___physGrabObject, body, ___inputY);
        }

        private static void Postfix(ItemVehicle __instance)
        {
            if (HostRules is { } rules && __instance.rb && rules.hoverStates.TryGetValue(__instance.rb, out var state))
                rules.ApplyHover(__instance.rb, state);
        }
    }

    [HarmonyPatch(typeof(ItemVehicle), "PerformGroundCheck")]
    private static class HoverGroundCheck
    {
        private static void Postfix(ItemVehicle __instance, ref bool ___isFrontGrounded, ref bool ___isBackGrounded)
        {
            var rules = HostRules;
            if (rules?.IsHovering(__instance.rb) == true)
                ___isFrontGrounded = ___isBackGrounded = true;
        }
    }
}
