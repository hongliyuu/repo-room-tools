using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Photon.Pun;
using RoomTools.Features.Players;
using UnityEngine;

namespace RoomTools.Game;

internal static class SceneItems
{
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
    private static readonly System.Reflection.FieldInfo? InstanceName =
        AccessTools.Field(typeof(ItemAttributes), "instanceName");
    private static readonly System.Reflection.FieldInfo? CartVolume = AccessTools.Field(typeof(PhysGrabCart), "inCart");
    private static readonly System.Reflection.FieldInfo? TruckRoomCheck = AccessTools.Field(typeof(PhysGrabObject), "roomVolumeCheck");
    private static readonly System.Reflection.FieldInfo? InTruck = AccessTools.Field(typeof(RoomVolumeCheck), "inTruck");
    private static readonly System.Reflection.FieldInfo? OriginalValue = AccessTools.Field(typeof(ValuableObject), "dollarValueOriginal");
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

    internal static string? MoveBlockReason(PhysGrabObject obj, bool asCargo = false, bool allowHeld = false)
    {
        if (!obj || obj.dead || !obj.isActiveAndEnabled || !obj.rb || Classify(obj, out _) is not { } category)
            return "sceneItemGone";
        if (!allowHeld && IsHeld(obj))
            return "sceneItemHeld";
        if (obj.TryGetComponent<ItemEquippable>(out var equip)
            && (equip.IsEquipped() || !Equals(EquipState?.GetValue(equip), ItemEquippable.ItemState.Idle)))
            return "sceneItemEquipped";
        if (!asCargo && IsInCart(obj))
            return "sceneItemInCart";
        if ((obj.TryGetComponent<ValuableObject>(out var valuable) && InHaul?.GetValue(valuable) is not false)
            || (obj.TryGetComponent<CosmeticWorldObject>(out var box) && BoxInExtraction?.GetValue(box) is not false))
            return "sceneItemExtracting";
        if (SemiFunc.RunIsShop() && obj.TryGetComponent<ItemAttributes>(out var item) && ForSale?.GetValue(item) is not false)
            return "sceneItemForSale";
        if (obj.rb.isKinematic)
            return "sceneItemFixed";
        return category == Kind.Vehicle ? VehicleBlockReason(obj) : null;
    }

    internal static bool IsInCart(PhysGrabObject obj) =>
        obj && obj.TryGetComponent<PhysGrabObjectImpactDetector>(out var detector) && detector.inCart;

    internal static bool IsHeld(PhysGrabObject obj) =>
        obj.grabbed || obj.grabbedLocal || obj.playerGrabbing?.Count > 0;

    internal static bool IsInTruck(PhysGrabObject obj)
    {
        if (TruckRoomCheck?.GetValue(obj) is RoomVolumeCheck check && check && InTruck?.GetValue(check) is bool inTruck)
            return inTruck;
        return SemiFunc.GetRoomVolumeAtPosition(obj.centerPoint, out var room, out _) && room.Truck;
    }

    internal static HashSet<PhysGrabObject> ReadCartContents()
    {
        var contents = new HashSet<PhysGrabObject>();
        foreach (var cart in Object.FindObjectsByType<PhysGrabCart>(FindObjectsSortMode.None))
            contents.UnionWith(ObjectsIn(cart));
        return contents;
    }

    internal static IEnumerable<PhysGrabObject> ObjectsIn(PhysGrabCart cart)
    {
        if (GetCartVolume(cart) is not { } volume)
            yield break;

        foreach (var item in ObjectsInCartBox(cart, volume.position, volume.localScale * 0.5f, volume.rotation))
            yield return item;
    }

    internal static IEnumerable<PhysGrabObject> ObjectsInCartBox(PhysGrabCart cart, Vector3 center, Vector3 halfSize,
        Quaternion rotation)
    {
        foreach (var collider in Physics.OverlapBox(center, halfSize, rotation, Physics.DefaultRaycastLayers,
                     QueryTriggerInteraction.Ignore))
        {
            var item = collider.GetComponentInParent<PhysGrabObject>();
            if (item && item.gameObject != cart.gameObject)
                yield return item;
        }
    }

    internal static Transform? GetCartVolume(PhysGrabCart cart) =>
        CartVolume?.GetValue(cart) is Transform volume && volume ? volume : null;

    private static bool IsInPhysicalCart(PhysGrabObject obj) =>
        Object.FindObjectsByType<PhysGrabCart>(FindObjectsSortMode.None).Any(cart => ObjectsIn(cart).Contains(obj));

    private static string? VehicleBlockReason(PhysGrabObject obj)
    {
        if (!CanSyncMove(obj))
            return "sceneItemMoveUnavailable";
        if (obj.TryGetComponent<ItemVehicle>(out var vehicle))
        {
            if (DestroyedVehicle?.GetValue(vehicle) is not false)
                return "sceneItemFixed";
            if (vehicle.seats != null && vehicle.seats.Any(seat => seat?.seatedPlayer))
                return "sceneVehicleOccupied";
            if (vehicle.valuableBox && (vehicle.valuableBox.InExtractionPoint || vehicle.valuableBox.currentState
                is ItemValuableBox.State.Absorbing or ItemValuableBox.State.OpenToExtractReady
                    or ItemValuableBox.State.ExtractReady or ItemValuableBox.State.Extracting))
                return "sceneVehicleCargoBusy";
        }
        else if (obj.TryGetComponent<PhysGrabCart>(out var cart))
        {
            if (CartVolume?.GetValue(cart) is not Transform volume || !volume)
                return "sceneItemFixed";
            if (ObjectsIn(cart).Any(item => CartCargoBlockReason(item) != null))
                return "sceneVehicleCargoBlocked";
        }
        else
        {
            return "sceneItemGone";
        }
        return null;
    }

    private static bool CanSyncMove(PhysGrabObject obj) => !GameManager.Multiplayer()
        || (obj.TryGetComponent<PhotonView>(out var view) && view.ViewID != 0
            && obj.TryGetComponent<PhotonTransformView>(out var sync) && sync);

    private static string? CartCargoBlockReason(PhysGrabObject item) =>
        Classify(item, out _) is null or Kind.Vehicle || !CanSyncMove(item)
            ? "sceneVehicleCargoBlocked" : MoveBlockReason(item, asCargo: true);

    internal static bool CanRestoreValue(PhysGrabObject obj) =>
        obj && obj.TryGetComponent<ValuableObject>(out var valuable)
        && OriginalValue?.GetValue(valuable) is float original && CurrentValue?.GetValue(valuable) is float current
        && current < original && obj.TryGetComponent<PhysGrabObjectImpactDetector>(out var detector) && detector.isValuable;

    internal static int? ReadValue(PhysGrabObject obj) =>
        obj && obj.TryGetComponent<ValuableObject>(out var valuable) && CurrentValue?.GetValue(valuable) is float value
            ? Mathf.RoundToInt(value) : null;

    internal static string? TryRestoreValue(PhysGrabObject obj)
    {
        if (!CanMoveItems)
            return "sceneItemMoveUnavailable";
        if (MoveBlockReason(obj) is { } reason)
            return reason;
        Physics.SyncTransforms();
        if (IsInPhysicalCart(obj))
            return "sceneItemInCart";
        return CanRestoreValue(obj) && obj.TryGetComponent<PhysGrabObjectImpactDetector>(out var detector)
            && detector.Heal(1f, obj.transform.position) > 0f ? null : "sceneItemValueFull";
    }

    internal static string? RechargeBlockReason(PhysGrabObject? obj, out ItemBattery? battery)
    {
        battery = null;
        if (!CanRead || !RoundControls.CanEdit)
            return "sceneItemMoveUnavailable";
        if (obj == null || obj.dead || !obj.isActiveAndEnabled)
            return "sceneItemGone";
        if (!obj.TryGetComponent<ItemBattery>(out battery)
            || !obj.TryGetComponent<ItemAttributes>(out var attributes))
            return "sceneItemBatteryUnavailable";
        if (SemiFunc.RunIsShop() && ForSale?.GetValue(attributes) is not false)
            return "sceneItemForSale";
        if (GameManager.Multiplayer() && (!obj.TryGetComponent<PhotonView>(out var view) || view.ViewID == 0))
            return "sceneItemMoveUnavailable";
        return battery.batteryLife >= 100f ? "sceneItemRecharged" : null;
    }

    internal static string? TryRecharge(PhysGrabObject obj)
    {
        if (RechargeBlockReason(obj, out var battery) is { } reason)
            return reason;
        ItemUtilityRules.RefillBattery(battery!);
        return null;
    }

    internal static bool CanMoveItems => CanRead && RoundControls.CanEdit &&
        (!SemiFunc.RunIsShop() || RoundControls.CanSetShopCurrency);

    internal static string? DeleteEquipmentBlockReason(PhysGrabObject? obj)
    {
        if (!CanMoveItems || !StatsManager.instance || !SemiFunc.IsMasterClientOrSingleplayer())
            return "sceneItemMoveUnavailable";
        if (obj == null || obj.dead)
            return "sceneItemGone";
        if (MoveBlockReason(obj) is { } blocked)
            return blocked;
        if (GameManager.Multiplayer() && (!PunManager.instance
            || !obj.TryGetComponent<PhotonView>(out var view) || view.ViewID == 0))
            return "sceneItemMoveUnavailable";
        return obj.TryGetComponent<ItemAttributes>(out var attributes)
            && Classify(obj, out _) == Kind.Equipment
            && InstanceName?.GetValue(attributes) is string name && !string.IsNullOrEmpty(name)
            && StatsManager.instance.item.ContainsKey(name) ? null : "sceneEquipmentNotRegistered";
    }

    internal static string? TryDeleteEquipment(PhysGrabObject obj)
    {
        if (DeleteEquipmentBlockReason(obj) is { } blocked)
            return blocked;
        Physics.SyncTransforms();
        if (IsInPhysicalCart(obj))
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

    internal static string? TryMoveToHost(PhysGrabObject obj)
    {
        if (!CanMoveItems)
            return "sceneItemMoveUnavailable";
        var host = SemiFunc.PlayerAvatarLocal();
        if (!host || PlayerRoster.GetLife(host) != PlayerLife.Alive)
            return "sceneItemMoveUnavailable";
        Physics.SyncTransforms();
        if (MoveBlockReason(obj) is { } reason)
            return reason;
        if (IsInPhysicalCart(obj))
            return "sceneItemInCart";
        if (!CanSyncMove(obj))
            return "sceneItemMoveUnavailable";

        if (MoveBounds(obj) is not { } objectBounds)
            return "sceneItemNoSpace";
        bool movingVehicle = Classify(obj, out _) == Kind.Vehicle;
        var footprint = objectBounds;
        var movers = new List<PhysGrabObject> { obj };
        if (obj.TryGetComponent<PhysGrabCart>(out var cart))
        {
            foreach (var item in ObjectsIn(cart).Distinct())
            {
                if (CartCargoBlockReason(item) != null || MoveBounds(item) is not { } bounds)
                    return "sceneVehicleCargoBlocked";
                footprint.Encapsulate(bounds);
                movers.Add(item);
            }
        }

        Vector3 facing = Quaternion.Euler(0, host.transform.eulerAngles.y, 0) * Vector3.forward;
        Vector3 feet = host.transform.position;
        Vector3 extents = footprint.extents;
        int terrain = LayerMask.GetMask("Default");
        float start = 1.5f + Mathf.Max(extents.x, extents.z);
        for (int step = 0; step < 3; step++)
        {
            Vector3 candidate = feet + facing * (start + step * 0.6f);
            if (!Physics.Raycast(candidate + Vector3.up, Vector3.down, out var floor, 2f, terrain, QueryTriggerInteraction.Ignore)
                || floor.normal.y < 0.8f)
                continue;

            Vector3 offset = floor.point + Vector3.up * 0.12f
                - new Vector3(objectBounds.center.x, objectBounds.min.y, objectBounds.center.z);
            Vector3 center = footprint.center + offset;
            if (!SemiFunc.GetRoomVolumeAtPosition(floor.point + Vector3.up * 0.5f, out _, out _)
                || Physics.Linecast(feet + Vector3.up, floor.point + Vector3.up, terrain, QueryTriggerInteraction.Ignore)
                || Physics.CheckBox(center, extents, Quaternion.identity, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                || !HasLandingSupport(floor.point, objectBounds.extents, terrain)
                || (movingVehicle && Physics.OverlapBox(center, extents, Quaternion.identity,
                    Physics.AllLayers, QueryTriggerInteraction.Collide).Any(ItemUtilityRules.IsPitTrigger)))
                continue;

            // Capture every destination before moving the cart or any of its cargo.
            var destinations = movers.Select(item => (Item: item, Position: item.transform.position + offset,
                Rotation: item.transform.rotation)).ToArray();
            foreach (var (item, position, rotation) in destinations)
            {
                item.rb.linearVelocity = Vector3.zero;
                item.rb.angularVelocity = Vector3.zero;
                SceneItemProtection.ProtectAfterMove(item);
                item.Teleport(position, rotation);
            }
            ItemUtilityRules.ForgetHover(obj.rb);
            return null;
        }
        return "sceneItemNoSpace";
    }

    internal static string PrefabName(PhysGrabObject obj)
    {
        const string cloneSuffix = "(Clone)";
        string name = obj.name;
        return name.EndsWith(cloneSuffix, System.StringComparison.Ordinal)
            ? name.Substring(0, name.Length - cloneSuffix.Length).TrimEnd() : name;
    }

    internal static Bounds? MoveBounds(PhysGrabObject obj)
    {
        Bounds? shape = null;
        foreach (var collider in obj.GetComponentsInChildren<Collider>())
        {
            if (!collider.enabled || collider.isTrigger || collider.attachedRigidbody != obj.rb)
                continue;
            var bounds = shape ?? collider.bounds;
            bounds.Encapsulate(collider.bounds);
            shape = bounds;
        }
        return shape;
    }

    internal static bool HasLandingSupport(Vector3 center, Vector3 extents, int terrain)
    {
        for (int x = -1; x <= 1; x += 2)
            for (int z = -1; z <= 1; z += 2)
            {
                var corner = center + new Vector3(x * extents.x * 0.8f, 0.3f, z * extents.z * 0.8f);
                if (!Physics.Raycast(corner, Vector3.down, out var ground, 0.6f, terrain, QueryTriggerInteraction.Ignore)
                    || ground.normal.y < 0.8f)
                    return false;
            }
        return true;
    }
}
