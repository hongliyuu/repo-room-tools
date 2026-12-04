using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Photon.Pun;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RoomTools.Game;

internal static partial class SceneItems
{
    private sealed class MoveProtection
    {
        internal float Until;
    }

    private static readonly ConditionalWeakTable<GameObject, MoveProtection> MovedItems = new();
    private static readonly System.Reflection.FieldInfo? NativeProtectionTime =
        AccessTools.Field(typeof(PhysGrabObject), "timerAlterIndestructible");

    // 车辆功能在物品传送后清理自己的缓存，物品层不直接依赖车辆实现。
    internal static event Action<PhysGrabObject>? VehicleMoved;

    internal enum Kind { Equipment, Valuable, Orb, CosmeticBox, Vehicle }

    private static readonly System.Reflection.FieldInfo? EquipState =
        AccessTools.Field(typeof(ItemEquippable), "currentState");
    private static readonly System.Reflection.FieldInfo? DisabledPosition =
        AccessTools.Field(typeof(AssetManager), "physDisabledPosition");
    private static readonly System.Reflection.FieldInfo? InHaul =
        AccessTools.Field(typeof(ValuableObject), "committedToExtraction");
    private static readonly System.Reflection.FieldInfo? BoxInExtraction =
        AccessTools.Field(typeof(CosmeticWorldObject), "inExtraction");
    private static readonly System.Reflection.FieldInfo? ForSale =
        AccessTools.Field(typeof(ItemAttributes), "shopItem");
    private static readonly System.Reflection.FieldInfo? CartVolume = AccessTools.Field(typeof(PhysGrabCart), "inCart");
    private static readonly System.Reflection.FieldInfo? CurrentCart =
        AccessTools.Field(typeof(PhysGrabObjectImpactDetector), "currentCart");
    private static readonly System.Reflection.FieldInfo? TruckRoomCheck = AccessTools.Field(typeof(PhysGrabObject), "roomVolumeCheck");
    private static readonly System.Reflection.FieldInfo? InTruck = AccessTools.Field(typeof(RoomVolumeCheck), "inTruck");
    private static readonly System.Reflection.FieldInfo? CurrentValue = AccessTools.Field(typeof(ValuableObject), "dollarValueCurrent");
    private static readonly System.Reflection.FieldInfo? DestroyedVehicle = AccessTools.Field(typeof(ItemVehicle), "isFullyDestroyed");

    internal readonly struct Entry
    {
        internal Entry(PhysGrabObject obj, Kind category, Item? definition)
        {
            Object = obj;
            Category = category;
            Definition = definition;
        }

        internal PhysGrabObject Object { get; }
        internal Kind Category { get; }
        internal Item? Definition { get; }
    }

    internal static bool CanRead => RunManager.instance && RunManager.instance.levelCurrent
        && LevelGenerator.Instance && LevelGenerator.Instance.Generated
        && (SemiFunc.RunIsLevel() || SemiFunc.RunIsShop() || SemiFunc.RunIsLobby());

    internal static void ReadInto(List<Entry> items)
    {
        items.Clear();
        if (!CanRead)
            return;

        Vector3? parkedAt = AssetManager.instance && DisabledPosition?.GetValue(AssetManager.instance) is Vector3 position
            ? position : null;
        foreach (var obj in Object.FindObjectsByType<PhysGrabObject>(FindObjectsSortMode.InstanceID))
        {
            if (parkedAt is { } parked && (obj.transform.position - parked).sqrMagnitude < 1f)
                continue;
            if (obj.TryGetComponent<ItemEquippable>(out var equip) && equip.IsEquipped())
                continue;
            if (Classify(obj, out var definition) is { } category)
                items.Add(new Entry(obj, category, definition));
        }
    }

    internal static Kind? Classify(Component obj, out Item? definition)
    {
        definition = null;
        if (obj.TryGetComponent<PhysGrabCart>(out _) || obj.TryGetComponent<ItemVehicle>(out _))
        {
            if (obj.TryGetComponent<ItemAttributes>(out var vehicleAttributes))
                definition = vehicleAttributes.item;
            return Kind.Vehicle;
        }
        if (obj.TryGetComponent<EnemyValuable>(out _))
            return Kind.Orb;
        if (obj.TryGetComponent<CosmeticWorldObject>(out _))
            return ManualExtraction.IsButton(obj) ? null : Kind.CosmeticBox;
        if (obj.TryGetComponent<ItemAttributes>(out var attributes))
        {
            definition = attributes.item;
            return Kind.Equipment;
        }
        return obj.TryGetComponent<ValuableObject>(out _) ? Kind.Valuable : null;
    }

    internal static bool IsShopItem(ItemAttributes item) =>
        SemiFunc.RunIsShop() && ForSale?.GetValue(item) is true;

    internal static bool IsInTruck(PhysGrabObject obj)
    {
        if (TruckRoomCheck?.GetValue(obj) is RoomVolumeCheck check && check && InTruck?.GetValue(check) is bool inTruck)
            return inTruck;
        return SemiFunc.GetRoomVolumeAtPosition(obj.centerPoint, out var room, out _) && room.Truck;
    }
    internal static int? ReadValue(PhysGrabObject obj) =>
        obj && obj.TryGetComponent<ValuableObject>(out var valuable) && CurrentValue?.GetValue(valuable) is float value
            ? Mathf.RoundToInt(value) : null;
}
