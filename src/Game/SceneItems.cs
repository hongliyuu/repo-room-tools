using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Photon.Pun;
using RoomTools.Features.Players;
using UnityEngine;

namespace RoomTools.Game;

internal static class SceneItems
{
    internal enum Kind { Equipment, Valuable, Orb, CosmeticBox }

    private static readonly System.Reflection.FieldInfo? EquipState =
        AccessTools.Field(typeof(ItemEquippable), "currentState");
    private static readonly System.Reflection.FieldInfo? InHaul =
        AccessTools.Field(typeof(ValuableObject), "committedToExtraction");
    private static readonly System.Reflection.FieldInfo? BoxInExtraction =
        AccessTools.Field(typeof(CosmeticWorldObject), "inExtraction");
    private static readonly System.Reflection.FieldInfo? ForSale =
        AccessTools.Field(typeof(ItemAttributes), "shopItem");
    private static readonly System.Reflection.FieldInfo? CartVolume = AccessTools.Field(typeof(PhysGrabCart), "inCart");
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

        foreach (var obj in Object.FindObjectsByType<PhysGrabObject>(FindObjectsSortMode.InstanceID))
        {
            if (Classify(obj, out var definition) is { } category)
                items.Add(new Entry(obj, category, definition));
        }
    }

    internal static Kind? Classify(Component obj, out Item? definition)
    {
        definition = null;
        if (obj.TryGetComponent<PhysGrabCart>(out _) || obj.TryGetComponent<ItemVehicle>(out _))
            return null;
        if (obj.TryGetComponent<EnemyValuable>(out _))
            return Kind.Orb;
        if (obj.TryGetComponent<CosmeticWorldObject>(out _))
            return Kind.CosmeticBox;
        if (obj.TryGetComponent<ItemAttributes>(out var attributes))
        {
            definition = attributes.item;
            return Kind.Equipment;
        }
        return obj.TryGetComponent<ValuableObject>(out _) ? Kind.Valuable : null;
    }

    internal static string? MoveBlockReason(PhysGrabObject obj, bool vehicle = false)
    {
        if (!obj || !obj.isActiveAndEnabled || !obj.rb || (!vehicle && Classify(obj, out _) == null))
            return "sceneItemGone";
        if (obj.grabbed || obj.grabbedLocal || obj.playerGrabbing?.Count > 0)
            return "sceneItemHeld";
        if (obj.TryGetComponent<ItemEquippable>(out var equip)
            && (equip.IsEquipped() || !Equals(EquipState?.GetValue(equip), ItemEquippable.ItemState.Idle)))
            return "sceneItemEquipped";
        if (IsInCart(obj))
            return "sceneItemInCart";
        if ((obj.TryGetComponent<ValuableObject>(out var valuable) && InHaul?.GetValue(valuable) is not false)
            || (obj.TryGetComponent<CosmeticWorldObject>(out var box) && BoxInExtraction?.GetValue(box) is not false))
            return "sceneItemExtracting";
        if (SemiFunc.RunIsShop() && obj.TryGetComponent<ItemAttributes>(out var item) && ForSale?.GetValue(item) is not false)
            return "sceneItemForSale";
        if (obj.rb.isKinematic)
            return "sceneItemFixed";
        return null;
    }

    internal static bool IsInCart(PhysGrabObject obj) =>
        obj && obj.TryGetComponent<PhysGrabObjectImpactDetector>(out var detector) && detector.inCart;

    internal static HashSet<PhysGrabObject> ReadCartContents()
    {
        var contents = new HashSet<PhysGrabObject>();
        foreach (var cart in Object.FindObjectsByType<PhysGrabCart>(FindObjectsSortMode.None))
            contents.UnionWith(ObjectsIn(cart));
        return contents;
    }

    private static IEnumerable<PhysGrabObject> ObjectsIn(PhysGrabCart cart)
    {
        if (CartVolume?.GetValue(cart) is not Transform volume || !volume)
            yield break;

        foreach (var collider in Physics.OverlapBox(volume.position, volume.localScale * 0.5f, volume.rotation))
        {
            var item = collider.GetComponentInParent<PhysGrabObject>();
            if (item && item.gameObject != cart.gameObject)
                yield return item;
        }
    }

    private static bool IsInPhysicalCart(PhysGrabObject obj) =>
        Object.FindObjectsByType<PhysGrabCart>(FindObjectsSortMode.None).Any(cart => ObjectsIn(cart).Contains(obj));

    internal static string? VehicleBlockReason(PhysGrabObject obj)
    {
        if (MoveBlockReason(obj, vehicle: true) is { } reason)
            return reason;
        if (obj.TryGetComponent<ItemVehicle>(out var vehicle))
        {
            if (DestroyedVehicle?.GetValue(vehicle) is not false)
                return "sceneItemFixed";
            if (ItemVehicle.GetSeatedDriverForPhysObject(obj))
                return "sceneVehicleOccupied";
            if (vehicle.valuableBox && (vehicle.valuableBox.CurrentValue > 0f
                || vehicle.valuableBox.currentState == ItemValuableBox.State.Absorbing || vehicle.valuableBox.InExtractionPoint))
                return "sceneVehicleLoaded";
        }
        else if (obj.TryGetComponent<PhysGrabCart>(out var cart))
        {
            if (CartVolume?.GetValue(cart) is not Transform volume || !volume)
                return "sceneItemFixed";
            if (ObjectsIn(cart).Any())
                return "sceneVehicleLoaded";
        }
        else
        {
            return "sceneItemGone";
        }
        return null;
    }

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

    internal static string? TryRecharge(PhysGrabObject obj)
    {
        if (!CanMoveItems)
            return "sceneItemMoveUnavailable";
        if (MoveBlockReason(obj) is { } reason)
            return reason;
        Physics.SyncTransforms();
        if (IsInPhysicalCart(obj))
            return "sceneItemInCart";
        if (!obj.TryGetComponent<ItemBattery>(out var battery) || !battery.batteryActive)
            return "sceneItemFixed";
        battery.SetBatteryLife(100);
        return null;
    }

    internal static bool CanMoveItems => CanRead && RoundControls.CanEdit &&
        (!SemiFunc.RunIsShop() || RoundControls.CanSetShopCurrency);

    internal static string? TryMoveToHost(PhysGrabObject obj, bool vehicle = false)
    {
        if (!CanMoveItems)
            return "sceneItemMoveUnavailable";
        var host = SemiFunc.PlayerAvatarLocal();
        if (!host || PlayerRoster.GetLife(host) != PlayerLife.Alive)
            return "sceneItemMoveUnavailable";
        Physics.SyncTransforms();
        if ((vehicle ? VehicleBlockReason(obj) : MoveBlockReason(obj)) is { } reason)
            return reason;
        if (!vehicle && IsInPhysicalCart(obj))
            return "sceneItemInCart";
        if (GameManager.Multiplayer() && (!obj.TryGetComponent<PhotonTransformView>(out var sync) || !sync))
            return "sceneItemMoveUnavailable";

        Bounds? shape = null;
        foreach (var collider in obj.GetComponentsInChildren<Collider>())
        {
            if (!collider.enabled || collider.isTrigger || collider.attachedRigidbody != obj.rb)
                continue;
            var bounds = shape ?? collider.bounds;
            bounds.Encapsulate(collider.bounds);
            shape = bounds;
        }
        if (shape is not { } footprint)
            return "sceneItemNoSpace";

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

            Vector3 center = floor.point + Vector3.up * (extents.y + 0.12f);
            if (!SemiFunc.GetRoomVolumeAtPosition(center, out _, out _)
                || Physics.Linecast(feet + Vector3.up, floor.point + Vector3.up, terrain, QueryTriggerInteraction.Ignore)
                || Physics.CheckBox(center, extents, Quaternion.identity, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                || !HasLandingSupport(floor.point, extents, terrain))
                continue;

            Vector3 position = center + (obj.transform.position - footprint.center);
            obj.rb.linearVelocity = Vector3.zero;
            obj.rb.angularVelocity = Vector3.zero;
            SceneItemProtection.ProtectAfterMove(obj);
            obj.Teleport(position, obj.transform.rotation);
            return null;
        }
        return "sceneItemNoSpace";
    }

    private static bool HasLandingSupport(Vector3 center, Vector3 extents, int terrain)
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
