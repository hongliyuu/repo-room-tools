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

    private static (Vector3 Position, Quaternion Rotation)? FindRevivalDestination(PlayerAvatar avatar, RevivalLocation location)
    {
        if (location == RevivalLocation.DeathHead)
            return null;

        if (location == RevivalLocation.Truck)
            return FindArrivalTruckSpawn(avatar);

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
