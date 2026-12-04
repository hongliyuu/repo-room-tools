using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using Photon.Pun;
using RoomTools.Game;
using UnityEngine;

namespace RoomTools.Features.Vehicles;

internal sealed class VehicleCargoRules
{
    internal const int MaximumCargoRangeMultiplier = 30;

    private static VehicleCargoRules? instance;
    private readonly ConditionalWeakTable<PhysGrabObjectComponentInsideBoxChecker,
        Dictionary<int, (Vector3 Center, Quaternion Rotation, float Time, int Multiplier)>> scanHistory = new();
    internal ConfigEntry<int> CargoRangeMultiplier { get; }
    internal ConfigEntry<bool> LimitSize { get; }
    internal ConfigEntry<bool> UseOriginalCargoValueLimit { get; }
    internal ConfigEntry<bool> AbsorbHeldItems { get; }
    internal ConfigEntry<bool> AbsorbCartItems { get; }

    internal VehicleCargoRules(ConfigFile config)
    {
        CargoRangeMultiplier = config.Bind("Vehicles", "CargoRangeMultiplier", 1,
            new ConfigDescription("Detection range multiplier for enclosed cargo compartments in all directions.",
                new AcceptableValueRange<int>(1, MaximumCargoRangeMultiplier)));
        LimitSize = config.Bind("Vehicles", "LimitCargoSize", true, "Use original cargo size checks.");
        UseOriginalCargoValueLimit = config.Bind("Vehicles", "UseOriginalCargoValueLimit", true, "Use the original cargo value limit.");
        AbsorbHeldItems = config.Bind("Vehicles", "AbsorbHeldItems", false,
            "Allow enclosed cargo to absorb items currently held by players.");
        AbsorbCartItems = config.Bind("Vehicles", "AbsorbCartItems", false,
            "Allow enclosed cargo to absorb items inside hand carts.");
    }

    internal bool CanConfigure => instance == this && (RoomControls.CurrentRoom == null || RoomControls.HostRoom != null
        || RoomAdmins.CanAdminRequest);

    private static VehicleCargoRules? HostRules =>
        GameManager.instance && SemiFunc.IsMasterClientOrSingleplayer() ? instance : null;

    // 货舱扫描、吸入和结算组成一组，装卸时一起生效。
    internal void Install(Harmony harmony)
    {
        harmony.PatchAll(typeof(CargoRange));
        harmony.PatchAll(typeof(CargoRange.SizeFilter));
        harmony.PatchAll(typeof(Cargo));
        harmony.PatchAll(typeof(CargoIntake));
        harmony.PatchAll(typeof(CargoIntake.KeepHatchOpen));
        harmony.PatchAll(typeof(CargoCompletion));
        harmony.PatchAll(typeof(CargoFull));
        instance = this;
        SceneItems.VehicleMoved += ForgetScan;
    }

    internal void Uninstall()
    {
        SceneItems.VehicleMoved -= ForgetScan;
        instance = null;
    }

    // 传送后从新位置开始扫描，避免把两个位置之间当成开车经过的路线。
    internal static void ForgetScan(PhysGrabObject obj)
    {
        if (instance is { } rules && obj.TryGetComponent<ItemVehicle>(out var vehicle)
            && vehicle.valuableBox && vehicle.valuableBox.boxChecker)
            rules.scanHistory.Remove(vehicle.valuableBox.boxChecker);
    }

    [HarmonyPatch(typeof(PhysGrabObjectComponentInsideBoxChecker), "Update")]
    private static class CargoRange
    {
        private const float MovingScanInterval = 0.04f;
        private const float GroundClearance = 0.55f;
        private const float MaximumSweepDistance = 3f;
        private const float MaximumSweepAge = 0.2f;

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

        // 车厢查询按帧采样。补扫最近一段位移，结果仍交给原版去重和货物筛选。
        private static Collider[] Scan(Vector3 center, Vector3 extents, Quaternion rotation, int mask,
            PhysGrabObjectComponentInsideBoxChecker checker)
        {
            if (HostRules is { } rules && CargoFor(checker) is { } cargo)
            {
                int multiplier = rules.CargoRangeMultiplier.Value;
                extents.x *= multiplier;
                extents.y *= multiplier;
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
                    return ScanTravel(rules, checker, center, extents, rotation, mask, multiplier);
                }
            }
            return Physics.OverlapBox(center, extents, rotation, mask);
        }

        private static Collider[] ScanTravel(VehicleCargoRules rules, PhysGrabObjectComponentInsideBoxChecker checker,
            Vector3 center, Vector3 extents, Quaternion rotation, int mask, int multiplier)
        {
            var overlaps = Physics.OverlapBox(center, extents, rotation, mask);
            var scans = rules.scanHistory.GetOrCreateValue(checker);
            bool hadPrevious = scans.TryGetValue(mask, out var previous);
            float now = Time.time;
            scans[mask] = (center, rotation, now, multiplier);
            var travel = center - previous.Center;
            float distance = travel.magnitude;
            if (!hadPrevious || previous.Multiplier != multiplier || now - previous.Time > MaximumSweepAge
                || distance <= 0.01f || distance > MaximumSweepDistance)
                return overlaps;

            var orientation = Quaternion.Slerp(previous.Rotation, rotation, 0.5f);
            var hits = Physics.BoxCastAll(previous.Center, extents, travel / distance, orientation, distance, mask);
            return hits.Length == 0 ? overlaps : hits.Select(hit => hit.collider).Concat(overlaps).Distinct().ToArray();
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
                bool held = item && SceneItems.IsHeld(item);
                // inCart 是碰撞后保持 0.1 秒的瞬时标记；用实际车厢包含关系避免同一物品在两次扫描间反复放行。
                bool cartBlocked = item && !held && !rules.AbsorbCartItems.Value
                    && SceneItems.IsInPhysicalCart(item);
                if (!item || item.dead
                    || (held && !rules.AbsorbHeldItems.Value)
                    || cartBlocked
                    || !item.TryGetComponent<ValuableObject>(out var valuable)
                    || CommittedToExtraction(valuable)
                    // 生成出来的模组/贵重物可能没有 PhotonView，StartAbsorb 会在多人 RPC 处空引用。
                    || (GameManager.Multiplayer()
                        && (!item.TryGetComponent<PhotonView>(out var view) || view.ViewID == 0)))
                    continue;
                float value = CargoValue(valuable);
                if (value > remaining || !___claimedValuables.Add(item))
                    continue;
                try
                {
                    StartAbsorb(__instance, item);
                }
                catch
                {
                    // 生成物品可能暂时没有 PhotonView，下一轮扫描再试，不能让它阻断其他货物。
                    ___claimedValuables.Remove(item);
                    continue;
                }
                remaining -= value;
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
}
