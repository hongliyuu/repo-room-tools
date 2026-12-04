using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;

namespace RoomTools.Game;

[HarmonyPatch]
internal static class ShopStock
{
    internal const int PercentPerMultiplier = 100;
    internal const int MaximumMultiplier = 5;
    internal static ConfigEntry<int>? Percentage { private get; set; }
    internal static bool Available => Percentage != null;
    internal static bool UsesExtraFloorSpace => Multiplier > 1;

    private static int Multiplier => ToMultiplier(Percentage?.Value ?? PercentPerMultiplier);

    internal static int ToMultiplier(int percentage)
    {
        int bounded = Math.Clamp(percentage, PercentPerMultiplier, MaximumMultiplier * PercentPerMultiplier);
        return (bounded + PercentPerMultiplier / 2) / PercentPerMultiplier;
    }

    private static MethodBase TargetMethod()
    {
        var itemSpawn = typeof(PunManager).GetNestedType("ItemSpawn", BindingFlags.Public | BindingFlags.NonPublic);
        if (itemSpawn == null)
            throw new MissingMemberException(nameof(PunManager), "ItemSpawn");
        var parameters = new[] { typeof(List<>).MakeGenericType(itemSpawn) };
        return AccessTools.DeclaredMethod(typeof(ShopManager), nameof(ShopManager.ShopInitialize), parameters)
            ?? throw new MissingMethodException(nameof(ShopManager), nameof(ShopManager.ShopInitialize));
    }

    private static void Prefix(ShopManager __instance,
        out (int Equipment, int Consumables, int Upgrades, int HealthPacks)? __state)
    {
        __state = null;
        int multiplier = Multiplier;
        if (multiplier == 1 || !RunManager.instance || !RunManager.instance.levelCurrent
            || !SemiFunc.RunIsShop() || !SemiFunc.IsMasterClientOrSingleplayer())
            return;

        __state = (__instance.itemSpawnTargetAmount, __instance.itemConsumablesAmount,
            __instance.itemUpgradesAmount, __instance.itemHealthPacksAmount);
        __instance.itemSpawnTargetAmount = Scale(__instance.itemSpawnTargetAmount, multiplier);
        __instance.itemConsumablesAmount = Scale(__instance.itemConsumablesAmount, multiplier);
        __instance.itemUpgradesAmount = Scale(__instance.itemUpgradesAmount, multiplier);
        __instance.itemHealthPacksAmount = Scale(__instance.itemHealthPacksAmount, multiplier);
    }

    private static void Finalizer(ShopManager __instance,
        (int Equipment, int Consumables, int Upgrades, int HealthPacks)? __state)
    {
        if (__state is not { } original)
            return;

        (__instance.itemSpawnTargetAmount, __instance.itemConsumablesAmount,
            __instance.itemUpgradesAmount, __instance.itemHealthPacksAmount) = original;
    }

    private static int Scale(int count, int multiplier) =>
        count <= 0 ? count : (int)Math.Min(int.MaxValue, (long)count * multiplier);
}
