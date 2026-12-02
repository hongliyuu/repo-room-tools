using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Logging;
using HarmonyLib;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RoomTools.Game;

[HarmonyPatch(typeof(NetworkManager), nameof(NetworkManager.OnPlayerLeftRoom))]
internal sealed class RoomInventory
{
    private static readonly AccessTools.FieldRef<ItemEquippable, int> OwnerView =
        AccessTools.FieldRefAccess<ItemEquippable, int>("ownerPlayerId");
    private static readonly AccessTools.FieldRef<ItemEquippable, int> Slot =
        AccessTools.FieldRefAccess<ItemEquippable, int>("inventorySpotIndex");
    private static readonly AccessTools.FieldRef<ItemEquippable, bool> ForcedDrop =
        AccessTools.FieldRefAccess<ItemEquippable, bool>("isForceUnequipping");
    private const string UpdateItemState = "RPC_UpdateItemState";

    internal static RoomInventory? Instance { get; set; }
    private readonly ManualLogSource logger;
    private readonly Dictionary<int, (int ViewId, Vector3 Position, string Account)> positions = new();
    private Room? room;
    private LevelGenerator? level;

    internal RoomInventory(ManualLogSource logger) => this.logger = logger;

    internal void Refresh()
    {
        TrackScope();
        if (room == null || !level || !level.Generated || !GameDirector.instance)
            return;

        foreach (var avatar in GameDirector.instance.PlayerList)
        {
            if (!avatar || !avatar.photonView || avatar.photonView.Owner is not { IsInactive: false } owner
                || avatar.photonView.ViewID <= 0)
                continue;
            positions[owner.ActorNumber] = (avatar.photonView.ViewID, avatar.transform.position, SemiFunc.PlayerGetSteamID(avatar));
        }
    }

    // 使用原版物品状态 RPC 向中途加入者补发背包物品的槽位和归属。
    internal void SyncEquippedItems(LevelGenerator scene, Player arriving)
    {
        foreach (var item in Object.FindObjectsByType<ItemEquippable>(FindObjectsSortMode.None))
        {
            if (item.gameObject.scene != scene.gameObject.scene || !item.IsEquipped() || !item.photonView
                || item.photonView.ViewID == 0 || Slot(item) < 0 || OwnerView(item) <= 0)
                continue;
            var owner = PhotonView.Find(OwnerView(item));
            if (owner && owner.Owner is { IsInactive: false } player && room?.GetPlayer(player.ActorNumber, false) == player)
                item.photonView.RPC(UpdateItemState, arriving, (int)ItemEquippable.ItemState.Equipped, Slot(item), owner.ViewID);
        }
    }

    private void TrackScope()
    {
        var current = RoomControls.HostRoom;
        var scene = LevelGenerator.Instance;
        if (current == room && ReferenceEquals(scene, level))
            return;
        room = current;
        level = scene;
        positions.Clear();
    }

    private static void Postfix(Player __0)
    {
        if (Instance is not { } inventory || __0 == null || __0.IsLocal)
            return;
        try
        {
            inventory.DropFrom(__0);
        }
        catch (Exception error)
        {
            inventory.logger.LogWarning($"Could not drop inventory for actor {__0.ActorNumber}: {error}");
        }
    }

    private void DropFrom(Player leaving)
    {
        TrackScope();
        if (room == null || !level || !level.Generated || !SceneItems.CanRead || !StatsManager.instance)
            return;
        var host = SemiFunc.PlayerAvatarLocal();
        if (!host || !host.photonView || host.photonView.ViewID <= 0)
            return;

        positions.Remove(leaving.ActorNumber, out var departed);
        var truck = TruckSafetySpawnPoint.instance;
        var fallback = truck ? truck.transform.position : host.transform.position;
        var origin = departed.ViewId > 0 ? departed.Position : fallback;
        string account = string.IsNullOrEmpty(departed.Account) ? leaving.UserId : departed.Account;
        int count = 0;
        foreach (var item in Object.FindObjectsByType<ItemEquippable>(FindObjectsSortMode.None))
        {
            if (item.gameObject.scene != level.gameObject.scene || !item.IsEquipped())
                continue;
            int ownerId = OwnerView(item);
            if (ownerId <= 0 || (departed.ViewId > 0 ? ownerId != departed.ViewId
                    : ownerId / PhotonNetwork.MAX_VIEW_IDS != leaving.ActorNumber)
                || !item.photonView || item.photonView.ViewID <= 0 || !item.TryGetComponent<PhysGrabObject>(out var obj)
                || obj.dead || !obj.rb)
                continue;

            int spot = Slot(item);
            var position = DropPosition(origin, fallback, count);
            // The owner-only unequip RPC requires the departed avatar. Use the native animation state with the host's view.
            item.photonView.RPC(UpdateItemState, RpcTarget.All, (int)ItemEquippable.ItemState.Unequipping, -1, host.photonView.ViewID);
            if (OwnerView(item) != host.photonView.ViewID)
                continue;
            ForcedDrop(item) = true;
            OwnerView(item) = -1;
            obj.OverrideDeactivateReset();
            obj.Teleport(position, Quaternion.identity);
            if (!string.IsNullOrEmpty(account) && spot >= 0)
                StatsManager.instance.PlayerInventoryUpdate(account, string.Empty, spot, true);
            count++;
        }
        if (count > 0)
            logger.LogInfo($"Dropped {count} equipped items for departing actor {leaving.ActorNumber}.");
    }

    private static Vector3 DropPosition(Vector3 origin, Vector3 fallback, int index)
    {
        int terrain = LayerMask.GetMask("Default");
        var offset = Vector3.right * (index % 3 - 1) * 0.45f;
        if (FindLanding(origin + offset, out var position) || FindLanding(origin, out position)
            || FindLanding(fallback + offset, out position))
            return position;
        return fallback + Vector3.up * 0.55f;

        bool FindLanding(Vector3 candidate, out Vector3 point)
        {
            point = default;
            if (!Physics.Raycast(candidate + Vector3.up, Vector3.down, out var hit, 2.5f, terrain,
                    QueryTriggerInteraction.Ignore) || hit.normal.y < 0.6f)
                return false;
            point = hit.point + Vector3.up * 0.55f;
            return !Physics.CheckSphere(point, 0.2f, terrain, QueryTriggerInteraction.Ignore)
                && !Physics.OverlapSphere(point, 0.2f, Physics.AllLayers, QueryTriggerInteraction.Collide)
                    .Any(ItemUtilityRules.IsPitTrigger);
        }
    }
}
