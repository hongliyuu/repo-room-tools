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
    internal const int MaximumCargoRangeMultiplier = 10;
    private const float LandingProbeDepth = 6f;
    private const float LandingProbeLift = 0.35f;
    private const float MaximumLift = 3f;
    private const float LiftSpeed = 2f;
    private const float LandingSpeed = 0.8f;
    private const float LiftAcceleration = 8f;
    private const float CartHoverReturnSpeed = 1.25f;
    private const float CartHoverHeightGain = 9f;
    private const float DeepGroundCheckDrop = 1.5f;
    private static readonly int TerrainLayer = LayerMask.NameToLayer("Default");
    private static readonly Action<ItemBattery, int, bool, bool> SyncBattery =
        AccessTools.MethodDelegate<Action<ItemBattery, int, bool, bool>>(
            AccessTools.DeclaredMethod(typeof(ItemBattery), "BatteryFullPercentChange"));
    private readonly RaycastHit[] landingHits = new RaycastHit[24];
    private readonly Collider[] landingOverlaps = new Collider[24];
    private readonly ConditionalWeakTable<Rigidbody, HoverState> hoverStates = new();
    private ItemVehicle? liftVehicle;
    private int liftDirection;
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
        harmony.PatchAll(typeof(Cargo));
        harmony.PatchAll(typeof(CargoCompletion));
        harmony.PatchAll(typeof(CargoFull));
        harmony.PatchAll(typeof(Station));
        Instance = this;
    }

    private sealed class HoverState
    {
        internal float Height;
        internal bool Suspended;
        internal bool CartLifting;
        internal float? LiftOrigin;
        internal float TakeoffGround;
        internal float VerticalSpeed;
    }

    private enum Landing { Gap, Ground, Pit }

    private ItemVehicle? LocalDrivingVehicle()
    {
        if (!Available || HostRules != this || !SceneItems.CanMoveItems)
            return null;

        var player = SemiFunc.PlayerAvatarLocal();
        var vehicle = ItemVehicle.GetVehicleForPlayer(player);
        return player && PlayerRoster.GetLife(player) == PlayerLife.Alive && vehicle
            && vehicle.isActiveAndEnabled && vehicle.rb && !vehicle.rb.isKinematic
            && vehicle.TryGetComponent<PhysGrabObject>(out var obj) && !obj.dead
            && vehicle.seats is { Length: > 0 } seats && seats[0].seatedPlayer == player ? vehicle : null;
    }

    internal void ReadLiftInput(bool canRead)
    {
        liftVehicle = null;
        liftDirection = 0;
        if (!canRead || !DrivingLift.Value)
            return;

        var input = UnityInput.Current;
        bool rise = input.GetKey(KeyCode.Space);
        bool descend = input.GetKey(KeyCode.LeftControl) || input.GetKey(KeyCode.RightControl);
        if (rise == descend)
            return;
        liftVehicle = LocalDrivingVehicle();
        liftDirection = rise ? 1 : -1;
    }

    private void UpdateHoverState(PhysGrabObject obj, Rigidbody body, bool enabled, ItemVehicle? vehicle = null)
    {
        if (!body)
            return;
        int direction = vehicle && vehicle == liftVehicle && DrivingLift.Value ? liftDirection : 0;
        bool hasManualLift = hoverStates.TryGetValue(body, out var existing) && existing.LiftOrigin.HasValue;
        if ((!enabled && !hasManualLift && direction <= 0) || !obj || body.isKinematic || obj.colliders == null)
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
        if (direction > 0 && !state.LiftOrigin.HasValue)
        {
            state.LiftOrigin = body.position.y;
            state.TakeoffGround = footprint.min.y;
        }
        if (state.LiftOrigin.HasValue)
        {
            bool pulled = direction == 0 && (obj.grabbed || obj.grabbedLocal || obj.playerGrabbing?.Count > 0)
                && !ItemVehicle.GetSeatedDriverForPhysObject(obj);
            if (UpdateDrivingLift(body, footprint, vehicle, state, direction, pulled))
            {
                state.Suspended = true;
                return;
            }
        }

        state.Suspended = enabled && IsOverGap(footprint, vehicle);
        if (!enabled)
            hoverStates.Remove(body);
        if (!state.Suspended)
        {
            state.CartLifting = false;
            state.VerticalSpeed = 0f;
            state.Height = body.position.y;
        }
    }

    private bool UpdateDrivingLift(Rigidbody body, Bounds footprint, ItemVehicle? vehicle, HoverState state,
        int direction, bool pulled)
    {
        float step = Time.fixedDeltaTime;
        float target = direction > 0 ? LiftSpeed : direction < 0 || pulled || !DrivingLift.Value ? -LandingSpeed : 0f;
        float speed = Mathf.MoveTowards(state.VerticalSpeed, target, LiftAcceleration * step);
        if (speed > 0f)
        {
            float remaining = state.LiftOrigin.GetValueOrDefault() + MaximumLift - body.position.y;
            speed = Mathf.Min(speed, Mathf.Max(0f, remaining) / step);
            if (speed > 0f && HasTerrainInTravel(body, Vector3.up, speed * step + 0.03f))
                speed = 0f;
        }
        else if (direction <= 0)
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
                || ProbeLanding(center, LandingProbeLift + 0.04f) == Landing.Ground)
            {
                state.LiftOrigin = null;
                return false;
            }
        }
        state.VerticalSpeed = speed;
        return true;
    }

    private bool HasSafeLanding(Bounds footprint, Vector3 center, ItemVehicle? vehicle, float nearbyGround)
    {
        if (ProbeLanding(center, nearbyGround: nearbyGround) != Landing.Ground)
            return false;

        if (vehicle && vehicle.wheelFront && vehicle.wheelBack)
        {
            var offset = center - new Vector3(footprint.center.x, footprint.min.y + LandingProbeLift, footprint.center.z);
            var front = ProbeLanding(vehicle.wheelFront.position + offset + Vector3.up * LandingProbeLift,
                nearbyGround: nearbyGround);
            var back = ProbeLanding(vehicle.wheelBack.position + offset + Vector3.up * LandingProbeLift,
                nearbyGround: nearbyGround);
            if (front != Landing.Ground || back != Landing.Ground)
                return false;
        }

        // Raycasts skip colliders that contain their origin.
        var hullCenter = new Vector3(center.x, footprint.center.y - 0.03f, center.z);
        var midline = new Vector3(footprint.extents.x * 0.5f, footprint.extents.y, footprint.extents.z * 0.5f);
        int count = Physics.OverlapBoxNonAlloc(hullCenter, midline, landingOverlaps,
            Quaternion.identity, Physics.AllLayers, QueryTriggerInteraction.Collide);
        if (count == landingOverlaps.Length)
            return !Physics.OverlapBox(hullCenter, midline, Quaternion.identity,
                Physics.AllLayers, QueryTriggerInteraction.Collide).Any(IsPitTrigger);
        for (int index = 0; index < count; index++)
            if (IsPitTrigger(landingOverlaps[index]))
                return false;
        return true;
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

    private bool IsOverGap(Bounds footprint, ItemVehicle? vehicle)
    {
        var center = new Vector3(footprint.center.x, footprint.min.y + LandingProbeLift, footprint.center.z);
        var middle = ProbeLanding(center);
        if (vehicle && vehicle.wheelFront && vehicle.wheelBack)
        {
            var front = ProbeLanding(vehicle.wheelFront.position + Vector3.up * LandingProbeLift);
            var back = ProbeLanding(vehicle.wheelBack.position + Vector3.up * LandingProbeLift);
            if (front == Landing.Ground && back == Landing.Ground)
                return false;
            if (middle == Landing.Pit || front == Landing.Pit || back == Landing.Pit)
                return true;
            if (front == Landing.Ground || back == Landing.Ground)
                return false;
        }
        if (middle != Landing.Gap)
            return middle == Landing.Pit;

        var side = Vector3.right * (footprint.extents.x * 0.6f);
        var end = Vector3.forward * (footprint.extents.z * 0.6f);
        return ProbeLanding(center + side) != Landing.Ground && ProbeLanding(center - side) != Landing.Ground
            && ProbeLanding(center + end) != Landing.Ground && ProbeLanding(center - end) != Landing.Ground;
    }

    private Landing ProbeLanding(Vector3 origin, float distance = LandingProbeDepth + LandingProbeLift,
        float nearbyGround = float.NegativeInfinity)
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
            return floor.y >= nearbyGround || SemiFunc.GetRoomVolumeAtPosition(floor + Vector3.up * 0.5f, out _, out _)
                ? Landing.Ground : Landing.Gap;
        }
        return float.IsPositiveInfinity(pitDistance) ? Landing.Gap : Landing.Pit;
    }

    internal static bool IsPitTrigger(Collider collider) => collider && collider.isTrigger
        && (collider.GetComponentInParent<HurtCollider>() is { deathPit: true, isActiveAndEnabled: true }
            || collider.GetComponentInParent<DeathPitForce>() is { isActiveAndEnabled: true });

    private bool IsHovering(Rigidbody body) =>
        body && !body.isKinematic && hoverStates.TryGetValue(body, out var state) && state.Suspended;

    internal static void ForgetHover(Rigidbody body) => Instance?.hoverStates.Remove(body);

    private void ApplyCartHover(Rigidbody body, PhysGrabObject cart, Transform handle, PhysGrabber? handleGrabber)
    {
        if (!cart || !body || body.isKinematic || !hoverStates.TryGetValue(body, out var state) || !state.Suspended)
            return;

        float step = Time.fixedDeltaTime;
        if (state.CartLifting)
            state.Height = Mathf.Max(state.Height, body.position.y);

        // Vanilla steering suppresses grab forces at the handle. Use the same aim target as a normal grab.
        float lift = 0f;
        if (handleGrabber && handleGrabber.grabbed && handle)
            lift = handleGrabber.physGrabPointPullerPosition.y - handle.position.y;
        else if (cart.playerGrabbing is { } grabbers)
            foreach (var grabber in grabbers)
                if (grabber && grabber.grabbed && grabber.physGrabPoint)
                    lift = Mathf.Max(lift, grabber.physGrabPointPullerPosition.y - grabber.physGrabPoint.position.y);

        const float liftDeadZone = 0.05f;
        bool lifting = lift > liftDeadZone;
        float error = state.Height - body.position.y;
        float targetSpeed = lifting
            ? Mathf.Min((lift - liftDeadZone) * CartHoverHeightGain, LiftSpeed)
            : Mathf.Clamp(error * CartHoverHeightGain, -CartHoverReturnSpeed, CartHoverReturnSpeed);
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

    private void ApplyHover(Rigidbody body)
    {
        if (!body || body.isKinematic || !hoverStates.TryGetValue(body, out var state) || !state.Suspended)
            return;

        var position = body.position;
        if (!state.LiftOrigin.HasValue && position.y < state.Height)
            body.position = new Vector3(position.x, state.Height, position.z);

        // Apply forces after the native step has queued its suspension and driving forces.
        float step = Time.fixedDeltaTime;
        var queuedForce = body.GetAccumulatedForce(step);
        bool manual = state.LiftOrigin.HasValue;
        float verticalForce = manual ? queuedForce.y : Mathf.Min(0f, queuedForce.y);
        body.AddForce(-Vector3.up * verticalForce, ForceMode.Force);
        var velocity = body.linearVelocity;
        float gravityStep = body.useGravity ? -Physics.gravity.y * step : 0f;
        float speed = manual ? state.VerticalSpeed : Mathf.Max(0f, velocity.y);
        body.linearVelocity = new Vector3(velocity.x, gravityStep + speed, velocity.z);
        // Let a stair impulse raise and tilt the front of the vehicle.
        if (!manual && (velocity.y > 0.05f || queuedForce.y > 0f))
            return;

        var queuedTorque = body.GetAccumulatedTorque(step);
        body.AddTorque(new Vector3(-queuedTorque.x, 0f, -queuedTorque.z), ForceMode.Force);
        body.angularVelocity = Vector3.up * body.angularVelocity.y;
        body.rotation = Quaternion.Euler(0f, body.rotation.eulerAngles.y, 0f);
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
        private static void Prefix(ItemVehicle __instance, PhysGrabObject ___physGrabObject, bool ___isFullyDestroyed)
        {
            if (HostRules is { } rules)
            {
                if (___isFullyDestroyed)
                {
                    if (__instance.rb)
                        rules.hoverStates.Remove(__instance.rb);
                    return;
                }

                rules.UpdateHoverState(___physGrabObject, __instance.rb, rules.HoverVehicles.Value, __instance);
            }
        }

        private static void Postfix(ItemVehicle __instance, bool ___isFullyDestroyed)
        {
            if (!___isFullyDestroyed)
                HostRules?.ApplyHover(__instance.rb);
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
            return instructions;
        }

        private static Collider[] Scan(Vector3 center, Vector3 extents, Quaternion rotation, int mask,
            PhysGrabObjectComponentInsideBoxChecker checker)
        {
            int multiplier = HostRules?.CargoRangeMultiplier.Value ?? 1;
            if (multiplier > 1 && checker.GetComponentInParent<ItemValuableBox>() is { } cargo && cargo.boxChecker == checker)
            {
                extents.x *= multiplier;
                extents.z *= multiplier;
            }
            return Physics.OverlapBox(center, extents, rotation, mask);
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
