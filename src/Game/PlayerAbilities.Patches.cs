using HarmonyLib;
using UnityEngine;

namespace RoomTools.Game;

internal sealed partial class PlayerAbilities
{
    [HarmonyPatch(typeof(PlayerHealth), nameof(PlayerHealth.Hurt))]
    private static class Damage
    {
        private static bool Prefix(PlayerAvatar ___playerAvatar) => instance?.Protects(___playerAvatar) != true;
    }

    [HarmonyPatch(typeof(PlayerAvatar), nameof(PlayerAvatar.PlayerDeath))]
    private static class DirectDeath
    {
        private static bool Prefix(PlayerAvatar __instance) => instance?.Protects(__instance) != true;
    }

    [HarmonyPatch(typeof(PlayerTumble), "TumbleRequest")]
    private static class Tumble
    {
        private static bool Prefix(bool __0, bool __1, PlayerAvatar ___playerAvatar)
        {
            if (!__0 || instance is not { } rules || ___playerAvatar != PlayerAvatar.instance)
                return true;
            if (rules.flying && rules.flying.playerAvatarScript == ___playerAvatar)
                return false;
            // 玩家自己的主动翻滚保留；强制击倒/翻滚由无僵直拦截。
            return rules.NoStagger.Value != true || __1;
        }
    }

    [HarmonyPatch(typeof(PlayerTumble), nameof(PlayerTumble.TumbleSet))]
    private static class NoStaggerTumbleSet
    {
        private static bool Prefix(bool __0, PlayerTumble __instance) => !__0
            || !Immune(__instance);
    }

    [HarmonyPatch(typeof(PlayerTumble), nameof(PlayerTumble.TumbleForce))]
    private static class NoStaggerTumbleForce
    {
        private static bool Prefix(PlayerTumble __instance) => !Immune(__instance);
    }

    [HarmonyPatch(typeof(PlayerTumble), nameof(PlayerTumble.TumbleTorque))]
    private static class NoStaggerTumbleTorque
    {
        private static bool Prefix(PlayerTumble __instance) => !Immune(__instance);
    }

    [HarmonyPatch(typeof(PhysGrabObject), nameof(PhysGrabObject.GrabStarted))]
    private static class NoStaggerGrab
    {
        private static bool Prefix(PhysGrabObject __instance)
        {
            var tumble = __instance.GetComponent<PlayerTumble>();
            return !tumble || !Immune(tumble);
        }
    }

    private static bool Immune(PlayerTumble tumble) =>
        tumble && tumble.playerAvatar && instance?.IsStaggerImmune(tumble.playerAvatar) == true;

    [HarmonyPatch(typeof(PlayerHealth), nameof(PlayerHealth.HurtFreezeOverride))]
    private static class NoStaggerHurtFreeze
    {
        private static bool Prefix(PlayerHealth __instance) =>
            instance?.IsStaggerImmune(__instance.GetComponentInParent<PlayerAvatar>()) != true;
    }

    [HarmonyPatch(typeof(PlayerTumble), nameof(PlayerTumble.TumbleStunTime))]
    private static class NoStaggerTumbleStun
    {
        private static bool Prefix(PlayerTumble __instance) => !Immune(__instance);
    }

    [HarmonyPatch(typeof(PlayerTumble), nameof(PlayerTumble.TumbleOverride))]
    private static class NoStaggerTumbleOverride
    {
        private static bool Prefix(bool __0, PlayerTumble __instance) => !__0 || !Immune(__instance);
    }

    [HarmonyPatch(typeof(PlayerTumble), nameof(PlayerTumble.TumbleOverrideTime))]
    private static class NoStaggerTumbleOverrideTime
    {
        private static bool Prefix(float __0, PlayerTumble __instance) => __0 <= 0f || !Immune(__instance);
    }
}
