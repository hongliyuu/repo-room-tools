using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Photon.Pun;
using Photon.Realtime;

namespace RoomTools.Game;

internal static class TeamUpgradePatches
{
    internal static void Install(Harmony harmony)
    {
        if (!TeamUpgrades.HasRequiredFields
            || AccessTools.Method(typeof(PunManager), nameof(PunManager.TesterUpgradeCommandRPC)) is not { } endpoint
            || !endpoint.IsDefined(typeof(PunRPC), false))
            throw new InvalidOperationException("The native team upgrade API is unavailable.");
        foreach (var patch in typeof(TeamUpgradePatches).GetNestedTypes(BindingFlags.NonPublic))
            harmony.PatchAll(patch);
    }

    [HarmonyPatch(typeof(ItemUpgrade), nameof(ItemUpgrade.PlayerUpgrade))]
    private static class ShareItemUse
    {
        private static void Prefix(ItemUpgrade __instance, ItemToggle ___itemToggle, bool ___upgradeDone,
            ref (int Index, string Id, int Before, int? Health)? __state)
        {
            if (!___upgradeDone && ___itemToggle && ___itemToggle.toggleState && TeamUpgrades.Instance is { } upgrades)
                __state = upgrades.ReadPurchase(__instance, ___itemToggle);
        }

        private static void Postfix(bool ___upgradeDone, (int Index, string Id, int Before, int? Health)? __state)
        {
            if (___upgradeDone && __state is { } purchase)
                TeamUpgrades.Instance?.FinishPurchase(purchase.Index, purchase.Id, purchase.Before, purchase.Health);
        }
    }

    [HarmonyPatch(typeof(ItemToggle), nameof(ItemToggle.ToggleItem))]
    private static class BlockLocalToggle
    {
        private static bool Prefix(ItemToggle __instance, bool __0, int __1) =>
            !__0 || TeamUpgrades.Instance?.IsItemLocked(__instance, __1) != true;
    }

    [HarmonyPatch(typeof(ItemToggle), "Start")]
    private static class ItemReady
    {
        private static void Postfix(ItemToggle __instance) => TeamUpgrades.Instance?.TrackItem(__instance);
    }

    [HarmonyPatch(typeof(NetworkManager), nameof(NetworkManager.OnPlayerEnteredRoom))]
    private static class PlayerEntered
    {
        private static void Postfix(Player __0) => TeamUpgrades.Instance?.OnPlayerEntered(__0);
    }

    [HarmonyPatch(typeof(PlayerAvatar), nameof(PlayerAvatar.AddToStatsManagerForced))]
    private static class AvatarRegistered
    {
        private static void Postfix(PlayerAvatar __instance) => TeamUpgrades.Instance?.PreparePlayer(__instance);
    }

    [HarmonyPatch(typeof(PunManager), "SyncAllDictionaries", typeof(bool))]
    private static class BeforeStatsSync
    {
        private static void Prefix() => TeamUpgrades.Instance?.PrepareNativeSnapshot();
    }

    [HarmonyPatch]
    private static class RunStatsReplaced
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(StatsManager), nameof(StatsManager.LoadGame));
            yield return AccessTools.Method(typeof(StatsManager), nameof(StatsManager.ResetAllStats));
        }

        private static void Postfix() => TeamUpgrades.Instance?.ResetTeamLevels();
    }
}
