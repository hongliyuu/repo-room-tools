using HarmonyLib;
using Photon.Pun;
using RoomTools.Game;
using UnityEngine;

namespace RoomTools.Features.Items;

internal static class SceneItemActions
{
    private static readonly System.Reflection.FieldInfo? InstanceName =
        AccessTools.Field(typeof(ItemAttributes), "instanceName");
    private static readonly System.Reflection.FieldInfo? BlockExtraction =
        AccessTools.Field(typeof(ItemAttributes), "blockExtraction");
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

    // 已登记的装备和待售商品都有删除入口，商店条件包含结算状态检查。
    internal static string? DeleteEquipmentBlockReason(PhysGrabObject? obj)
    {
        if (!SceneItems.CanMoveItems || !StatsManager.instance
            || (!SemiFunc.IsMasterClientOrSingleplayer() && RoomAdmins.Instance?.CanRequest != true))
            return "sceneItemMoveUnavailable";
        if (obj == null || obj.dead)
            return "sceneItemGone";
        if (SceneItems.MoveBlockReason(obj, allowShopItem: true) is { } blocked)
            return blocked;
        if (GameManager.Multiplayer() && (!PunManager.instance
            || !obj.TryGetComponent<PhotonView>(out var view) || view.ViewID == 0))
            return "sceneItemMoveUnavailable";
        if (!obj.TryGetComponent<ItemAttributes>(out var attributes)
            || SceneItems.Classify(obj, out _) != SceneItems.Kind.Equipment)
            return "sceneEquipmentNotRegistered";
        if (SceneItems.IsShopItem(attributes))
            return BlockExtraction != null ? null : "sceneItemMoveUnavailable";
        return RegisteredName(attributes) != null ? null : "sceneEquipmentNotRegistered";
    }

    private static string? RegisteredName(ItemAttributes attributes) =>
        InstanceName?.GetValue(attributes) is string name && !string.IsNullOrEmpty(name)
        && StatsManager.instance.item.ContainsKey(name) ? name : null;

    // 待售商品先从原版结算清单移除。已登记的装备同时清掉跨关记录。
    internal static string? TryDeleteEquipment(PhysGrabObject obj)
    {
        if (DeleteEquipmentBlockReason(obj) is { } blocked)
            return blocked;
        Physics.SyncTransforms();
        if (SceneItems.IsInPhysicalCart(obj))
            return "sceneItemInCart";

        var attributes = obj.GetComponent<ItemAttributes>();
        string? name = RegisteredName(attributes);
        if (SceneItems.IsShopItem(attributes))
        {
            // Unity 会延迟销毁实体。阻止商品在销毁前重新加入结算清单。
            BlockExtraction!.SetValue(attributes, true);
            ShopManager.instance.ShoppingListItemRemove(attributes);
        }
        obj.DestroyPhysGrabObject();
        if (ItemManager.instance)
            ItemManager.instance.spawnedItems.Remove(attributes);
        if (name != null)
        {
            StatsManager.instance.ItemRemove(name);
            if (GameManager.Multiplayer())
                PunManager.instance.SyncAllDictionariesDelta();
        }
        return null;
    }
}
