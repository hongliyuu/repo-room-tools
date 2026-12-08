using System.Collections.Generic;
using System.Linq;
using Photon.Pun;
using UnityEngine;

namespace RoomTools.Game;

internal static partial class SceneItems
{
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

    // 载具显示车里存了多少钱：货舱车读货舱价值，推车累加车内贵重物当前价值。
    internal static int? ReadStoredValue(PhysGrabObject obj)
    {
        if (obj.TryGetComponent<ItemVehicle>(out var vehicle))
            return vehicle.valuableBox ? Mathf.RoundToInt(vehicle.valuableBox.CurrentValue) : null;
        if (obj.TryGetComponent<PhysGrabCart>(out var cart))
        {
            // 空车内没有可换算的贵重物，返回 null 让界面留空，不显示 $0。
            var values = ObjectsIn(cart).Select(ReadValue).Where(value => value.HasValue).ToList();
            return values.Count == 0 ? null : values.Sum(value => value!.Value);
        }
        return null;
    }

    internal static bool IsInPhysicalCart(PhysGrabObject obj) =>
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
}
