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
        internal TeamTruckLanding(Vector3 origin) => Candidates = ScenePlacement.TruckCandidates(origin).ToArray();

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

}
