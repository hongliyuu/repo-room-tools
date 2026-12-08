using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Photon.Pun;

namespace RoomTools.Game;

// 收起武器失效时按“槽位判定、本地发起、房主确认、状态广播”四段记录，定位卡在哪一环。
internal static class EquipDiagnostics
{
    private static readonly FieldInfo? OwnerView = AccessTools.Field(typeof(ItemEquippable), "ownerPlayerId");
    private static readonly FieldInfo? SpotIndex = AccessTools.Field(typeof(ItemEquippable), "inventorySpotIndex");
    private static readonly FieldInfo? State = AccessTools.Field(typeof(ItemEquippable), "currentState");
    private static readonly FieldInfo? EquippedSpot = AccessTools.Field(typeof(ItemEquippable), "equippedSpot");
    private static readonly FieldInfo? Spots = AccessTools.Field(typeof(Inventory), "inventorySpots");
    private static readonly FieldInfo? SpotsFetched = AccessTools.Field(typeof(Inventory), "spotsFeched");

    internal static void Install(Harmony harmony)
    {
        Patch(harmony, typeof(InventorySpot), "HandleInput", nameof(HandleInput));
        Patch(harmony, typeof(ItemEquippable), "RequestUnequip", nameof(RequestUnequip));
        Patch(harmony, typeof(ItemEquippable), "RPC_StartUnequip", nameof(StartUnequip));
        Patch(harmony, typeof(ItemEquippable), "RPC_CompleteUnequip", nameof(CompleteUnequip));
        Patch(harmony, typeof(ItemEquippable), "RPC_UpdateItemState", nameof(UpdateItemState));
    }

    private static void Patch(Harmony harmony, Type owner, string method, string prefix)
    {
        var target = AccessTools.Method(owner, method);
        if (target != null)
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(EquipDiagnostics), prefix));
    }

    private static void HandleInput(InventorySpot __instance)
    {
        var item = __instance.CurrentItem;
        Diag($"slot key: index={__instance.inventorySpotIndex} occupied={__instance.IsOccupied()} "
            + $"item={ViewId(item)}.");
    }

    private static void RequestUnequip(ItemEquippable __instance)
    {
        var spot = EquippedSpot?.GetValue(__instance) as InventorySpot;
        Diag($"request: item={ViewId(__instance)} state={StateOf(__instance)} owner={OwnerOf(__instance)} "
            + $"spot={SpotOf(__instance)} equippedSpot={(spot ? spot.inventorySpotIndex : -1)} localGrabber={LocalGrabber()}.");
    }

    private static void StartUnequip(ItemEquippable __instance, int requestingPlayerId)
    {
        int owner = OwnerOf(__instance);
        bool pass = owner == requestingPlayerId && (!SemiFunc.IsMultiplayer() || LocalGrabber() == owner);
        Diag($"start: item={ViewId(__instance)} owner={owner} requesting={requestingPlayerId} "
            + $"localGrabber={LocalGrabber()} pass={pass}.");
    }

    private static void CompleteUnequip(ItemEquippable __instance, int physGrabberPhotonViewID)
    {
        var view = PhotonView.Find(physGrabberPhotonViewID);
        var grabber = view ? view.GetComponent<PhysGrabber>() : null;
        bool owned = grabber && grabber.photonView && grabber.photonView.Owner == PhotonNetwork.LocalPlayer;
        Diag($"complete: item={ViewId(__instance)} grabber={physGrabberPhotonViewID} "
            + $"view={(view != null)} component={(grabber != null)} localOwned={owned}.");
    }

    private static void UpdateItemState(ItemEquippable __instance, int state, int spotIndex, int ownerId)
    {
        var avatar = PhotonView.Find(ownerId)?.GetComponent<PlayerAvatar>();
        var inventory = Inventory.instance;
        string spot = "inventory=null";
        if (inventory && Spots?.GetValue(inventory) is List<InventorySpot> spots)
        {
            var bound = spotIndex >= 0 && spotIndex < spots.Count ? spots[spotIndex] : null;
            spot = $"fetched={SpotsFetched?.GetValue(inventory)} spotBound={(bound != null)}";
        }
        Diag($"state: item={ViewId(__instance)} state={state} spot={spotIndex} owner={ownerId} "
            + $"avatar={(avatar != null && avatar)} {spot} localGrabber={LocalGrabber()}.");
    }

    private static void Diag(string message) => LateJoining.Instance?.Diag($"Equip {message}");

    private static int ViewId(ItemEquippable item) =>
        item && item.photonView ? item.photonView.ViewID : 0;

    private static int StateOf(ItemEquippable item) =>
        State?.GetValue(item) is Enum value ? Convert.ToInt32(value) : -1;

    private static int OwnerOf(ItemEquippable item) =>
        OwnerView?.GetValue(item) is int value ? value : -1;

    private static int SpotOf(ItemEquippable item) =>
        SpotIndex?.GetValue(item) is int value ? value : -1;

    private static int LocalGrabber() =>
        PhysGrabber.instance && PhysGrabber.instance.photonView ? PhysGrabber.instance.photonView.ViewID : 0;
}
