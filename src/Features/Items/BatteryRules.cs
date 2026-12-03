using System.Collections.Generic;
using System.Reflection.Emit;
using BepInEx.Configuration;
using HarmonyLib;
using RoomTools.Game;

namespace RoomTools.Features.Items;

internal sealed class BatteryRules
{
    private static BatteryRules? instance;
    internal ConfigEntry<bool> Tools { get; }
    internal ConfigEntry<bool> Weapons { get; }
    internal ConfigEntry<bool> Drones { get; }
    internal ConfigEntry<bool> Vehicles { get; }
    internal bool Available => instance == this;
    internal bool CanConfigure => Available && (RoomControls.CurrentRoom == null || RoomControls.HostRoom != null
        || RoomAdmins.CanAdminRequest);
    private static BatteryRules? HostRules => GameManager.instance && SemiFunc.IsMasterClientOrSingleplayer() ? instance : null;

    internal BatteryRules(ConfigFile config)
    {
        Tools = config.Bind("Items", "UnlimitedToolBattery", false, "Keep tool batteries charged.");
        Weapons = config.Bind("Items", "UnlimitedWeaponBattery", false, "Keep weapon batteries charged.");
        Drones = config.Bind("Items", "UnlimitedDroneBattery", false, "Keep drone batteries charged.");
        Vehicles = config.Bind("Vehicles", "UnlimitedBattery", false, "Keep vehicle batteries charged.");
    }

    // 装备和载具复用原版电池更新。鸭子和左轮保留各自的特殊耗电补丁。
    internal void Install(Harmony harmony)
    {
        harmony.PatchAll(typeof(Battery));
        harmony.PatchAll(typeof(BatteryDrain));
        harmony.PatchAll(typeof(RevolverBattery));
        harmony.PatchAll(typeof(DuckBattery));
        harmony.PatchAll(typeof(VehicleBattery));
        instance = this;
    }

    internal void Uninstall() => instance = null;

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
                SceneItems.RefillBattery(__instance);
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
                SceneItems.RefillBattery(___itemBattery);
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
                SceneItems.RefillBattery(___itemBattery);
        }
    }
}
