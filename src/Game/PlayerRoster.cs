using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ExitGames.Client.Photon;
using HarmonyLib;
using Photon.Pun;
using Photon.Realtime;
using RoomTools.Features.Players;
using UnityEngine;

namespace RoomTools.Game;

internal static class PlayerRoster
{
    private const byte NativeKickEvent = 123;
    private static readonly FieldInfo? DeadSet = AccessTools.Field(typeof(PlayerAvatar), "deadSet");
    private static readonly FieldInfo? Disabled = AccessTools.Field(typeof(PlayerAvatar), "isDisabled");
    private static readonly FieldInfo? DeathHead = AccessTools.Field(typeof(PlayerAvatar), "playerDeathHead");
    private static readonly FieldInfo? DeathHeadObject = AccessTools.Field(typeof(PlayerDeathHead), "physGrabObject");
    private static readonly FieldInfo? HeadSeen = AccessTools.Field(typeof(PlayerDeathHead), "serverSeen");
    private static readonly FieldInfo? HeadAppearance = AccessTools.Field(typeof(PlayerDeathHead), "triggeredTimer");
    private static readonly FieldInfo? PlayerPing = AccessTools.Field(typeof(PlayerAvatar), "playerPing");
    private static readonly FieldInfo? Health = AccessTools.Field(typeof(PlayerHealth), "health");
    private static readonly FieldInfo? MaxHealth = AccessTools.Field(typeof(PlayerHealth), "maxHealth");
    private static readonly FieldInfo? HealthSet = AccessTools.Field(typeof(PlayerHealth), "healthSet");
    private static readonly FieldInfo? SpawnPosition = AccessTools.Field(typeof(PlayerAvatar), "spawnPosition");
    private static readonly FieldInfo? SpawnRotation = AccessTools.Field(typeof(PlayerAvatar), "spawnRotation");
    private static readonly FieldInfo? Spawned = AccessTools.Field(typeof(PlayerAvatar), "spawned");
    private static readonly FieldInfo? Tumble = AccessTools.Field(typeof(PlayerAvatar), "tumble");
    private static readonly FieldInfo? IsTumbling = AccessTools.Field(typeof(PlayerAvatar), "isTumbling");
    private static readonly FieldInfo? TumbleObject = AccessTools.Field(typeof(PlayerTumble), "physGrabObject");
    private static readonly MethodInfo? ClearVehicleSeat = AccessTools.DeclaredMethod(typeof(ItemVehicle), "ClearSeat",
        new[] { typeof(int) });
    internal enum Move { ToPlayer, BringPlayer, ToTruck }

    internal sealed class TeamTruckLanding
    {
        internal TeamTruckLanding(Vector3 origin) => Candidates = SceneSpawning.TruckCandidates(origin).ToArray();

        internal readonly (Vector3 Position, Collider Volume)[] Candidates;
        internal readonly List<Vector3> Reserved = new();
    }

    internal static void ReadInto(List<PlayerSummary> players)
    {
        players.Clear();
        if (!GameManager.instance)
            return;

        var avatars = GameDirector.instance ? SemiFunc.PlayerGetAll() : null;
        bool canRevive = RoundControls.RevivalStageActive;
        if (GameManager.Multiplayer())
        {
            if (!PhotonNetwork.InRoom)
                return;

            foreach (var player in PhotonNetwork.PlayerList)
            {
                if (!player.IsInactive)
                {
                    int actor = player.ActorNumber;
                    players.Add(Summarize(actor, FindAvatar(avatars, actor), player.NickName, player.IsMasterClient,
                        canRevive, PlayerBans.Account(player)));
                }
            }
            return;
        }

        if (avatars == null)
            return;

        foreach (var avatar in avatars)
        {
            if (avatar)
                players.Add(Summarize(0, avatar, SemiFunc.PlayerGetName(avatar), true, canRevive));
        }
    }

    // 先确认目标和落点，再执行原版复活、同步位置并按最大生命值百分比补血。
    internal static ReviveResult TryRevive(PlayerSummary selected, int healthPercent, RevivalLocation location)
    {
        if (!GameManager.instance || !SemiFunc.IsMasterClientOrSingleplayer())
            return ReviveResult.HostRequired;
        if (!RoundControls.CanReviveInLevel)
            return ReviveResult.OutsideRound;

        var avatar = ResolveAvatar(selected);
        if (!avatar)
            return ReviveResult.PlayerUnavailable;

        var life = GetLife(avatar);
        if (life == PlayerLife.Alive)
            return ReviveResult.PlayerAlive;
        if (life != PlayerLife.Dead || IsDeathHeadAppearing(avatar))
            return ReviveResult.PlayerNotReady;

        int maxHealth = avatar.playerHealth && MaxHealth?.GetValue(avatar.playerHealth) is int maximum
            ? maximum : 0;
        int targetHealth = Math.Max(1, (int)(((long)maxHealth * healthPercent + 50) / 100));
        var destination = FindRevivalDestination(avatar, location);
        if (location != RevivalLocation.DeathHead && destination == null)
            return ReviveResult.RevivalLocationUnavailable;

        avatar.Revive(false);
        // 原版 RpcTarget.All 会在房主端立即执行，因此可以当场核对是否已经复活。
        if (GetLife(avatar) != PlayerLife.Alive)
            return ReviveResult.Unconfirmed;

        // 复活后通过原版定位 RPC 同步，让玩家本人和旁观者看到同一位置。
        if (destination is { } target)
            MoveAvatar(avatar, target.Position, target.Rotation, moveTumble: true);

        // 原版复活给玩家 1 点生命值，再通过原版治疗 RPC 补足差额。
        if (targetHealth > 1 && avatar.playerHealth)
            avatar.playerHealth.HealOther(targetHealth - 1, false);
        return ReviveResult.Revived;
    }

    private static void MoveAvatar(PlayerAvatar avatar, Vector3 position, Quaternion rotation, bool moveTumble)
    {
        avatar.Spawn(position, rotation, false);
        if (PlayerController.instance && PlayerController.instance.playerAvatarScript == avatar && PlayerController.instance.rb)
        {
            var body = PlayerController.instance.rb;
            body.position = position;
            body.rotation = rotation;
            if (!body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
        }
        if (moveTumble && Tumble?.GetValue(avatar) is PlayerTumble tumble && tumble
            && TumbleObject?.GetValue(tumble) is PhysGrabObject tumbleObject && tumbleObject)
            tumbleObject.Teleport(position, rotation);
    }

    internal static bool CanMove(PlayerSummary selected, Move action) =>
        TryGetMoveActors(selected, action, out _, out _, out _);

    internal static bool CanReturnToTruck(PlayerSummary selected) =>
        TryGetMoveActors(selected, Move.ToTruck, out var mover, out _, out _)
        && (!SemiFunc.GetRoomVolumeAtPosition(TruckMovePosition(mover) + Vector3.up * 0.5f, out var room, out _)
            || !room || !room.Truck);

    private static Vector3 TruckMovePosition(PlayerAvatar avatar)
    {
        var head = GetDeathHead(avatar);
        if (DeadSet?.GetValue(avatar) is true && head)
            return head!.transform.position;
        if (IsTumbling?.GetValue(avatar) is true && Tumble?.GetValue(avatar) is PlayerTumble tumble && tumble)
            return tumble.transform.position;
        return avatar.transform.position;
    }

    private static bool CanMovePlayers => RoundControls.CanEdit && SceneItems.CanRead;

    internal static bool CanMoveLocalPlayer => CanMovePlayers && CanReposition(SemiFunc.PlayerAvatarLocal());

    internal static bool CanMoveNear(PhysGrabObject target) => CanMoveLocalPlayer && target && !target.dead
        && SceneItems.Classify(target, out _) != null;

    internal static bool CanMoveNear(Enemy? target) => CanMoveLocalPlayer && target && target.isActiveAndEnabled;

    // 从目标周围找空位。目标被抓住或车上有人时也可以传送，因为移动的是房主。
    internal static string? TryMoveNear(PhysGrabObject target)
    {
        if (!target || target.dead)
            return "sceneItemGone";
        if (!CanMoveNear(target))
            return "playerActionUnavailable";

        var mover = SemiFunc.PlayerAvatarLocal();
        var rotation = Quaternion.Euler(0f, mover.transform.eulerAngles.y, 0f);
        var result = MoveNear(mover, target.transform.position, rotation, 5f);
        return result == "playerMoveSent" ? null : result;
    }

    // 怪物不是 PhysGrabObject，按中心点单独找玩家落点。
    internal static string? TryMoveNear(Enemy? target)
    {
        if (!target)
            return "playerActionUnavailable";
        if (!CanMoveNear(target))
            return "playerActionUnavailable";

        var mover = SemiFunc.PlayerAvatarLocal();
        var rotation = Quaternion.Euler(0f, mover.transform.eulerAngles.y, 0f);
        var point = target.CenterTransform ? target.CenterTransform.position : target.transform.position;
        var result = MoveNear(mover, point, rotation, 5f);
        return result == "playerMoveSent" ? null : result;
    }

    internal static string MoveToExtraction(ExtractionPoint point)
    {
        if (!RoundControls.IsCurrentLevelPoint(point) || !point.ramp)
            return "roundActionUnavailable";
        var mover = SemiFunc.PlayerAvatarLocal();
        if (!CanMovePlayers || !CanReposition(mover))
            return "roundActionUnavailable";

        var ramp = RoundControls.ExtractionEntrance(point);
        var volumes = point.roomVolume ? point.roomVolume.GetComponentsInChildren<BoxCollider>(true) : Array.Empty<BoxCollider>();
        int roomLayer = LayerMask.NameToLayer("RoomVolume");
        var area = volumes.FirstOrDefault(volume => volume.gameObject.layer == roomLayer);
        var center = area ? area.transform.TransformPoint(area.center) : point.transform.position;
        var outward = Vector3.ProjectOnPlane(ramp - center, Vector3.up);
        outward = outward.sqrMagnitude > 0.05f ? outward.normalized
            : -Vector3.ProjectOnPlane(point.transform.forward, Vector3.up).normalized;
        var right = Vector3.Cross(Vector3.up, outward);

        // Read the volume geometry even after the game disables the trigger on completion.
        float frontEdge = 0f;
        foreach (var volume in volumes)
        {
            if (volume.gameObject.layer != roomLayer)
                continue;
            float extent = RoundControls.ProjectBoxExtent(volume, outward);
            frontEdge = Mathf.Max(frontEdge, Vector3.Dot(volume.transform.TransformPoint(volume.center) - ramp, outward) + extent);
        }

        int terrain = LayerMask.GetMask("Default");
        var facing = Quaternion.LookRotation(-outward);
        Physics.SyncTransforms();
        var players = SemiFunc.PlayerGetAll();
        foreach (float distance in new[] { 1.25f, 0.65f, 2f, 3f, 4f })
        {
            foreach (float offset in new[] { 0f, -0.8f, 0.8f, -1.6f, 1.6f, -2.4f, 2.4f })
            {
                var probe = ramp + outward * (frontEdge + distance) + right * offset;
                if (!SceneSpawning.TryLandingFloor(probe, terrain, 0.7f, out var floor))
                    continue;

                var feet = floor.point + Vector3.up * 0.05f;
                if (!CanStandAt(mover, feet, players))
                    continue;

                return MoveLivingPlayer(mover, feet, facing);
            }
        }
        return "playerMoveNoLanding";
    }

    // 传送前重新解析移动对象与目标。回卡车时按状态移动角色或死亡头部。
    internal static string MovePlayer(PlayerSummary selected, Move action, TeamTruckLanding? teamLanding = null)
    {
        if (!TryGetMoveActors(selected, action, out var mover, out var origin, out var rotation))
            return "playerActionUnavailable";

        if (action != Move.ToTruck)
            return MoveNear(mover, origin, rotation, 3f);

        int terrain = LayerMask.GetMask("Default");
        Physics.SyncTransforms();
        var players = SemiFunc.PlayerGetAll();
        if (action == Move.ToTruck)
        {
            PhysGrabObject? headObject = null;
            if (DeadSet?.GetValue(mover) is true)
            {
                var head = GetDeathHead(mover);
                headObject = head ? DeathHeadObject?.GetValue(head) as PhysGrabObject : null;
                if (!headObject)
                    return "playerActionUnavailable";
            }
            var destinations = teamLanding ?? new TeamTruckLanding(origin);
            foreach (var (candidate, volume) in destinations.Candidates)
            {
                if (!volume || !TryTruckLanding(mover, candidate, terrain, players, out var feet, volume, destinations.Reserved))
                    continue;
                return LandInTruck(feet);
            }

            foreach (var candidate in SceneSpawning.NearbyCandidates(origin, rotation, 0.8f, 2.6f)
                .Prepend(origin))
            {
                if (!TryTruckLanding(mover, candidate, terrain, players, out var feet, reserved: destinations.Reserved))
                    continue;
                return LandInTruck(feet);
            }

            string LandInTruck(Vector3 feet)
            {
                if (headObject)
                    headObject!.Teleport(feet + Vector3.up * 0.25f, rotation);
                else if (MoveLivingPlayer(mover, feet, rotation) != "playerMoveSent")
                    return "playerActionUnavailable";
                destinations.Reserved.Add(feet);
                return "playerMoveSent";
            }
        }
        return "playerMoveNoLanding";

    }

    // 中途加入复用回卡车的地面和障碍检查，找不到空位时交回原版出生点。
    internal static (Vector3 Position, Quaternion Rotation)? FindArrivalTruckSpawn(PlayerAvatar avatar)
    {
        var truck = TruckSafetySpawnPoint.instance;
        if (!truck || !truck.isActiveAndEnabled)
            return null;

        Vector3 origin = truck.transform.position;
        Quaternion rotation = Quaternion.Euler(0, truck.transform.eulerAngles.y, 0);
        int terrain = LayerMask.GetMask("Default");
        Physics.SyncTransforms();
        var players = SemiFunc.PlayerGetAll();
        foreach (var candidate in SceneSpawning.NearbyCandidates(origin, rotation, 0.8f, 2.6f).Prepend(origin))
        {
            if (TryTruckLanding(avatar, candidate, terrain, players, out var feet))
                return (feet, rotation);
        }
        return null;
    }

    private static bool TryTruckLanding(PlayerAvatar mover, Vector3 candidate, int terrain,
        List<PlayerAvatar> players, out Vector3 feet, Collider? truckVolume = null, List<Vector3>? reserved = null)
    {
        feet = default;
        if (!SceneSpawning.TryLandingFloor(candidate, terrain, 0.7f, out var floor))
            return false;
        var landing = floor.point + Vector3.up * 0.05f;
        var roomProbe = landing + Vector3.up * 0.5f;
        if (truckVolume != null)
        {
            if ((truckVolume.ClosestPoint(roomProbe) - roomProbe).sqrMagnitude > 0.0001f)
                return false;
        }
        else if (!SemiFunc.GetRoomVolumeAtPosition(roomProbe, out var room, out _) || !room || !room.Truck)
            return false;

        if (reserved?.Any(other => (other - landing).sqrMagnitude < 0.75f * 0.75f) == true
            || !CanStandAt(mover, landing, players))
            return false;
        feet = landing;
        return true;
    }

    // 玩家和物品目标共用落点检查，跳过墙体、障碍和死亡坑。
    private static string MoveNear(PlayerAvatar mover, Vector3 origin, Quaternion rotation, float radius)
    {
        int terrain = LayerMask.GetMask("Default");
        Physics.SyncTransforms();
        var players = SemiFunc.PlayerGetAll();
        foreach (var candidate in SceneSpawning.NearbyCandidates(origin, rotation, 0.85f, radius))
        {
            if (!SceneSpawning.TryLandingFloor(candidate, terrain, 0.7f, out var floor))
                continue;
            var feet = floor.point + Vector3.up * 0.05f;
            if (Physics.Linecast(origin + Vector3.up, feet + Vector3.up, terrain, QueryTriggerInteraction.Ignore)
                || !CanStandAt(mover, feet, players))
                continue;

            return MoveLivingPlayer(mover, feet, rotation);
        }
        return "playerMoveNoLanding";
    }

    // 先解除座位占用，再同步角色和原版布娃娃位置。
    private static string MoveLivingPlayer(PlayerAvatar mover, Vector3 feet, Quaternion rotation)
    {
        var vehicle = ItemVehicle.GetVehicleForPlayer(mover);
        if (vehicle)
        {
            int seat = Array.FindIndex(vehicle.seats, entry => entry.seatedPlayer == mover);
            if (seat < 0 || ClearVehicleSeat == null)
                return "playerActionUnavailable";
            ClearVehicleSeat.Invoke(vehicle, new object[] { seat });
            if (mover.physGrabber && vehicle.TryGetComponent<PhotonView>(out var view) && view.ViewID > 0)
                mover.physGrabber.OverrideGrabRelease(view.ViewID, 0.5f);
        }
        MoveAvatar(mover, feet, rotation, moveTumble: IsTumbling?.GetValue(mover) is true);
        return "playerMoveSent";
    }

    private static bool CanStandAt(PlayerAvatar mover, Vector3 feet, IEnumerable<PlayerAvatar> players)
    {
        var lower = feet + Vector3.up * 0.32f;
        var upper = feet + Vector3.up * 1.1f;
        var controller = PlayerController.instance;
        var localBody = controller && controller.playerAvatarScript == mover ? controller.rb : null;
        int solidLayers = Physics.DefaultRaycastLayers;
        foreach (var collider in Physics.OverlapCapsule(lower, upper, 0.3f, Physics.AllLayers, QueryTriggerInteraction.Collide))
        {
            if (SceneItems.IsPitTrigger(collider)
                || (!collider.isTrigger && (solidLayers & (1 << collider.gameObject.layer)) != 0
                    && collider.GetComponentInParent<PlayerAvatar>() != mover
                    && (!localBody || collider.attachedRigidbody != localBody)))
                return false;
        }
        return !players.Any(avatar => avatar != mover && GetLife(avatar) == PlayerLife.Alive
            && (avatar.transform.position - feet).sqrMagnitude < 0.75f * 0.75f);
    }

    private static bool TryGetMoveActors(PlayerSummary selected, Move action, out PlayerAvatar mover,
        out Vector3 origin, out Quaternion rotation)
    {
        mover = null!;
        origin = default;
        rotation = default;
        if (!CanMovePlayers)
            return false;
        var target = ResolveAvatar(selected);
        if (!target)
            return false;
        if (action == Move.ToTruck)
        {
            var truck = TruckSafetySpawnPoint.instance;
            if (!truck || !truck.isActiveAndEnabled)
                return false;
            mover = target!;
            origin = truck.transform.position;
            rotation = Quaternion.Euler(0, truck.transform.eulerAngles.y, 0);
            return true;
        }
        var local = SemiFunc.PlayerAvatarLocal();
        if (local == target || !CanReposition(local) || !CanReposition(target))
            return false;
        mover = action == Move.ToPlayer ? local : target!;
        var anchor = action == Move.ToPlayer ? target! : local;
        origin = TruckMovePosition(anchor);
        rotation = Quaternion.Euler(0, anchor.transform.eulerAngles.y, 0);
        return true;
    }

    private static bool CanReposition(PlayerAvatar? avatar) => avatar && GetLife(avatar) == PlayerLife.Alive
        && Spawned?.GetValue(avatar) is true;

    private static (Vector3 Position, Quaternion Rotation)? FindRevivalDestination(PlayerAvatar avatar, RevivalLocation location)
    {
        if (location == RevivalLocation.DeathHead)
            return null;

        if (location == RevivalLocation.ExtractionPoint
            && RoundControls.FindExtractionRevivalSpawn(avatar.transform.position, HasRevivalGround) is { } extractionSpawn && extractionSpawn)
            return (extractionSpawn.position, extractionSpawn.rotation);

        var living = SemiFunc.PlayerGetAll().Where(player => player != avatar && GetLife(player) == PlayerLife.Alive)
            .OrderBy(player => (player.transform.position - avatar.transform.position).sqrMagnitude).ToArray();
        if (location == RevivalLocation.Teammate)
        {
            int terrain = LayerMask.GetMask("Default");
            foreach (var teammate in living)
            {
                var anchor = teammate.transform;
                var facing = Quaternion.Euler(0, anchor.eulerAngles.y, 0);
                foreach (var offset in new[] { Vector3.right, Vector3.left, Vector3.back, Vector3.forward })
                {
                    var candidate = anchor.position + facing * offset * 1.25f;
                    if (!Physics.Raycast(candidate + Vector3.up, Vector3.down, out var floor, 2f, terrain,
                            QueryTriggerInteraction.Ignore) || floor.normal.y < 0.7f)
                        continue;
                    var feet = floor.point + Vector3.up * 0.05f;
                    if (Physics.CheckCapsule(feet + Vector3.up * 0.35f, feet + Vector3.up * 1.1f, 0.3f, terrain,
                            QueryTriggerInteraction.Ignore)
                        || living.Any(player => (player.transform.position - feet).sqrMagnitude < 0.75f * 0.75f))
                        continue;
                    return (feet, facing);
                }
            }
        }

        var spawn = UnityEngine.Object.FindObjectsByType<SpawnPoint>(FindObjectsSortMode.None)
            .Where(point => point && !point.debug && HasRevivalGround(point.transform.position))
            .OrderBy(point => living.Any(player => (player.transform.position - point.transform.position).sqrMagnitude < 1f))
            .ThenBy(point => (point.transform.position - avatar.transform.position).sqrMagnitude)
            .FirstOrDefault();
        if (spawn)
            return (spawn.transform.position, spawn.transform.rotation);

        var truck = TruckSafetySpawnPoint.instance;
        if (truck && truck.isActiveAndEnabled && HasRevivalGround(truck.transform.position))
            return (truck.transform.position, truck.transform.rotation);

        return Spawned?.GetValue(avatar) is true
            && SpawnPosition?.GetValue(avatar) is Vector3 position && SpawnRotation?.GetValue(avatar) is Quaternion rotation
            && HasRevivalGround(position) ? (position, rotation) : null;
    }

    private static bool HasRevivalGround(Vector3 position) =>
        Physics.Raycast(position + Vector3.up, Vector3.down, out var floor, 2f, LayerMask.GetMask("Default"),
            QueryTriggerInteraction.Ignore) && floor.normal.y >= 0.7f;

    internal static bool TryHeal(PlayerSummary selected)
    {
        if (!GameManager.instance || !SemiFunc.IsMasterClientOrSingleplayer()
            || !GameDirector.instance || GameDirector.instance.currentState != GameDirector.gameState.Main)
            return false;

        var avatar = ResolveAvatar(selected);
        if (!avatar || GetLife(avatar) != PlayerLife.Alive || TryReadHealth(avatar) is not { } hp || hp.Current >= hp.Max)
            return false;

        avatar.playerHealth.HealOther(hp.Max, true);
        return true;
    }

    internal static bool IsDown(PlayerSummary selected) =>
        ResolveAvatar(selected) is { } avatar && IsTumbling?.GetValue(avatar) is true;

    internal static bool CanKillPlayer(PlayerSummary selected) =>
        GameManager.instance && SemiFunc.IsMasterClientOrSingleplayer()
        && GameDirector.instance && GameDirector.instance.currentState == GameDirector.gameState.Main
        && ResolveAvatar(selected) is { } avatar && GetLife(avatar) == PlayerLife.Alive;

    internal static bool TryKillPlayer(PlayerSummary selected)
    {
        if (!CanKillPlayer(selected) || ResolveAvatar(selected) is not { } avatar)
            return false;
        avatar.photonView.RPC(nameof(PlayerAvatar.PlayerDeathRPC), RpcTarget.All, -1);
        return true;
    }

    internal static bool CanKnockdown(PlayerSummary selected) =>
        GameManager.instance && SemiFunc.IsMasterClientOrSingleplayer()
        && GameDirector.instance && GameDirector.instance.currentState == GameDirector.gameState.Main
        && ResolveAvatar(selected) is { } avatar && !PlayerAbilities.StaggerImmune(avatar)
        && GetLife(avatar) == PlayerLife.Alive
        && Tumble?.GetValue(avatar) is PlayerTumble tumble && tumble;

    internal static bool TryKnockdown(PlayerSummary selected)
    {
        if (!CanKnockdown(selected) || ResolveAvatar(selected) is not { } avatar
            || Tumble?.GetValue(avatar) is not PlayerTumble tumble || !tumble)
            return false;
        tumble.TumbleRequest(true, false);
        tumble.TumbleOverride(true);
        tumble.TumbleOverrideTime(3600f);
        // 抓取时原版会把 override 时间压到 1 秒；stun 用最大值保持，避免倒下后自行起身。
        tumble.TumbleStunTime(3600f);
        return true;
    }

    internal static bool CanStandUp(PlayerSummary selected) =>
        GameManager.instance && SemiFunc.IsMasterClientOrSingleplayer() && IsDown(selected)
        && ResolveAvatar(selected) is { } avatar && Tumble?.GetValue(avatar) is PlayerTumble tumble && tumble;

    internal static bool TryStandUp(PlayerSummary selected)
    {
        if (!CanStandUp(selected) || ResolveAvatar(selected) is not { } avatar
            || Tumble?.GetValue(avatar) is not PlayerTumble tumble || !tumble)
            return false;
        tumble.TumbleOverride(false);
        tumble.TumbleOverrideTime(0f);
        tumble.TumbleRequest(false, false);
        return true;
    }

    internal static bool CanTransferHost(PlayerSummary selected) =>
        GameManager.instance && SemiFunc.IsMasterClientOrSingleplayer() && selected.ActorNumber > 0
        && !selected.IsHost && PlayerAbilities.RoomToolsInstalled(selected) == true
        && PhotonNetwork.CurrentRoom?.GetPlayer(selected.ActorNumber, false)
            is { IsInactive: false } player && player.ActorNumber != PhotonNetwork.LocalPlayer?.ActorNumber;

    internal static bool TryTransferHost(PlayerSummary selected)
    {
        if (!CanTransferHost(selected) || RoomControls.CurrentRoom?.GetPlayer(selected.ActorNumber, false) is not { } player)
            return false;
        return PhotonNetwork.SetMasterClient(player);
    }

    internal static bool CanKick(PlayerSummary selected) => selected.ActorNumber > 0 && !selected.IsHost
        && RoomControls.HostRoom?.GetPlayer(selected.ActorNumber, false) is { } player
        && CanKick(player) && (selected.AccountId == null || selected.AccountId == PlayerBans.Account(player));

    internal static bool CanKick(Player player) => NetworkManager.instance && !player.IsInactive
        && !player.IsMasterClient && !player.IsLocal
        && ReferenceEquals(RoomControls.HostRoom?.GetPlayer(player.ActorNumber, false), player);

    internal static bool TryKick(PlayerSummary selected)
    {
        return CanKick(selected) && RoomControls.HostRoom?.GetPlayer(selected.ActorNumber, false) is { } player
            && TryKick(player);
    }

    // 使用原版房主踢出事件，并把 Photon 是否接受发送反馈给名单。
    internal static bool TryKick(Player player)
    {
        if (!CanKick(player))
            return false;

        return PhotonNetwork.RaiseEvent(NativeKickEvent, new object[] { player.ActorNumber },
            new RaiseEventOptions { Receivers = ReceiverGroup.All }, SendOptions.SendReliable);
    }

    internal static bool IsActiveRound() =>
        GameDirector.instance && GameDirector.instance.currentState == GameDirector.gameState.Main
        && RunManager.instance && RunManager.instance.levelCurrent && SemiFunc.RunIsLevel();

    internal static bool HasLivingPlayer() =>
        GameDirector.instance && SemiFunc.PlayerGetAll().Any(avatar => GetLife(avatar) == PlayerLife.Alive);

    internal static PlayerAvatar? ResolveAvatar(PlayerSummary selected)
    {
        bool multiplayer = GameManager.Multiplayer();
        if (multiplayer != (selected.ActorNumber > 0))
            return null;
        if (multiplayer)
        {
            var player = PhotonNetwork.CurrentRoom?.GetPlayer(selected.ActorNumber, false);
            if (player is not { IsInactive: false }
                || selected.AccountId != null && selected.AccountId != PlayerBans.Account(player))
                return null;
        }

        var avatar = FindAvatar(SemiFunc.PlayerGetAll(), selected.ActorNumber, selected.AvatarId);
        return avatar && (!multiplayer || avatar.photonView.Owner?.IsInactive == false) ? avatar : null;
    }

    private static PlayerAvatar? FindAvatar(List<PlayerAvatar>? avatars, int actor, int? requiredAvatarId = null)
    {
        if (avatars == null)
            return null;

        foreach (var avatar in avatars)
        {
            if (!avatar || (requiredAvatarId.HasValue && avatar.GetInstanceID() != requiredAvatarId.Value))
                continue;

            if (actor == 0 || (avatar.photonView && avatar.photonView.OwnerActorNr == actor))
                return avatar;
        }
        return null;
    }

    internal static (float? Distance, int? Ping) ReadDistanceAndPing(Player? player)
    {
        if (player == null)
            return (0f, null);

        if (player.IsLocal)
        {
            int ping = PhotonNetwork.GetPing();
            return (0f, ping > 0 ? ping : null);
        }

        if (player.IsInactive || !GameDirector.instance)
            return (null, null);

        var avatar = FindAvatar(SemiFunc.PlayerGetAll(), player.ActorNumber);
        var local = SemiFunc.PlayerAvatarLocal();
        float? distance = null;
        if (HasDistancePosition(avatar) && HasDistancePosition(local))
        {
            float meters = Vector3.Distance(local!.transform.position, avatar!.transform.position);
            if (float.IsFinite(meters))
                distance = meters;
        }
        return (distance, ReadPing(avatar));
    }

    private static bool HasDistancePosition(PlayerAvatar? avatar) =>
        avatar && Spawned?.GetValue(avatar) is true && GetLife(avatar) == PlayerLife.Alive;

    private static int? ReadPing(PlayerAvatar? avatar) =>
        avatar && PlayerPing?.GetValue(avatar) is int ms && ms > 0 ? ms : null;

    private static PlayerSummary Summarize(int actor, PlayerAvatar? avatar, string name, bool isHost, bool inRound,
        string? accountId = null)
    {
        var life = GetLife(avatar);
        int? ping = actor > 0 ? ReadPing(avatar) : null;
        var hp = RunManager.instance && !SemiFunc.RunIsLobbyMenu() ? TryReadHealth(avatar) : null;
        bool appearing = inRound && life == PlayerLife.Dead && IsDeathHeadAppearing(avatar!);
        bool canRevive = inRound && life == PlayerLife.Dead && !appearing;
        bool seen = canRevive && DeathHead?.GetValue(avatar) is PlayerDeathHead head && HeadSeen?.GetValue(head) is true;
        return new PlayerSummary(actor, avatar ? avatar.GetInstanceID() : 0, name, isHost, life, canRevive, seen,
            appearing, ping, hp, accountId);
    }

    private static bool IsDeathHeadAppearing(PlayerAvatar avatar) =>
        DeathHead?.GetValue(avatar) is PlayerDeathHead head && HeadAppearance?.GetValue(head) is float time && time > 0f;

    internal static PlayerDeathHead? GetDeathHead(PlayerAvatar avatar) =>
        DeathHead?.GetValue(avatar) is PlayerDeathHead head && head ? head : null;

    internal static bool IsDisabled(PlayerAvatar avatar) => Disabled?.GetValue(avatar) is true;

    internal static (int Current, int Max)? TryReadHealth(PlayerAvatar? avatar)
    {
        if (!avatar || !avatar.playerHealth || HealthSet?.GetValue(avatar.playerHealth) is not true
            || Health?.GetValue(avatar.playerHealth) is not int current
            || MaxHealth?.GetValue(avatar.playerHealth) is not int maximum || maximum <= 0)
            return null;
        return (current, maximum);
    }

    internal static PlayerLife GetLife(PlayerAvatar? avatar)
    {
        if (!avatar || DeadSet?.GetValue(avatar) is not bool dead
            || Disabled?.GetValue(avatar) is not bool disabled)
            return PlayerLife.Unknown;
        if (!dead)
            return disabled ? PlayerLife.Unknown : PlayerLife.Alive;

        return disabled && DeathHead?.GetValue(avatar) is PlayerDeathHead head && head
            ? PlayerLife.Dead
            : PlayerLife.Dying;
    }
}
