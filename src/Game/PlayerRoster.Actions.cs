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

internal static partial class PlayerRoster
{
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
                if (!ScenePlacement.TryLandingFloor(probe, terrain, 0.7f, out var floor))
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

            foreach (var candidate in ScenePlacement.NearbyCandidates(origin, rotation, 0.8f, 2.6f)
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
        foreach (var candidate in ScenePlacement.NearbyCandidates(origin, rotation, 0.8f, 2.6f).Prepend(origin))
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
        if (!ScenePlacement.TryLandingFloor(candidate, terrain, 0.7f, out var floor))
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
        foreach (var candidate in ScenePlacement.NearbyCandidates(origin, rotation, 0.85f, radius))
        {
            if (!ScenePlacement.TryLandingFloor(candidate, terrain, 0.7f, out var floor))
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

}
