using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace RoomTools.Game;

internal sealed class SceneItemProtection
{
    private sealed class MoveProtection
    {
        internal float Until;
    }

    private static readonly ConditionalWeakTable<GameObject, MoveProtection> MovedItems = new();
    private readonly ConditionalWeakTable<GameObject, object> individuallyProtected = new();
    private static readonly System.Reflection.FieldInfo? NativeProtectionTime =
        AccessTools.Field(typeof(PhysGrabObject), "timerAlterIndestructible");

    internal static SceneItemProtection? Instance { private get; set; }

    internal ConfigEntry<bool> Valuables { get; }
    internal ConfigEntry<bool> Orbs { get; }
    internal ConfigEntry<bool> CosmeticBoxes { get; }

    internal SceneItemProtection(ConfigFile config)
    {
        Valuables = config.Bind("Items", "ProtectValuables", false, "Prevent damage to regular valuables.");
        Orbs = config.Bind("Items", "ProtectEnemyOrbs", false, "Prevent damage to enemy orbs.");
        CosmeticBoxes = config.Bind("Items", "ProtectCosmeticBoxes", false, "Prevent damage to cosmetic boxes.");
    }

    internal bool Available => Instance == this;
    internal bool CanConfigure => Available && (RoomControls.CurrentRoom == null || RoomControls.HostRoom != null);

    internal bool IsIndividuallyProtected(PhysGrabObject? obj) =>
        obj != null && individuallyProtected.TryGetValue(obj.gameObject, out _);

    internal bool CanSetIndividualProtection(PhysGrabObject? obj) =>
        Available && SceneItems.CanMoveItems && obj != null && obj.isActiveAndEnabled
        && SceneItems.Classify(obj, out _) is SceneItems.Kind.Valuable or SceneItems.Kind.Orb or SceneItems.Kind.CosmeticBox;

    internal bool SetIndividualProtection(PhysGrabObject obj, bool enabled)
    {
        if (!CanSetIndividualProtection(obj))
            return false;
        if (enabled)
            individuallyProtected.GetOrCreateValue(obj.gameObject);
        else
            individuallyProtected.Remove(obj.gameObject);
        return true;
    }

    internal static void ProtectAfterMove(PhysGrabObject obj)
    {
        if (NativeProtectionTime?.GetValue(obj) is float current && current < 1f)
            obj.OverrideIndestructible(1f);
        MovedItems.GetOrCreateValue(obj.gameObject).Until = Time.time + 1f;
    }

    internal void Install(Harmony harmony)
    {
        harmony.PatchAll(typeof(ValuableDamage));
        harmony.PatchAll(typeof(BoxDamage));
        Instance = this;
    }

    private static bool Protects(Component target)
    {
        var rules = Instance;
        if (!GameManager.instance || !SemiFunc.IsMasterClientOrSingleplayer())
            return false;
        if (MovedItems.TryGetValue(target.gameObject, out var moved) && Time.time < moved.Until)
            return true;
        if (rules == null)
            return false;
        if (rules.individuallyProtected.TryGetValue(target.gameObject, out _))
            return true;
        if (!(rules.Valuables.Value || rules.Orbs.Value || rules.CosmeticBoxes.Value))
            return false;

        return SceneItems.Classify(target, out _) switch
        {
            SceneItems.Kind.Valuable => rules.Valuables.Value,
            SceneItems.Kind.Orb => rules.Orbs.Value,
            SceneItems.Kind.CosmeticBox => rules.CosmeticBoxes.Value,
            _ => false
        };
    }

    [HarmonyPatch(typeof(PhysGrabObjectImpactDetector), "Break",
        new[] { typeof(float), typeof(Vector3), typeof(int), typeof(bool) })]
    private static class ValuableDamage
    {
        private static bool Prefix(PhysGrabObjectImpactDetector __instance) => !Protects(__instance);
    }

    // Cosmetic boxes use object health in addition to the valuable damage path.
    [HarmonyPatch(typeof(NotValuableObject), nameof(NotValuableObject.Impact))]
    private static class BoxDamage
    {
        private static bool Prefix(NotValuableObject __instance) => !Protects(__instance);
    }
}
