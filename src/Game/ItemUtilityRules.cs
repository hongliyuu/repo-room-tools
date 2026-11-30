using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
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
    private static readonly int LandingLayers = LayerMask.GetMask("Default", "Triggers");
    private readonly RaycastHit[] landingHits = new RaycastHit[24];
    private readonly ConditionalWeakTable<Rigidbody, HoverState> hoverStates = new();
    private ChargingStation? healingStation;
    private double nextHealingAt;

    internal static ItemUtilityRules? Instance { private get; set; }
    internal ConfigEntry<bool> Tools { get; }
    internal ConfigEntry<bool> Weapons { get; }
    internal ConfigEntry<bool> Drones { get; }
    internal ConfigEntry<bool> Vehicles { get; }
    internal ConfigEntry<bool> HoverCarts { get; }
    internal ConfigEntry<bool> HoverVehicles { get; }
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
        harmony.PatchAll(typeof(CartHover));
        harmony.PatchAll(typeof(VehicleHover));
        harmony.PatchAll(typeof(HoverGroundCheck));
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
    }

    private void UpdateHoverState(PhysGrabObject obj, Rigidbody body, bool enabled)
    {
        if (!body)
            return;
        if (!enabled || !obj || body.isKinematic || obj.colliders == null)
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
        if (shape is not { } footprint || HasLanding(footprint))
        {
            hoverStates.Remove(body);
            return;
        }

        hoverStates.GetValue(body, static activeBody => new HoverState { Height = activeBody.position.y });
    }

    private bool HasLanding(Bounds footprint)
    {
        var center = new Vector3(footprint.center.x, footprint.min.y + LandingProbeLift, footprint.center.z);
        var side = Vector3.right * (footprint.extents.x * 0.6f);
        var end = Vector3.forward * (footprint.extents.z * 0.6f);
        return HasLandingBelow(center)
            || HasLandingBelow(center + side) || HasLandingBelow(center - side)
            || HasLandingBelow(center + end) || HasLandingBelow(center - end);
    }

    private bool HasLandingBelow(Vector3 origin)
    {
        const float distance = LandingProbeDepth + LandingProbeLift;
        var hits = landingHits;
        int count = Physics.RaycastNonAlloc(origin, Vector3.down, hits, distance, LandingLayers, QueryTriggerInteraction.Collide);
        if (count == hits.Length)
        {
            hits = Physics.RaycastAll(origin, Vector3.down, distance, LandingLayers, QueryTriggerInteraction.Collide);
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
                if (collider.GetComponentInParent<HurtCollider>() is { deathPit: true } pit && pit.isActiveAndEnabled)
                    pitDistance = Mathf.Min(pitDistance, hit.distance);
            }
            else if (!hit.rigidbody && hit.normal.y >= 0.6f)
            {
                floorDistance = Mathf.Min(floorDistance, hit.distance);
            }
        }
        // A pit trigger can sit above solid geometry at the bottom of the shaft.
        return floorDistance < pitDistance;
    }

    private void ApplyHover(Rigidbody body)
    {
        if (!body || body.isKinematic || !hoverStates.TryGetValue(body, out var state))
            return;

        var position = body.position;
        if (position.y < state.Height)
            body.position = new Vector3(position.x, state.Height, position.z);

        // Cancel this physics step's gravity while leaving horizontal motion and collisions intact.
        var velocity = body.linearVelocity;
        float gravityStep = body.useGravity ? -Physics.gravity.y * Time.fixedDeltaTime : 0f;
        body.linearVelocity = new Vector3(velocity.x, gravityStep, velocity.z);
    }

    [HarmonyPatch(typeof(ItemBattery), "BatteryStateUpdate")]
    private static class Battery
    {
        private static void Prefix(ItemBattery __instance, ItemAttributes ___itemAttributes)
        {
            var rules = HostRules;
            if (rules == null || !__instance.batteryActive || !___itemAttributes || !___itemAttributes.item)
                return;

            bool unlimited = ___itemAttributes.item.itemType switch
            {
                SemiFunc.itemType.drone => rules.Drones.Value,
                SemiFunc.itemType.gun or SemiFunc.itemType.melee or SemiFunc.itemType.launcher => rules.Weapons.Value,
                SemiFunc.itemType.vehicle or SemiFunc.itemType.pocket_cart => rules.Vehicles.Value,
                SemiFunc.itemType.tool or SemiFunc.itemType.tracker => rules.Tools.Value,
                _ => false
            };
            if (unlimited)
                __instance.batteryLife = 100f;
        }
    }

    [HarmonyPatch(typeof(PhysGrabCart), "FixedUpdate")]
    private static class CartHover
    {
        private static void Postfix(PhysGrabObject ___physGrabObject, Rigidbody ___rb)
        {
            if (HostRules is { } rules)
            {
                rules.UpdateHoverState(___physGrabObject, ___rb, rules.HoverCarts.Value);
                rules.ApplyHover(___rb);
            }
        }
    }

    [HarmonyPatch(typeof(ItemVehicle), "FixedUpdate")]
    private static class VehicleHover
    {
        private static void Prefix(ItemVehicle __instance, PhysGrabObject ___physGrabObject, bool ___isFullyDestroyed)
        {
            if (HostRules is { } rules)
                rules.UpdateHoverState(___physGrabObject, __instance.rb, !___isFullyDestroyed && rules.HoverVehicles.Value);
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
        private static void Postfix(ItemVehicle __instance, ref bool ___isFrontGrounded, ref bool ___isBackGrounded)
        {
            var rules = HostRules;
            if (rules?.HoverVehicles.Value == true && __instance.rb
                && rules.hoverStates.TryGetValue(__instance.rb, out _))
                ___isFrontGrounded = ___isBackGrounded = true;
        }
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
