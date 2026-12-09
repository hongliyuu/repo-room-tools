using System;
using System.Collections.Generic;
using HarmonyLib;
using Photon.Realtime;
using UnityEngine;

namespace RoomTools.Game;

internal sealed partial class LoadingStatus
{
    internal enum Stage { Pending, Avatar, Rooms, Enemies, Ready, LocalReady, Intro }
    private static readonly string[] StageKeys =
        { "loadPending", "loadAvatar", "loadRooms", "loadEnemies", "loadReady", "loadLocalReady", "midRunAwaitIntro" };
    internal const int DelayedAfterSeconds = 20;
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
        internal Stage ObservedPhase;
        internal Stage Phase;
        internal string StageKey => StageKeys[(int)Phase];
        internal int Seconds;
        internal bool Ready => Phase is Stage.Ready or Stage.LocalReady;
        internal bool ReportedDelay;
        internal bool LoggedStageDelay;
        internal bool SuspectedBottleneck;
        internal string KickStatus = "";

        internal Entry(Player player, float started, Stage phase)
        {
            Player = player;
            Started = StageStarted = started;
            ObservedPhase = phase;
        }
    }

    private readonly Dictionary<int, Entry> players = new();
    private readonly List<int> departed = new();
    private Room? observedRoom;
    private LevelGenerator? generator;
    private bool rosterIsHost;
    internal RoomActivity? Activity { private get; set; }
    internal List<Entry> Roster { get; } = new();
    internal int ReadyCount { get; private set; }
    internal bool HasHostProgress { get; private set; }
    // 有生成器进度才按阶段列表展示；没有进度时面板退化为房间成员列表。
    internal bool HasProgress => Roster.Count > 0;

    // 加载期间即使全员就绪也继续显示最后一次状态，等 LevelGenerator 真正离开加载阶段再收起。
    internal bool CanShow => ReadPanelBlockers(RoomControls.CurrentRoom) == PanelBlocker.None
        || (Roster.Count == 0 && RoomControls.CurrentRoom != null && LoadingScreenVisible());

    // 原版加载屏激活期间，关卡生成器常常还没建好，此时仍要保留面板位置。
    internal static bool LoadingScreenVisible()
    {
        var ui = LoadingUI.instance;
        return ui && ui.gameObject.activeInHierarchy && RunManager.instance && !SemiFunc.MenuLevel();
    }

    internal static LevelGenerator? ActiveGenerator()
    {
        var level = LevelGenerator.Instance;
        return level && RunManager.instance && !SemiFunc.MenuLevel() && GameDirector.instance
            && GameDirector.instance.currentState is GameDirector.gameState.Load or GameDirector.gameState.Start ? level : null;
    }

    // 根据原版加载确认推断阶段。客机拿到完整的房主进度后，用它替换本地推断。
    internal void Refresh(float now, IReadOnlyDictionary<int, (Stage Phase, int Seconds)>? hostProgress, Action<string>? logPerformance)
    {
        var room = RoomControls.CurrentRoom;
        bool isHost = RoomControls.HostRoom != null;
        if (!isHost)
            logPerformance = null;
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
        {
            UpdateBottlenecks(false, logPerformance);
            return;
        }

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
            var phase = introReady != null ? (introReady.Contains(player.ActorNumber) ? Stage.Ready : Stage.Intro)
                : spawn?.Contains(player) == true ? Stage.Ready
                : player.IsLocal && localSpawned ? Stage.LocalReady
                : enemies?.Contains(player) == true ? Stage.Enemies
                : modules?.Contains(player) == true ? Stage.Rooms
                : avatars?.Contains(player) == true ? Stage.Avatar
                : Stage.Pending;
            if (!players.TryGetValue(player.ActorNumber, out var entry) || !ReferenceEquals(entry.Player, player))
                players[player.ActorNumber] = entry = new Entry(player, now, phase);
            else if (entry.ObservedPhase != phase)
            {
                logPerformance?.Invoke($"[Loading Perf] event=stage actor={player.ActorNumber} from={entry.ObservedPhase} to={phase} stageSeconds={Mathf.FloorToInt(now - entry.StageStarted)} totalSeconds={Mathf.FloorToInt(now - entry.Started)}");
                entry.ObservedPhase = phase;
                entry.StageStarted = now;
                entry.LoggedStageDelay = false;
            }
            entry.Phase = phase;
            entry.Seconds = Mathf.FloorToInt(now - entry.StageStarted);
            Roster.Add(entry);
            if (entry.Ready)
            {
                ReadyCount++;
                continue;
            }

            if (entry.Seconds < DelayedAfterSeconds)
                continue;
            if (logPerformance != null && !entry.LoggedStageDelay)
            {
                entry.LoggedStageDelay = true;
                logPerformance($"[Loading Perf] event=delay actor={player.ActorNumber} stage={phase} stageSeconds={entry.Seconds} totalSeconds={Mathf.FloorToInt(now - entry.Started)}");
            }
            if (isHost && !entry.ReportedDelay)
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
        UpdateBottlenecks(isHost || HasHostProgress, logPerformance);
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
