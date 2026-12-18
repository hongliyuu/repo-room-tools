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
            // 无僵直不区分碰撞、网络或输入来源，所有进入倒地状态的请求都拦截。
            return !rules.IsStaggerImmune(___playerAvatar);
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
        private static bool Prefix(float __0, PlayerTumble __instance) => __0 <= 0f || !Immune(__instance);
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

    private static bool suppressHurtImpulse;

    // 爆炸等受击击退在原版倒地被拦下后会改走 PlayerController.ForceImpulse，无僵直期间一并拦截。
    [HarmonyPatch(typeof(HurtCollider), "PlayerHurt")]
    private static class NoStaggerHurtCollider
    {
        private static void Prefix() => suppressHurtImpulse = true;
        private static void Finalizer() => suppressHurtImpulse = false;
    }

    [HarmonyPatch(typeof(PlayerController), nameof(PlayerController.ForceImpulse))]
    private static class NoStaggerImpulse
    {
        private static bool Prefix(PlayerController __instance) => !suppressHurtImpulse
            || instance?.IsStaggerImmune(__instance.playerAvatarScript) != true;
    }
}
