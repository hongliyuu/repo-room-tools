using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using BepInEx.Logging;
using ExitGames.Client.Photon;
using HarmonyLib;
using Photon.Pun;
using Photon.Realtime;
using Steamworks;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RoomTools.Game;

internal sealed partial class LateJoining
{
    private sealed class Arrival
    {
        internal readonly Player Player;
        internal readonly LevelGenerator Scene;
        internal readonly float Started;
        internal PlayerAvatar? Avatar;
        internal string Stage = "midRunAwaitAvatar";
        internal bool ReportedDelay;
        internal bool AwaitingIdentity;
        internal bool SpawnSent;
        internal bool PreparationFailed;
        internal bool WorldSynced;
        internal bool UpgradesSynced;
        internal float? SceneStartSentAt;
        internal bool GameplayConfirmed;
        internal int IntroSends;
        internal float LastWaitLog;
        internal bool VoiceLinked;
        internal float LastRetryAt;
        internal float LastIntroSentAt;

        internal Arrival(Player player, LevelGenerator scene, float started)
        {
            Player = player;
            Scene = scene;
            Started = started;
        }
    }

    private sealed class VoiceFollowup
    {
        internal readonly Player Player;
        internal readonly LevelGenerator Scene;
        internal readonly PlayerAvatar? Avatar;
        internal readonly float Started;
        internal int Step;

        internal VoiceFollowup(Player player, LevelGenerator scene, PlayerAvatar? avatar, float started)
        {
            Player = player;
            Scene = scene;
            Avatar = avatar;
            Started = started;
        }
    }
}
