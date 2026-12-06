using HarmonyLib;
using UnityEngine;

namespace RoomTools.Features.Vehicles;

internal sealed partial class VehicleRules
{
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
            if (HostRules is not { } rules)
                return;
            rules.ApplyAutoRight(__instance);
            if (__instance.rb && rules.hoverStates.TryGetValue(__instance.rb, out var state))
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
