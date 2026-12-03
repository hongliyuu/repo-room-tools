using System.Collections.Generic;
using HarmonyLib;
using Photon.Realtime;
using UnityEngine;

namespace RoomTools.Game;

internal sealed class LoadingStatus
{
    internal enum Stage { Pending, Avatar, Rooms, Enemies, Ready, LocalReady, Intro }
    private static readonly string[] StageKeys =
        { "loadPending", "loadAvatar", "loadRooms", "loadEnemies", "loadReady", "loadLocalReady", "midRunAwaitIntro" };
    internal const int DelayedAfterSeconds = 20;
    private const float KickTimeout = 5f;
    internal static readonly System.Reflection.FieldInfo? AvatarsReady =
        AccessTools.Field(typeof(NetworkManager), "instantiatedPlayerAvatarsList");
    internal static readonly System.Reflection.FieldInfo? Modules =
        AccessTools.Field(typeof(LevelGenerator), "ModulesReadyPlayerList");
    private static readonly System.Reflection.FieldInfo? Enemies =
        AccessTools.Field(typeof(LevelGenerator), "EnemyReadyPlayerList");
    internal static readonly System.Reflection.FieldInfo? Spawn =
        AccessTools.Field(typeof(LevelGenerator), "SpawnedReadyPlayerList");
    private static readonly System.Reflection.FieldInfo? SpawnImpulse =
        AccessTools.Field(typeof(PlayerAvatar), "spawnImpulse");

    internal sealed class Entry
    {
        internal Player Player { get; }
        internal float Started { get; }
        internal float StageStarted;
        internal Stage Phase;
        internal string StageKey => StageKeys[(int)Phase];
        internal int Seconds;
        internal bool AvatarFound;
        internal bool AnimationDone;
        internal bool Ready => Phase is Stage.Ready or Stage.LocalReady;
        internal bool ReportedDelay;
        internal string KickStatus = "";

        internal Entry(Player player, float started)
        {
            Player = player;
            Started = StageStarted = started;
        }
    }

    private readonly Dictionary<int, Entry> players = new();
    private readonly List<int> departed = new();
    private readonly List<(Room Room, Player Target, Entry? Loading, float Sent, string Stage, int Wait)> kicks = new();
    private Room? observedRoom;
    private LevelGenerator? generator;
    private bool rosterIsHost;
    internal RoomActivity? Activity { private get; set; }
    internal List<Entry> Roster { get; } = new();
    internal int ReadyCount { get; private set; }
    internal bool HasHostProgress { get; private set; }
    internal bool CanShow => Roster.Count > 0 && generator && generator == ActiveGenerator()
        && ReferenceEquals(observedRoom, RoomControls.CurrentRoom)
        && (RoomControls.HostRoom == null || Roster.Count > ReadyCount);

    internal static LevelGenerator? ActiveGenerator()
    {
        var level = LevelGenerator.Instance;
        return level && RunManager.instance && !SemiFunc.MenuLevel() && GameDirector.instance
            && GameDirector.instance.currentState is GameDirector.gameState.Load or GameDirector.gameState.Start ? level : null;
    }

    // 根据原版加载确认推断阶段。客机拿到完整的房主进度后，用它替换本地推断。
    internal void Refresh(float now, IReadOnlyDictionary<int, (Stage Phase, int Seconds)>? hostProgress = null)
    {
        var room = RoomControls.CurrentRoom;
        bool isHost = RoomControls.HostRoom != null;
        RefreshKicks(now);
        var current = ActiveGenerator();
        if (!ReferenceEquals(room, observedRoom))
        {
            ResetLoading();
            observedRoom = room;
        }

        if (room != null && generator)
        {
            foreach (var pair in players)
            {
                var entry = pair.Value;
                if (ReferenceEquals(room.GetPlayer(pair.Key, false), entry.Player))
                    continue;

                if (isHost && !entry.Ready && entry.KickStatus != "loadKickLeft")
                    Activity?.Add("activityLoadInterrupted", entry.Player.NickName, PlayerBans.Account(entry.Player),
                        stage: entry.StageKey, seconds: Mathf.FloorToInt(now - entry.Started));
                departed.Add(pair.Key);
            }
            foreach (int actor in departed)
                players.Remove(actor);
            departed.Clear();
        }

        if (generator != current)
        {
            ResetLoading();
            generator = current;
        }
        Roster.Clear();
        ReadyCount = 0;
        HasHostProgress = false;
        if (room == null || !current)
            return;

        rosterIsHost = isHost;
        var network = NetworkManager.instance;
        var avatars = isHost && network ? AvatarsReady?.GetValue(network) as List<Player> : null;
        var modules = Modules?.GetValue(current) as List<Player>;
        var enemies = Enemies?.GetValue(current) as List<Player>;
        var spawn = isHost ? Spawn?.GetValue(current) as List<Player> : null;
        var local = isHost ? null : SemiFunc.PlayerAvatarLocal();
        bool intro = GameDirector.instance.currentState == GameDirector.gameState.Start;
        HashSet<int>? introReady = null;
        if (intro)
        {
            introReady = new HashSet<int>();
            foreach (var avatar in SemiFunc.PlayerGetAll())
                if (avatar && avatar.photonView && LateJoinIntro.OwnAnimationCompleted(avatar))
                    introReady.Add(avatar.photonView.OwnerActorNr);
        }
        // 本地角色向房主发出生成确认后会清除此标记，可据此判断本地是否已就绪。
        bool localSpawned = local && SpawnImpulse?.GetValue(local) is false;
        foreach (var player in room.Players.Values)
        {
            if (player.IsInactive)
                continue;
            if (!players.TryGetValue(player.ActorNumber, out var entry) || !ReferenceEquals(entry.Player, player))
                players[player.ActorNumber] = entry = new Entry(player, now);
            var avatar = SemiFunc.PlayerAvatarGetFromPhotonPlayer(player);
            entry.AvatarFound = avatar;
            entry.AnimationDone = avatar && LateJoinIntro.OwnAnimationCompleted(avatar);
            var phase = introReady != null ? (introReady.Contains(player.ActorNumber) ? Stage.Ready : Stage.Intro)
                : spawn?.Contains(player) == true ? Stage.Ready
                : player.IsLocal && localSpawned ? Stage.LocalReady
                : enemies?.Contains(player) == true ? Stage.Enemies
                : modules?.Contains(player) == true ? Stage.Rooms
                : avatars?.Contains(player) == true ? Stage.Avatar
                : Stage.Pending;
            if (entry.Phase != phase)
            {
                entry.Phase = phase;
                entry.StageStarted = now;
            }
            entry.Seconds = Mathf.FloorToInt(now - entry.StageStarted);
            Roster.Add(entry);
            if (entry.Ready)
            {
                ReadyCount++;
                continue;
            }

            if (isHost && !entry.ReportedDelay && entry.Seconds >= DelayedAfterSeconds)
            {
                entry.ReportedDelay = true;
                Activity?.Add("activityLoadDelay", player.NickName, PlayerBans.Account(player),
                    stage: entry.StageKey, seconds: entry.Seconds);
            }
        }

        if (!isHost && hostProgress != null && Roster.TrueForAll(entry => hostProgress.ContainsKey(entry.Player.ActorNumber)))
        {
            HasHostProgress = true;
            ReadyCount = 0;
            foreach (var entry in Roster)
            {
                (entry.Phase, entry.Seconds) = hostProgress[entry.Player.ActorNumber];
                if (entry.Ready)
                    ReadyCount++;
            }
        }
        Roster.Sort(ComparePlayers);
    }

    // 按玩家编号、阶段和耗时打包当前关卡的进度，供房间状态同步使用。
    internal int[] ReadHostProgress(LevelGenerator level)
    {
        if (!rosterIsHost || !ReferenceEquals(observedRoom, RoomControls.HostRoom)
            || !ReferenceEquals(level, generator) || Roster.Count == 0)
            return System.Array.Empty<int>();
        var values = new int[Roster.Count * 3];
        for (int i = 0; i < Roster.Count; i++)
        {
            var entry = Roster[i];
            values[i * 3] = entry.Player.ActorNumber;
            values[i * 3 + 1] = (int)entry.Phase;
            values[i * 3 + 2] = entry.Seconds;
        }
        return values;
    }

    private static int ComparePlayers(Entry first, Entry second)
    {
        int identity = CompareIdentity(first.Player, second.Player);
        if (identity != 0)
            return identity;
        int started = first.Started.CompareTo(second.Started);
        return started != 0 ? started : first.Player.ActorNumber.CompareTo(second.Player.ActorNumber);
    }

    internal static int CompareIdentity(Player first, Player second)
    {
        int host = second.IsMasterClient.CompareTo(first.IsMasterClient);
        return host != 0 ? host : second.IsLocal.CompareTo(first.IsLocal);
    }

    internal bool IsKickPending(Player player) =>
        kicks.Exists(kick => ReferenceEquals(kick.Target, player));

    // 确认期间加载阶段可能变化，以当前房主权限和同一个 Photon 玩家为准。
    internal bool TryKick(Room room, Player player, Entry? entry, float now)
    {
        RefreshKicks(now);
        if (!ReferenceEquals(room, RoomControls.HostRoom) || IsKickPending(player)
            || (entry != null && !ReferenceEquals(entry.Player, player))
            || !PlayerRoster.TryKick(player))
            return false;

        kicks.Add((room, player, entry, now, entry?.StageKey ?? "", entry?.Seconds ?? 0));
        return true;
    }

    private void RefreshKicks(float now)
    {
        for (int index = kicks.Count - 1; index >= 0; index--)
        {
            var (room, player, entry, sent, stage, wait) = kicks[index];
            bool sameRoom = ReferenceEquals(room, RoomControls.CurrentRoom);
            bool left = sameRoom && !ReferenceEquals(room.GetPlayer(player.ActorNumber, false), player);
            if (sameRoom && !left && now - sent < KickTimeout)
                continue;

            string result = left ? "loadKickLeft" : "loadKickUnconfirmed";
            if (entry != null)
                entry.KickStatus = result;
            Activity?.Add(entry != null ? "activityLoadKick" : "activityKick", player.NickName, PlayerBans.Account(player),
                result: result, stage: stage, seconds: wait);
            kicks.RemoveAt(index);
        }
    }

    private void ResetLoading()
    {
        generator = null;
        players.Clear();
        Roster.Clear();
        ReadyCount = 0;
        HasHostProgress = false;
        rosterIsHost = false;
    }
}
