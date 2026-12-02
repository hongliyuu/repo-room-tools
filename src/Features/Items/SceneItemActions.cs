using HarmonyLib;
using Photon.Pun;
using RoomTools.Game;
using UnityEngine;

namespace RoomTools.Features.Items;

internal static class SceneItemActions
{
    private static readonly System.Reflection.FieldInfo? InstanceName =
        AccessTools.Field(typeof(ItemAttributes), "instanceName");
    private static readonly System.Reflection.FieldInfo? OriginalValue =
        AccessTools.Field(typeof(ValuableObject), "dollarValueOriginal");
    private static readonly System.Reflection.FieldInfo? CurrentValue =
        AccessTools.Field(typeof(ValuableObject), "dollarValueCurrent");

    private static bool CanRestoreValue(PhysGrabObject obj) =>
        obj && obj.TryGetComponent<ValuableObject>(out var valuable)
        && OriginalValue?.GetValue(valuable) is float original && CurrentValue?.GetValue(valuable) is float current
        && current < original && obj.TryGetComponent<PhysGrabObjectImpactDetector>(out var detector) && detector.isValuable;

    internal static string? RestoreValueBlockReason(PhysGrabObject obj) => SceneItems.CanMoveItems
        ? SceneItems.MoveBlockReason(obj) ?? (CanRestoreValue(obj) ? null : "sceneItemValueFull")
        : "sceneItemMoveUnavailable";

    // 读数与按钮使用同一组条件，执行时额外用最新物理位置确认物品不在车内。
    internal static string? TryRestoreValue(PhysGrabObject obj)
    {
        if (RestoreValueBlockReason(obj) is { } reason)
            return reason;
        Physics.SyncTransforms();
        if (SceneItems.IsInPhysicalCart(obj))
            return "sceneItemInCart";
        return obj.TryGetComponent<PhysGrabObjectImpactDetector>(out var detector)
            && detector.Heal(1f, obj.transform.position) > 0f ? null : "sceneItemValueFull";
    }

    internal static string? DeleteEquipmentBlockReason(PhysGrabObject? obj)
    {
        if (!SceneItems.CanMoveItems || !StatsManager.instance || !SemiFunc.IsMasterClientOrSingleplayer())
            return "sceneItemMoveUnavailable";
        if (obj == null || obj.dead)
            return "sceneItemGone";
        if (SceneItems.MoveBlockReason(obj) is { } blocked)
            return blocked;
        if (GameManager.Multiplayer() && (!PunManager.instance
            || !obj.TryGetComponent<PhotonView>(out var view) || view.ViewID == 0))
            return "sceneItemMoveUnavailable";
        return obj.TryGetComponent<ItemAttributes>(out var attributes)
            && SceneItems.Classify(obj, out _) == SceneItems.Kind.Equipment
            && InstanceName?.GetValue(attributes) is string name && !string.IsNullOrEmpty(name)
            && StatsManager.instance.item.ContainsKey(name) ? null : "sceneEquipmentNotRegistered";
    }

    // 同时移除场上实体和装备记录，避免下一关再次生成该装备。
    internal static string? TryDeleteEquipment(PhysGrabObject obj)
    {
        if (DeleteEquipmentBlockReason(obj) is { } blocked)
            return blocked;
        Physics.SyncTransforms();
        if (SceneItems.IsInPhysicalCart(obj))
            return "sceneItemInCart";

        var attributes = obj.GetComponent<ItemAttributes>();
        string name = (string)InstanceName!.GetValue(attributes)!;
        obj.DestroyPhysGrabObject();
        StatsManager.instance.ItemRemove(name);
        if (ItemManager.instance)
            ItemManager.instance.spawnedItems.Remove(attributes);
        if (GameManager.Multiplayer())
            PunManager.instance.SyncAllDictionariesDelta();
        return null;
    }
}
