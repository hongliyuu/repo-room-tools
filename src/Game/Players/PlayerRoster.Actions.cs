using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ExitGames.Client.Photon;
using HarmonyLib;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;

namespace RoomTools.Game;

internal static partial class PlayerRoster
{
    // 先确认目标和落点，再执行原版复活、同步位置并按最大生命值百分比补血。
    private static void MoveAvatar(PlayerAvatar avatar, Vector3 position, Quaternion rotation, bool moveTumble)
    {
        bool local = PlayerController.instance && PlayerController.instance.playerAvatarScript == avatar;
        // 原版 SpawnRPC 只接受房主。客机移动自己时直接写本地刚体，位置随后由属主序列化广播。
        if (!local)
            avatar.Spawn(position, rotation, false);

        if (local && PlayerController.instance)
        {
            var controller = PlayerController.instance;
            if (controller.rb)
            {
                var body = controller.rb;
                body.position = position;
                body.rotation = rotation;
                if (!body.isKinematic)
                {
                    body.linearVelocity = Vector3.zero;
                    body.angularVelocity = Vector3.zero;
                }
            }
            controller.transform.SetPositionAndRotation(position, rotation);
        }
        avatar.transform.SetPositionAndRotation(position, rotation);
        if (moveTumble && Tumble?.GetValue(avatar) is PlayerTumble tumble && tumble
            && TumbleObject?.GetValue(tumble) is PhysGrabObject tumbleObject && tumbleObject)
            tumbleObject.Teleport(position, rotation);
    }

    internal static bool CanMove(PlayerSummary selected, Move action) =>
        TryGetMoveActors(selected, action, out _, out _, out _);

    // 全队回卡车不再排除已在卡车内的玩家；所有人都重新落位一次。
    internal static bool CanReturnToTruck(PlayerSummary selected) =>
        TryGetMoveActors(selected, Move.ToTruck, out _, out _, out _);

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
    // 只移动自己的入口不要求房主权限；队友位置由各自的属主客户端同步。
    private static bool CanMoveSelf => SceneItems.CanRead && CanReposition(SemiFunc.PlayerAvatarLocal());
    internal static bool CanMoveLocalPlayer => CanMoveSelf;

    internal static bool CanMoveSelfTo(PlayerSummary selected) =>
        CanMoveSelf && ResolveAvatar(selected) is { } target && target != SemiFunc.PlayerAvatarLocal()
        && CanReposition(target);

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
        if (!SemiFunc.RunIsLevel() || !RoundControls.IsListedLevelPoint(point) || !point.ramp)
            return "roundActionUnavailable";
        var mover = SemiFunc.PlayerAvatarLocal();
        if (!CanMoveSelf || !CanReposition(mover))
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
                if (!volume || !TryTruckLanding(mover, candidate, terrain, players, out var feet, volume,
                        destinations.Reserved, ignorePlayers: true))
                    continue;
                return LandInTruck(feet);
            }

            foreach (var candidate in ScenePlacement.NearbyCandidates(origin, rotation, 0.8f, 2.6f)
                .Prepend(origin))
            {
                if (!TryTruckLanding(mover, candidate, terrain, players, out var feet,
                        reserved: destinations.Reserved, ignorePlayers: true))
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
        List<PlayerAvatar> players, out Vector3 feet, Collider? truckVolume = null, List<Vector3>? reserved = null,
        bool ignorePlayers = false)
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
            || (!ignorePlayers && !CanStandAt(mover, landing, players)))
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
        var target = ResolveAvatar(selected);
        if (!target)
            return false;

        // 自己前往队友只改本地角色；拉到身边和送回卡车移动的是别人，仍需房主权限。
        if (action == Move.ToPlayer)
        {
            var local = SemiFunc.PlayerAvatarLocal();
            if (!local || local == target || !CanMoveSelf || !CanReposition(target))
                return false;
            mover = local;
            origin = TruckMovePosition(target);
            rotation = Quaternion.Euler(0, target.transform.eulerAngles.y, 0);
            return true;
        }

        if (!CanMovePlayers)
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

        var self = SemiFunc.PlayerAvatarLocal();
        if (self == target || !CanReposition(self) || !CanReposition(target))
            return false;
        mover = target!;
        origin = TruckMovePosition(self);
        rotation = Quaternion.Euler(0, self.transform.eulerAngles.y, 0);
        return true;
    }

    private static bool CanReposition(PlayerAvatar? avatar) => avatar && GetLife(avatar) == PlayerLife.Alive
        && Spawned?.GetValue(avatar) is true;

}
