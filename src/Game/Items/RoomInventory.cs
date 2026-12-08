using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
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
    private static readonly System.Reflection.FieldInfo? ItemInstanceName = AccessTools.Field(typeof(ItemAttributes), "instanceName");
    private const string UpdateItemState = "RPC_UpdateItemState";

    internal static RoomInventory? Instance { get; set; }
    private readonly ConfigEntry<bool> dropOnLeave;
    private readonly ManualLogSource logger;
    private readonly Dictionary<int, (int AvatarViewId, Vector3 Position, string? StatsId)> players = new();
    private readonly ReturningPlayerState returningPlayers = new();
    private Room? room;
    private LevelGenerator? level;

    internal RoomInventory(ConfigFile config, ManualLogSource logger)
    {
        this.logger = logger;
        dropOnLeave = config.Bind("LateJoining", "DropGearOnLeave", true, "Drop equipped items when a player leaves an active scene.");
    }

    // 离房位置靠定期观察保底，死亡和复活则在原版接受该状态时立即记录。
    internal static void Install(Harmony harmony)
    {
        harmony.PatchAll(typeof(RoomInventory));
        var changed = new HarmonyMethod(typeof(RoomInventory), nameof(OnLifeChanged));
        harmony.Patch(AccessTools.Method(typeof(PlayerAvatar), nameof(PlayerAvatar.PlayerDeathRPC)), postfix: changed);
        harmony.Patch(AccessTools.Method(typeof(PlayerAvatar), nameof(PlayerAvatar.ReviveRPC)), postfix: changed);
        EquipDiagnostics.Install(harmony);
    }

    internal bool DropOnLeave => dropOnLeave.Value;

    // 离房掉落是房主规则，旧房间的界面请求不能更新当前设置。
    internal bool SetDropOnLeave(Room current, bool value)
    {
        if (!ReferenceEquals(current, RoomControls.HostRoom))
            return false;
        dropOnLeave.Value = value;
        return true;
    }

    // 保留角色最后已知的信息，Photon 离房回调触发前原角色可能已经销毁。
    internal void Refresh()
    {
        TrackScope();
        if (room == null || !level || !level.Generated || !GameDirector.instance)
            return;

        foreach (var avatar in GameDirector.instance.PlayerList)
        {
            if (!avatar || !avatar.photonView || avatar.photonView.Owner is not { IsInactive: false, IsLocal: false } owner
                || avatar.photonView.ViewID <= 0 || !ReferenceEquals(room.GetPlayer(owner.ActorNumber), owner))
                continue;
            players[owner.ActorNumber] = Capture(avatar);
            returningPlayers.Observe(owner, avatar);
        }
    }

    // 恢复房间已有血量，随后由原版统计同步在客机生成时加载。
    internal bool PrepareReturningHealth(PlayerAvatar avatar)
    {
        TrackScope();
        return returningPlayers.PrepareHealth(avatar);
    }

    // 仅在后来者通过玩法就绪确认后恢复死亡状态，避免打断原版开场。
    internal void RestoreReturningDeath(PlayerAvatar avatar)
    {
        TrackScope();
        returningPlayers.RestoreDeath(avatar);
    }

    // 使用原版物品状态 RPC 向中途加入者补发背包物品的槽位和归属。
    internal void SyncEquippedItems(LevelGenerator scene, Player arriving)
    {
        if (RoomControls.HostRoom is not { } current || scene != LevelGenerator.Instance
            || arriving.IsInactive || !ReferenceEquals(current.GetPlayer(arriving.ActorNumber), arriving))
            return;

        // ItemAttributes 的实例名只在房主端生成，AddingItemRPC 不是缓存消息；后加入者拿不到名字，
        // 会连带丢失电量和“按存档槽位重新装备”的初始化。
        if (PunManager.instance && PunManager.instance.TryGetComponent<PhotonView>(out var managerView)
            && managerView.ViewID != 0)
            foreach (var attributes in Object.FindObjectsByType<ItemAttributes>(FindObjectsSortMode.None))
            {
                if (attributes.gameObject.scene != scene.gameObject.scene
                    || !attributes.TryGetComponent<PhotonView>(out var attributeView) || attributeView.ViewID == 0
                    || ItemInstanceName?.GetValue(attributes) is not string name || string.IsNullOrEmpty(name))
                    continue;
                managerView.RPC(nameof(PunManager.SetItemNameRPC), arriving, name, attributeView.ViewID);
            }

        foreach (var item in Object.FindObjectsByType<ItemEquippable>(FindObjectsSortMode.None))
        {
            if (item.gameObject.scene != scene.gameObject.scene || !item.IsEquipped() || !item.photonView
                || item.photonView.ViewID == 0 || Slot(item) < 0 || OwnerView(item) <= 0)
                continue;
            var owner = PhotonView.Find(OwnerView(item));
            if (owner && owner.Owner is { IsInactive: false } player && ReferenceEquals(current.GetPlayer(player.ActorNumber), player))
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
        players.Clear();
        returningPlayers.Clear();
    }

    private static void OnLifeChanged(PlayerAvatar __instance)
    {
        if (Instance is not { } inventory || !__instance || !__instance.photonView
            || __instance.photonView.Owner is not { IsInactive: false, IsLocal: false } owner)
            return;

        inventory.TrackScope();
        if (inventory.room is { } current && inventory.level && inventory.level.Generated
            && ReferenceEquals(current.GetPlayer(owner.ActorNumber), owner))
            inventory.returningPlayers.Observe(owner, __instance);
    }

    // 在原版清理角色辅助对象前，把仍可读取的最后位置留给掉落处理。
    private static void Prefix(Player __0)
    {
        if (Instance is not { } inventory || __0 == null || __0.IsLocal || __0.IsInactive)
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

    // 原版背包装备转为地面存量对象，掉落后同步清除原槽，后续离房回调会跳过已掉落物品。
    private void DropFrom(Player leaving)
    {
        TrackScope();
        players.Remove(leaving.ActorNumber, out var departed);
        if (room == null || !level || !level.Generated || !SceneItems.CanRead
            || level.Level != RunManager.instance.levelCurrent || !StatsManager.instance)
            return;
        var avatar = SemiFunc.PlayerAvatarGetFromPhotonPlayer(leaving);
        if (avatar && avatar.photonView && avatar.photonView.ViewID > 0)
        {
            departed = Capture(avatar);
            returningPlayers.Observe(leaving, avatar);
        }
        returningPlayers.PlayerLeft(leaving);

        if (!DropOnLeave)
            return;
        var host = SemiFunc.PlayerAvatarLocal();
        if (!host || !host.photonView || host.photonView.ViewID <= 0)
            return;

        var truck = TruckSafetySpawnPoint.instance;
        var hostPosition = host.transform.position;
        var fallback = truck ? truck.transform.position : hostPosition;
        string? statsId = departed.StatsId;
        int count = 0;
        foreach (var item in Object.FindObjectsByType<ItemEquippable>(FindObjectsSortMode.None))
        {
            if (item.gameObject.scene != level.gameObject.scene || !item.IsEquipped())
                continue;
            int ownerId = OwnerView(item);
            if (ownerId <= 0 || (departed.AvatarViewId > 0 ? ownerId != departed.AvatarViewId
                    : ownerId / PhotonNetwork.MAX_VIEW_IDS != leaving.ActorNumber)
                || !item.photonView || item.photonView.ViewID <= 0 || !item.TryGetComponent<PhysGrabObject>(out var obj)
                || obj.dead || !obj.rb)
                continue;

            int spot = Slot(item);
            var origin = departed.AvatarViewId > 0 ? departed.Position : fallback;
            Vector3 position = DropPosition(origin, fallback, hostPosition, count);
            // 原版允许房主改变物品状态。只把物品变成地面装备，房主槽位保持不变。
            item.photonView.RPC(UpdateItemState, RpcTarget.All, (int)ItemEquippable.ItemState.Unequipping, -1, host.photonView.ViewID);
            if (OwnerView(item) != host.photonView.ViewID)
                continue;
            ForcedDrop(item) = true;
            OwnerView(item) = -1;
            obj.OverrideDeactivateReset();
            obj.Teleport(position, Quaternion.identity);
            if (string.IsNullOrEmpty(statsId))
                statsId = PlayerBans.Account(leaving);
            if (!string.IsNullOrEmpty(statsId))
                ClearOwnedSlot(item, statsId, spot);
            count++;
        }
        if (count > 0)
            logger.LogInfo($"Dropped {count} equipped items for departing actor {leaving.ActorNumber}.");
    }

    private static (int AvatarViewId, Vector3 Position, string? StatsId) Capture(PlayerAvatar avatar) =>
        new(avatar.photonView.ViewID, avatar.transform.position, SemiFunc.PlayerGetSteamID(avatar));

    // 离房也可能撞上原版换槽或死亡掉落，只清除仍指向本物品的记录。
    private static void ClearOwnedSlot(ItemEquippable item, string statsId, int spot)
    {
        var stats = StatsManager.instance;
        var inventory = spot switch
        {
            0 => stats.playerInventorySpot1,
            1 => stats.playerInventorySpot2,
            2 => stats.playerInventorySpot3,
            _ => null
        };
        if (inventory != null && item.TryGetComponent<ItemAttributes>(out var attributes)
            && ItemInstanceName?.GetValue(attributes) is string name && !string.IsNullOrEmpty(name)
            && inventory.TryGetValue(statsId, out int recorded) && recorded == name.GetHashCode())
            stats.PlayerInventoryUpdate(statsId, string.Empty, spot, true);
    }

    // 依次搜索离开位置、卡车和房主附近的地面，用横向偏移给同批装备留出间距。
    private static Vector3 DropPosition(Vector3 origin, Vector3 fallback, Vector3 host, int index)
    {
        int terrain = LayerMask.GetMask("Default");
        var offset = Vector3.right * (index % 3 - 1) * 0.45f;
        if (FindLanding(origin + offset, out var position) || FindLanding(origin, out position)
            || FindLanding(fallback + offset, out position) || FindLanding(fallback, out position)
            || FindLanding(host + offset, out position) || FindLanding(host, out position))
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
                    .Any(SceneItems.IsPitTrigger);
        }
    }
}
