using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using RoomTools.Game;
using UnityEngine;

namespace RoomTools.Features.Items;

internal sealed class SceneItemProtection
{
    private readonly ConditionalWeakTable<GameObject, object> individuallyProtected = new();

    private static SceneItemProtection? instance;

    internal ConfigEntry<bool> Valuables { get; }
    internal ConfigEntry<bool> Orbs { get; }
    internal ConfigEntry<bool> CosmeticBoxes { get; }

    internal SceneItemProtection(ConfigFile config)
    {
        Valuables = config.Bind("Items", "ProtectValuables", false, "Prevent damage to regular valuables.");
        Orbs = config.Bind("Items", "ProtectEnemyOrbs", false, "Prevent damage to enemy orbs.");
        CosmeticBoxes = config.Bind("Items", "ProtectCosmeticBoxes", false, "Prevent damage to cosmetic boxes.");
    }

    private bool Available => instance == this;
    internal string? ConfigurationBlockReason => !Available ? "sceneItemProtectionUnavailable"
        : RoomControls.CurrentRoom != null && RoomControls.HostRoom == null ? "midRunHostOnly" : null;

    internal bool IsIndividuallyProtected(PhysGrabObject? obj) =>
        obj != null && individuallyProtected.TryGetValue(obj.gameObject, out _);

    internal string? IndividualProtectionBlockReason(PhysGrabObject obj)
    {
        if (!Available)
            return "sceneItemProtectionUnavailable";
        if (!SceneItems.CanMoveItems)
            return "sceneItemMoveUnavailable";
        if (!obj || obj.dead || !obj.isActiveAndEnabled)
            return "sceneItemGone";
        return SceneItems.Classify(obj, out _) is SceneItems.Kind.Valuable or SceneItems.Kind.Orb or SceneItems.Kind.CosmeticBox
            ? null : "sceneItemProtectionUnavailable";
    }

    // 单件保护只作用于当前场景实例。分类保护由独立的配置项决定。
    internal string? SetIndividualProtection(PhysGrabObject obj, bool enabled)
    {
        if (IndividualProtectionBlockReason(obj) is { } reason)
            return reason;
        if (enabled)
            individuallyProtected.GetOrCreateValue(obj.gameObject);
        else
            individuallyProtected.Remove(obj.gameObject);
        return null;
    }

    // 两处损坏路径均成功安装后才开放物品保护开关。
    internal void Install(Harmony harmony)
    {
        harmony.PatchAll(typeof(ValuableDamage));
        harmony.PatchAll(typeof(BoxDamage));
        instance = this;
    }

    internal void Uninstall()
    {
        if (instance == this)
            instance = null;
    }

    private static bool Protects(Component target)
    {
        var rules = instance;
        if (!GameManager.instance || !SemiFunc.IsMasterClientOrSingleplayer())
            return false;
        if (SceneItems.IsProtectedAfterMove(target.gameObject))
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

    // 装饰箱还会通过独立的碰撞扣血流程受损。
    [HarmonyPatch(typeof(NotValuableObject), nameof(NotValuableObject.Impact))]
    private static class BoxDamage
    {
        private static bool Prefix(NotValuableObject __instance) => !Protects(__instance);
    }
}
