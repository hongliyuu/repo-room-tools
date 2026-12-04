using System.Collections.Generic;
using System.Linq;
using Photon.Pun;
using RoomTools.Features.Players;
using RoomTools.Features.Vehicles;
using UnityEngine;

namespace RoomTools.Game;

internal static partial class SceneItems
{
    // 直接操作可移动待售商品。货舱等其他入口继续使用默认检查。
    internal static string? MoveBlockReason(PhysGrabObject obj, bool asCargo = false, bool allowHeld = false,
        bool allowShopItem = false)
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
        if (SemiFunc.RunIsShop() && obj.TryGetComponent<ItemAttributes>(out var item)
            && ForSale?.GetValue(item) is not false && (!allowShopItem || ForSale == null))
            return "sceneItemForSale";
        if (obj.rb.isKinematic)
            return "sceneItemFixed";
        return category == Kind.Vehicle ? VehicleBlockReason(obj) : null;
    }

    internal static bool IsInCart(PhysGrabObject obj) =>
        obj && obj.TryGetComponent<PhysGrabObjectImpactDetector>(out var detector) && detector.inCart;

    internal static bool IsHeld(PhysGrabObject obj) =>
        obj.grabbed || obj.grabbedLocal || obj.playerGrabbing?.Count > 0;

    internal static bool IsPitTrigger(Collider collider) => collider && collider.isTrigger
        && (collider.GetComponentInParent<HurtCollider>() is { deathPit: true, isActiveAndEnabled: true }
            || collider.GetComponentInParent<DeathPitForce>() is { isActiveAndEnabled: true });

    internal static bool CanMoveItems => CanRead && (RoundControls.CanEdit || RoomAdmins.Instance?.CanRequest == true) &&
        (!SemiFunc.RunIsShop() || RoundControls.CanSetShopCurrency);

    // 界面和执行入口共用基础条件。实际落点只在发起传送时搜索。
    internal static string? MoveToHostBlockReason(PhysGrabObject obj)
    {
        if (!CanMoveItems)
            return "sceneItemMoveUnavailable";
        var host = SemiFunc.PlayerAvatarLocal();
        if (!host || PlayerRoster.GetLife(host) != PlayerLife.Alive)
            return "sceneItemMoveUnavailable";
        return MoveBlockReason(obj, allowShopItem: true) ?? (CanSyncMove(obj) ? null : "sceneItemMoveUnavailable");
    }

    // 传送带货推车时，把车和可随车移动的货物一起纳入落点检查。
    internal static string? TryMoveToHost(PhysGrabObject obj)
    {
        Physics.SyncTransforms();
        if (MoveToHostBlockReason(obj) is { } reason)
            return reason;
        var host = SemiFunc.PlayerAvatarLocal();
        bool movingVehicle = Classify(obj, out _) == Kind.Vehicle;
        if (!movingVehicle && IsInPhysicalCart(obj))
            return "sceneItemInCart";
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
        foreach (var candidate in ScenePlacement.NearbyCandidates(feet, rotation, start, searchRadius))
        {
            if (!ScenePlacement.TryLandingFloor(candidate, terrain, 0.8f, out var floor))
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
                if (!item.rb.isKinematic)
                {
                    item.rb.linearVelocity = Vector3.zero;
                    item.rb.angularVelocity = Vector3.zero;
                }
                ProtectAfterMove(item);
                item.Teleport(position, facing);
            }
            if (movingVehicle)
            {
                VehicleRules.ForgetHover(obj.rb);
                VehicleCargoRules.ForgetScan(obj);
            }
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
                if (IsPitTrigger(collider)
                    || (!collider.isTrigger && (solidLayers & (1 << collider.gameObject.layer)) != 0
                        && !movingBodies.Contains(collider.attachedRigidbody)))
                    return true;
            }
            return lift > 0f && Physics.OverlapBox(center - drop, shape.extents + drop, Quaternion.identity,
                Physics.AllLayers, QueryTriggerInteraction.Collide).Any(IsPitTrigger);
        }
    }

    // 传送只补足一秒原版保护，并记录同一时间窗供物品损坏补丁查询。
    private static void ProtectAfterMove(PhysGrabObject obj)
    {
        if (NativeProtectionTime?.GetValue(obj) is float current && current < 1f)
            obj.OverrideIndestructible(1f);
        MovedItems.GetOrCreateValue(obj.gameObject).Until = Time.time + 1f;
    }

    internal static bool IsProtectedAfterMove(GameObject target) =>
        MovedItems.TryGetValue(target, out var moved) && Time.time < moved.Until;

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
