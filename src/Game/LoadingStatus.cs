using System.Collections.Generic;
using HarmonyLib;
using Photon.Realtime;
using UnityEngine;

namespace RoomTools.Game;

internal sealed class LoadingStatus
{
    internal const int DelayedAfterSeconds = 20;
    internal static readonly System.Reflection.FieldInfo? Modules =
        AccessTools.Field(typeof(LevelGenerator), "ModulesReadyPlayerList");
    private static readonly System.Reflection.FieldInfo? Enemies =
        AccessTools.Field(typeof(LevelGenerator), "EnemyReadyPlayerList");
    internal static readonly System.Reflection.FieldInfo? Spawn =
        AccessTools.Field(typeof(LevelGenerator), "SpawnedReadyPlayerList");

    private Room? observedRoom;
    private LevelGenerator? generator;
    private float started;
    private readonly HashSet<Player> reportedDelays = new();
    internal RoomActivity? Activity { private get; set; }
    internal readonly List<(string Name, string Stage)> Players = new();
    internal int Seconds { get; private set; }
    internal int WaitingCount { get; private set; }
    internal bool Active => Players.Count != 0;
    internal (int Seconds, int WaitingCount, (string Name, string Stage)[] Players)? LastDelay { get; private set; }

    internal void Refresh(Room? room, float now)
    {
        if (room != observedRoom)
        {
            observedRoom = room;
            generator = null;
            LastDelay = null;
        }
        Players.Clear();
        WaitingCount = 0;
        var current = LevelGenerator.Instance;
        if (room == null || !current || current.Generated)
        {
            generator = null;
            Seconds = 0;
            return;
        }

        if (current != generator)
        {
            generator = current;
            started = now;
            reportedDelays.Clear();
        }
        Seconds = Mathf.FloorToInt(now - started);
        var modules = Modules?.GetValue(current) as List<Player>;
        var enemies = Enemies?.GetValue(current) as List<Player>;
        var spawn = Spawn?.GetValue(current) as List<Player>;
        foreach (var player in room.Players.Values)
        {
            if (player.IsInactive)
                continue;
            var stage = spawn?.Contains(player) == true ? "loadReady"
                : enemies?.Contains(player) == true ? "loadEnemies"
                : modules?.Contains(player) == true ? "loadRooms" : "loadPending";
            Players.Add((player.NickName, stage));
            if (stage != "loadReady")
            {
                WaitingCount++;
                if (Seconds >= DelayedAfterSeconds && reportedDelays.Add(player))
                    Activity?.Add("activityLoadDelay", player.NickName, PlayerBans.Account(player), stage: stage, seconds: Seconds);
            }
        }

        if (Seconds >= DelayedAfterSeconds && WaitingCount != 0)
            LastDelay = (Seconds, WaitingCount, Players.ToArray());
    }
}
