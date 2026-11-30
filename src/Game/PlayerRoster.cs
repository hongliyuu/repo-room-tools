using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Photon.Pun;
using RoomTools.Features.Players;
using UnityEngine;

namespace RoomTools.Game;

internal static class PlayerRoster
{
    private static readonly FieldInfo? DeadSet = AccessTools.Field(typeof(PlayerAvatar), "deadSet");
    private static readonly FieldInfo? Disabled = AccessTools.Field(typeof(PlayerAvatar), "isDisabled");
    private static readonly FieldInfo? DeathHead = AccessTools.Field(typeof(PlayerAvatar), "playerDeathHead");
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
    private static readonly FieldInfo? TumbleObject = AccessTools.Field(typeof(PlayerTumble), "physGrabObject");

    internal static void ReadInto(List<PlayerSummary> players)
    {
        players.Clear();
        if (!GameManager.instance)
            return;

        var avatars = GameDirector.instance ? SemiFunc.PlayerGetAll() : null;
        bool canRevive = RoundControls.CanReviveInLevel;
        if (GameManager.Multiplayer())
        {
            if (!PhotonNetwork.InRoom)
                return;

            foreach (var player in PhotonNetwork.PlayerList)
            {
                if (!player.IsInactive)
                {
                    int actor = player.ActorNumber;
                    players.Add(Summarize(actor, FindAvatar(avatars, actor), player.NickName, player.IsMasterClient, canRevive));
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
        // The game's RpcTarget.All dispatch also runs the revival on the host immediately.
        if (GetLife(avatar) != PlayerLife.Alive)
            return ReviveResult.Unconfirmed;

        // Use the native positioning RPC after revival so the owner and spectators share the new position.
        if (destination is { } target)
        {
            avatar.Spawn(target.Position, target.Rotation, false);
            if (PlayerController.instance && PlayerController.instance.playerAvatarScript == avatar && PlayerController.instance.rb)
            {
                var body = PlayerController.instance.rb;
                body.position = target.Position;
                body.rotation = target.Rotation;
                if (!body.isKinematic)
                {
                    body.linearVelocity = Vector3.zero;
                    body.angularVelocity = Vector3.zero;
                }
            }
            if (Tumble?.GetValue(avatar) is PlayerTumble tumble && tumble
                && TumbleObject?.GetValue(tumble) is PhysGrabObject tumbleObject && tumbleObject)
                tumbleObject.Teleport(target.Position, target.Rotation);
        }

        // The vanilla endpoint gives 1 HP to the owner. Apply the remaining amount through its regular heal RPC.
        if (targetHealth > 1 && avatar.playerHealth)
            avatar.playerHealth.HealOther(targetHealth - 1, false);
        return ReviveResult.Revived;
    }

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
        if (!GameManager.instance || !SemiFunc.IsMasterClientOrSingleplayer() || !IsActiveRound())
            return false;

        var avatar = ResolveAvatar(selected);
        if (!avatar || GetLife(avatar) != PlayerLife.Alive || TryReadHealth(avatar) is not { } hp || hp.Current >= hp.Max)
            return false;

        avatar.playerHealth.HealOther(hp.Max, true);
        return true;
    }

    internal static bool CanKick(PlayerSummary selected) => selected.ActorNumber > 0 && !selected.IsHost
        && NetworkManager.instance && RoomControls.HostRoom?.GetPlayer(selected.ActorNumber, false)
            is { IsInactive: false, IsMasterClient: false };

    internal static bool TryKick(PlayerSummary selected)
    {
        if (!CanKick(selected))
            return false;

        var player = RoomControls.HostRoom?.GetPlayer(selected.ActorNumber, false);
        if (player == null)
            return false;

        NetworkManager.instance.KickPlayer(player);
        return true;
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
        if (multiplayer && PhotonNetwork.CurrentRoom?.GetPlayer(selected.ActorNumber, false)
            is not { IsInactive: false })
            return null;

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

    private static PlayerSummary Summarize(int actor, PlayerAvatar? avatar, string name, bool isHost, bool inRound)
    {
        var life = GetLife(avatar);
        int? ping = actor > 0 && avatar && PlayerPing?.GetValue(avatar) is int ms && ms > 0 ? ms : null;
        var hp = RunManager.instance && !SemiFunc.RunIsLobbyMenu() ? TryReadHealth(avatar) : null;
        bool appearing = inRound && life == PlayerLife.Dead && IsDeathHeadAppearing(avatar!);
        bool canRevive = inRound && life == PlayerLife.Dead && !appearing;
        bool seen = canRevive && DeathHead?.GetValue(avatar) is PlayerDeathHead head && HeadSeen?.GetValue(head) is true;
        return new PlayerSummary(actor, avatar ? avatar.GetInstanceID() : 0, name, isHost, life, canRevive, seen, appearing, ping, hp);
    }

    private static bool IsDeathHeadAppearing(PlayerAvatar avatar) =>
        DeathHead?.GetValue(avatar) is PlayerDeathHead head && HeadAppearance?.GetValue(head) is float time && time > 0f;

    internal static PlayerDeathHead? GetDeathHead(PlayerAvatar avatar) =>
        DeathHead?.GetValue(avatar) is PlayerDeathHead head && head ? head : null;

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
