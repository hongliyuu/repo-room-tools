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
    private static readonly System.Reflection.FieldInfo? CurrentCart =
        AccessTools.Field(typeof(PhysGrabObjectImpactDetector), "currentCart");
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
        if (!obj || obj.dead || !obj.isActiveAndEnabled || !obj.rb)
            return "sceneItemGone";
        var category = Classify(obj, out _);
        if (category == null && (!asCargo || !obj.TryGetComponent<PlayerDeathHead>(out _)))
            return "sceneItemGone";
        if (!allowHeld && IsHeld(obj))
            return "sceneItemHeld";
        if (obj.TryGetComponent<ItemEquippable>(out var equip)
            && (equip.IsEquipped() || !Equals(EquipState?.GetValue(equip), ItemEquippable.ItemState.Idle)))
            return "sceneItemEquipped";
        if (!asCargo && category != Kind.Vehicle && IsInCart(obj))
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
            if (GetCartVolume(cart) is not { } volume)
                return "sceneItemFixed";
            if (CargoToMove(cart, volume).Any(item => CartCargoBlockReason(item) != null))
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

    private static IEnumerable<PhysGrabObject> CargoToMove(PhysGrabCart cart, Transform volume)
    {
        var halfSize = volume.localScale * 0.5f;
        var inverseRotation = Quaternion.Inverse(volume.rotation);
        foreach (var item in ObjectsInCartBox(cart, volume.position, halfSize, volume.rotation).Distinct())
        {
            var category = Classify(item, out _);
            if (category == Kind.Vehicle || (category == null && !item.TryGetComponent<PlayerDeathHead>(out _)))
                continue;
            if (item.TryGetComponent<PhysGrabObjectImpactDetector>(out var detector)
                && CurrentCart?.GetValue(detector) is PhysGrabCart current && current)
            {
                if (current == cart)
                    yield return item;
                continue;
            }

            // An overlap alone can be a prop touching the cart from the outside.
            var center = inverseRotation * (item.centerPoint - volume.position);
            if (Mathf.Abs(center.x) <= halfSize.x && Mathf.Abs(center.y) <= halfSize.y
                && Mathf.Abs(center.z) <= halfSize.z)
                yield return item;
        }
    }

    private static string? CartCargoBlockReason(PhysGrabObject item) => !CanSyncMove(item)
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

    // 同时移除场上实体和装备记录，避免下一关再次生成该装备。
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

    // 传送前重新检查物品状态。传送带货推车时，先把车和可随车移动的货物一起纳入落点检查。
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
        bool movingVehicle = Classify(obj, out _) == Kind.Vehicle;
        if (!movingVehicle && IsInPhysicalCart(obj))
            return "sceneItemInCart";
        if (!CanSyncMove(obj))
            return "sceneItemMoveUnavailable";

        if (MoveBounds(obj) is not { } objectBounds)
            return "sceneItemNoSpace";
        var movers = new List<(PhysGrabObject Item, Bounds Bounds)> { (obj, objectBounds) };
        if (obj.TryGetComponent<PhysGrabCart>(out var cart))
        {
            if (GetCartVolume(cart) is not { } volume)
                return "sceneItemFixed";
            foreach (var item in CargoToMove(cart, volume))
            {
                if (CartCargoBlockReason(item) != null || MoveBounds(item) is not { } bounds)
                    return "sceneVehicleCargoBlocked";
                movers.Add((item, bounds));
            }
        }

        var rotation = Quaternion.Euler(0, host.transform.eulerAngles.y, 0);
        Vector3 feet = host.transform.position;
        Vector3 eye = feet + Vector3.up;
        int terrain = LayerMask.GetMask("Default");
        var movingBodies = new HashSet<Rigidbody>(movers.Select(mover => mover.Item.rb));
        SemiFunc.GetRoomVolumeAtPosition(feet + Vector3.up * 0.5f, out var hostRoom, out _);
        var raisedCandidates = new List<Vector3>();
        float start = Mathf.Min(objectBounds.extents.x, objectBounds.extents.z) + 0.85f;
        float searchRadius = Mathf.Max(start + 3.6f, 6f);
        var bottom = new Vector3(objectBounds.center.x, objectBounds.min.y, objectBounds.center.z);
        foreach (var candidate in SceneSpawning.NearbyCandidates(feet, rotation, start, searchRadius))
        {
            if (!SceneSpawning.TryLandingFloor(candidate, terrain, 0.8f, out var floor))
                continue;

            if (Physics.Linecast(eye, floor.point + Vector3.up, terrain, QueryTriggerInteraction.Ignore)
                && (!hostRoom
                    || !SemiFunc.GetRoomVolumeAtPosition(floor.point + Vector3.up * 0.5f, out var landingRoom, out _)
                    || landingRoom != hostRoom))
                continue;
            if (movingVehicle && !HasLandingSupport(floor.point, objectBounds.extents, terrain))
                continue;

            Vector3 landing = floor.point + Vector3.up * 0.12f;
            if (TryLandAt(landing - bottom))
                return null;
            if (!movingVehicle)
                raisedCandidates.Add(landing);
        }

        foreach (float lift in new[] { 0.35f, 0.7f })
        {
            foreach (var landing in raisedCandidates)
            {
                var raised = landing + Vector3.up * lift;
                if (!Physics.Linecast(landing, raised, terrain, QueryTriggerInteraction.Ignore)
                    && TryLandAt(raised - bottom, lift))
                    return null;
            }
        }
        return "sceneItemNoSpace";

        bool TryLandAt(Vector3 offset, float lift = 0f)
        {
            if (movers.Any(mover => BlockedAt(mover.Bounds, offset, lift)))
                return false;

            // Capture every destination before moving the cart or any of its cargo.
            var destinations = movers.Select(mover => (mover.Item, Position: mover.Item.transform.position + offset,
                Rotation: mover.Item.transform.rotation)).ToArray();
            foreach (var (item, position, facing) in destinations)
            {
                item.rb.linearVelocity = Vector3.zero;
                item.rb.angularVelocity = Vector3.zero;
                SceneItemProtection.ProtectAfterMove(item);
                item.Teleport(position, facing);
            }
            ItemUtilityRules.ForgetHover(obj.rb);
            return true;
        }

        bool BlockedAt(Bounds shape, Vector3 offset, float lift)
        {
            var center = shape.center + offset;
            int solidLayers = Physics.DefaultRaycastLayers;
            var drop = Vector3.up * (lift * 0.5f);
            foreach (var collider in Physics.OverlapBox(center, shape.extents, Quaternion.identity,
                Physics.AllLayers, QueryTriggerInteraction.Collide))
            {
                if (ItemUtilityRules.IsPitTrigger(collider)
                    || (!collider.isTrigger && (solidLayers & (1 << collider.gameObject.layer)) != 0
                        && !movingBodies.Contains(collider.attachedRigidbody)))
                    return true;
            }
            return lift > 0f && Physics.OverlapBox(center - drop, shape.extents + drop, Quaternion.identity,
                Physics.AllLayers, QueryTriggerInteraction.Collide).Any(ItemUtilityRules.IsPitTrigger);
        }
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
