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

internal sealed class LateJoining
{
    private const string PreparedSceneKey = "hongliyuu.roomtools.latejoining.scene";
    private const int PreparedSceneVersion = 3;
    private const float OutroJoinTimeout = 30f;
    internal const string GameplayUnconfirmedStage = "midRunAwaitRejoin";
    internal enum Stage
    {
        Shop,
        Truck,
        Level
    }

    private static readonly MethodInfo? HandoffActive =
        AccessTools.PropertyGetter(typeof(RunManager), "SceneHandoffActive");
    private static readonly FieldInfo? Restarting = AccessTools.Field(typeof(RunManager), "restarting");
    private static readonly FieldInfo? RestartingDone = AccessTools.Field(typeof(RunManager), "restartingDone");
    private static readonly FieldInfo? OutroDone = AccessTools.Field(typeof(PlayerAvatar), "outroDone");
    private static readonly FieldInfo? Spawned = AccessTools.Field(typeof(PlayerAvatar), "spawned");
    private static readonly FieldInfo? PlayerInput = AccessTools.Field(typeof(PlayerAvatar), "InputDirectionRaw");
    private static readonly FieldInfo? ItemValue = AccessTools.Field(typeof(ItemAttributes), "value");
    private static readonly FieldInfo? ShoppingNames = AccessTools.Field(typeof(ShopManager), "shoppingListItemNames");
    private static readonly FieldInfo? ShoppingValues = AccessTools.Field(typeof(ShopManager), "shoppingListItemValues");
    private static readonly FieldInfo? RunNetwork = AccessTools.Field(typeof(RunManager), "runManagerPUN");
    private static readonly MethodInfo? SupportsCacheCleanup =
        AccessTools.DeclaredMethod(typeof(PhotonNetwork), "PersistentObjectsSupported");
    private static readonly FieldInfo? CachePersistenceKey = AccessTools.Field(typeof(PhotonNetwork), "keyByteNine");

    private readonly ManualLogSource logger;
    private readonly ConfigEntry<bool> enabled;
    private readonly Dictionary<Stage, ConfigEntry<bool>> allowedStages = new();
    private readonly List<Arrival> arrivals = new();
    private readonly List<VoiceFollowup> voiceFollowups = new();
    private readonly List<PlayerAvatar> spawnPlayers = new(1);
    private Room? room;
    private LevelGenerator? admissionScene;
    private LevelGenerator? sceneWithDeferredCompletion;
    private LevelGenerator? restoredScene;
    private LevelGenerator? closingScene;
    private Level? cachedLevel;
    private Scene sourceScene;
    private bool cachePreparationFailed;
    private int prefabCacheView;
    private bool managesAccess;
    private float? outroStartedAt;
    private float closingStartedAt;
    private bool reportedOutroDelay;
    private float nextAccessAttempt;
    private string? lastAccessError;

    internal static LateJoining? Instance { get; set; }
    internal bool Enabled => enabled.Value;
    internal bool? DisplayEnabled => RoomStateSync.Read(enabled);
    internal ConfigEntry<bool> PrefixPublicRoomName { get; }
    internal RoomActivity? Activity { private get; set; }
    internal List<(Player Player, string Stage, int Seconds)> Progress { get; } = new();

    internal LateJoining(ConfigFile config, ManualLogSource logger)
    {
        this.logger = logger;
        enabled = config.Bind("LateJoining", "Enabled", false, "Allow mid-run joining when hosting.");
        PrefixPublicRoomName = config.Bind("LateJoining", "ShowRoomNamePrefix", false,
            "Add the late-join prefix when creating a named public room.");
        foreach (Stage stage in Enum.GetValues(typeof(Stage)))
            allowedStages.Add(stage, config.Bind("LateJoining", stage.ToString(), true,
                $"Allow mid-run joining during {stage}."));
    }

    internal static bool CanConfigure(Room? current) => current != null && current == RoomControls.HostRoom
        && SteamClient.IsValid && RoomControls.GetSteamLobby(current) is { } lobby && lobby.IsOwnedBy(SteamClient.SteamId);

    internal static bool IsSupported => Instance != null && LateJoiningPatches.IsSupported && HandoffActive != null
        && LoadingStatus.AvatarsReady != null && Spawned != null && ItemValue != null
        && ShoppingNames != null && ShoppingValues != null && LoadingStatus.Modules != null && LoadingStatus.Spawn != null
        && RunNetwork != null && SupportsCacheCleanup != null && CachePersistenceKey != null
        && LateJoinVouch.IsSupported;

    internal bool Allows(Stage stage) => allowedStages[stage].Value;
    internal bool? DisplayAllows(Stage stage) => RoomStateSync.Read(allowedStages[stage]);

    private static Stage? GetStage(Level level)
    {
        if (SemiFunc.IsLevelArena(level))
            return null;
        if (level == RunManager.instance.levelLobby)
            return Stage.Truck;
        if (SemiFunc.IsLevelShop(level))
            return Stage.Shop;
        return SemiFunc.RunIsLevel(level) && RunManager.instance.levels.Contains(level) ? Stage.Level : null;
    }

    internal void SetEnabled(Room current, bool value)
    {
        RefreshRoom();
        if (!IsSupported || current != room)
            return;
        bool host = CanConfigure(current);
        if (!host && !RoomAdmins.CanAdminRequest)
            return;

        enabled.Value = value;
        if (host)
        {
            nextAccessAttempt = 0;
            RefreshAccess(Time.unscaledTime);
        }
        logger.LogInfo($"Late joining enabled={value}.");
    }

    // 总开关和支持状态同时约束界面的编辑入口与设置写入。
    internal bool CanSetStage(Room? current, Stage stage) => Enabled && IsSupported
        && (CanConfigure(current) || RoomAdmins.CanAdminRequest)
        && LateJoinLevelPatches.IsSupported
        && (stage != Stage.Level || LateJoinLevel.IsSupported);

    internal void SetStage(Room current, Stage stage, bool enabled)
    {
        RefreshRoom();
        if (current != room || !CanSetStage(current, stage))
            return;

        allowedStages[stage].Value = enabled;
        if (CanConfigure(current))
        {
            nextAccessAttempt = 0;
            RefreshAccess(Time.unscaledTime);
        }
        logger.LogInfo($"Late joining rule: {stage}={enabled}.");
    }

    private void RefreshRoom()
    {
        var current = RoomControls.HostRoom;
        if (room == current)
            return;

        room = current;
        admissionScene = null;
        sceneWithDeferredCompletion = null;
        restoredScene = null;
        closingScene = null;
        cachedLevel = null;
        sourceScene = default;
        cachePreparationFailed = false;
        prefabCacheView = 0;
        managesAccess = false;
        outroStartedAt = null;
        reportedOutroDelay = false;
        // 旧版商店和卡车没有缓存连接数据，只有已完整准备的场景可在热重载后继续接纳。
        if (current != null && AppDomain.CurrentDomain.GetData(PreparedSceneKey)
            is ValueTuple<Room, LevelGenerator, Level, Scene, int, int> saved && saved.Item6 == PreparedSceneVersion
            && saved.Item1 == current && saved.Item2 && saved.Item2 == LevelGenerator.Instance
            && saved.Item2.PhotonView && saved.Item2.PhotonView.ViewID == saved.Item5)
        {
            restoredScene = saved.Item2;
            cachedLevel = saved.Item3;
            sourceScene = saved.Item4;
            prefabCacheView = saved.Item5;
        }
        AppDomain.CurrentDomain.SetData(PreparedSceneKey, null);
        arrivals.Clear();
        voiceFollowups.Clear();
        Progress.Clear();
        lastAccessError = null;
        nextAccessAttempt = 0;
    }

    private static bool IsCurrentStage(LevelGenerator? scene)
    {
        var run = RunManager.instance;
        return run && GameDirector.instance && NetworkManager.instance && PunManager.instance
            && scene && scene == LevelGenerator.Instance && scene!.Generated && scene.isActiveAndEnabled
            && scene.gameObject.scene == SceneManager.GetActiveScene() && scene.Level
            && RoundControls.CanEdit && scene.Level == run.levelCurrent && HandoffActive?.Invoke(run, null) is false;
    }

    private bool HasPreparedScene(LevelGenerator scene) =>
        prefabCacheView != 0 && scene.Level == cachedLevel && scene.gameObject.scene != sourceScene
        && scene.PhotonView && scene.PhotonView.ViewID == prefabCacheView;

    // Steam 和 Photon 入口共用同一个关卡状态判断，满员由 Photon 负责拦截。
    private string? AccessBlockReason(Room current, LevelGenerator? scene)
    {
        var run = RunManager.instance;
        if (!run || !run.levelCurrent)
            return "midRunPreparingScene";
        if (SemiFunc.IsLevelArena(run.levelCurrent))
            return "midRunArenaExcluded";
        if ((scene && scene == closingScene) || HandoffActive?.Invoke(run, null) is true)
            return "midRunTransition";
        if (!Enabled)
            return "midRunDisabled";
        if (!IsSupported || !LateJoinLevelPatches.IsSupported)
            return "midRunAccessFailed";
        if (GetStage(run.levelCurrent) is not { } stage || !Allows(stage))
            return "midRunStageDisabled";
        if (!CanConfigure(current))
            return "midRunWaitingForHost";
        if ((stage == Stage.Level && !LateJoinLevel.IsSupported) || cachePreparationFailed)
            return "midRunAccessFailed";
        if (!IsCurrentStage(scene) || !HasPreparedScene(scene!) || !PhotonNetwork.AutomaticallySyncScene
            || !IsAdvertisedScene(current, scene!.gameObject.scene))
            return "midRunPreparingScene";
        if ((stage == Stage.Level && !LateJoinLevel.CanAdmit) || (stage == Stage.Shop && !ShopManager.instance))
            return "midRunPreparingScene";
        return null;
    }

    // 阶段开关、场景缓存和房间公告都就绪后，才开放中途加入。
    internal void RefreshAccess(float now, bool immediate = false)
    {
        RefreshRoom();
        var current = room;
        if (current == null || (!immediate && now < nextAccessAttempt))
            return;

        var scene = LevelGenerator.Instance;
        string? blocked = AccessBlockReason(current, scene);
        bool shouldOpen = blocked == null;
        if (shouldOpen && managesAccess && current.IsOpen && scene == admissionScene)
        {
            if (!string.IsNullOrWhiteSpace(RoomControls.PublicRoomName(current)))
                current.IsVisible = true;
            return;
        }

        // 接管时也要关闭旧房主留下的局内入口，避免新房主按旧场景缓存接纳新人。
        bool stableRun = RunManager.instance && RunManager.instance.levelCurrent && IsCurrentStage(scene)
            && !SemiFunc.RunIsLobbyMenu();
        if (!shouldOpen && !managesAccess && (!current.IsOpen || !stableRun))
            lastAccessError = null;
        else
            SetAccess(current, shouldOpen ? scene : null, now);

        // 手动应用人数时记录关闭原因所需的条件，避免每次轮询写日志。
        if (immediate && !current.IsOpen)
            logger.LogInfo($"Room remains closed after capacity change: players={current.PlayerCount}/{current.MaxPlayers}, "
                + $"state={blocked ?? lastAccessError ?? "none"}.");
    }

    private static bool IsAdvertisedScene(Room current, Scene scene) =>
        current.CustomProperties.TryGetValue("curScn", out var value)
        && (value is string name && scene.name == name || value is int index && scene.buildIndex == index);

    private void SetAccess(Room current, LevelGenerator? openScene, float now)
    {
        nextAccessAttempt = now + 1f;
        string? error = null;
        try
        {
            if (openScene)
            {
                if (!CanConfigure(current) || RoomControls.GetSteamLobby(current) is not { } lobby)
                {
                    if (managesAccess && current.IsOpen)
                        PhotonNetwork.SetRoomOpen(false);
                    error = "roomSteamUnavailable";
                }
                else if (!PhotonNetwork.IsConnectedAndReady || !DeferGenerationCompletion(openScene!))
                    error = "midRunAccessFailed";
                else if (!RoomControls.SetSteamJoinable(current, lobby, true))
                    error = "midRunAccessFailed";
                else
                {
                    if (admissionScene != openScene || !current.IsOpen)
                        logger.LogInfo($"Late joining opened: {GetStage(openScene!.Level)}, type={RoomControls.RoomTypeKey(current)}.");
                    managesAccess = true;
                    admissionScene = openScene;
                    if (!string.IsNullOrWhiteSpace(RoomControls.PublicRoomName(current)))
                        current.IsVisible = true;
                    if (!current.IsOpen)
                        PhotonNetwork.SetRoomOpen(true);
                }
            }
            else
            {
                if (current.IsOpen)
                    PhotonNetwork.SetRoomOpen(false);
                if (!string.IsNullOrWhiteSpace(RoomControls.PublicRoomName(current)))
                    current.IsVisible = false;
                if (CanConfigure(current) && RoomControls.GetSteamLobby(current) is { } lobby
                    && RoomControls.SetSteamJoinable(current, lobby, false))
                {
                    managesAccess = false;
                    admissionScene = null;
                }
                else
                    error = "midRunAccessFailed";
            }
        }
        catch (Exception exception)
        {
            if (lastAccessError == null)
                logger.LogWarning($"Could not set late joining open={openScene != null}: {exception}");
            error = "midRunAccessFailed";
        }

        if (error != lastAccessError && error != null)
            logger.LogWarning($"Late joining access update failed: open={openScene != null}, state={error}.");
        lastAccessError = error;
    }

    private bool DeferGenerationCompletion(LevelGenerator scene)
    {
        if (sceneWithDeferredCompletion == scene)
            return true;

        // A cached GenerateDone can stop a vanilla client from sending its spawn confirmation.
        var view = scene.PhotonView;
        if (!view || view.ViewID == 0 || !PhotonNetwork.RemoveBufferedRPCs(
            view.ViewID, "GenerateDone", new[] { PhotonNetwork.LocalPlayer.ActorNumber }))
            return false;

        sceneWithDeferredCompletion = scene;
        // 热重载前可能已有客机收到 GenerateDone，补发所有在场角色的原版确认。
        if (scene == restoredScene && LoadingStatus.Spawn?.GetValue(scene) is List<Player> ready)
        {
            foreach (var player in ready)
            {
                if (!player.IsLocal && !player.IsInactive && room?.GetPlayer(player.ActorNumber) == player)
                    LateJoinVouch.SendTo(player);
            }
        }
        restoredScene = null;
        return true;
    }

    internal RpcTarget BufferPrefabPreparation(PhotonView view, RpcTarget target)
    {
        if (!IsSupported || target != RpcTarget.Others || !view || view.ViewID == 0 || !cachedLevel
            || room != RoomControls.HostRoom || cachedLevel != RunManager.instance.levelCurrent
            || view.gameObject.scene == sourceScene)
            return target;

        prefabCacheView = view.ViewID;
        return RpcTarget.OthersBuffered;
    }

    // 商店和卡车也要依靠模块连接 RPC 增加客机的原版加载计数。
    internal bool CanBufferLevelGeometry(PhotonView view) => IsSupported && LateJoinLevelPatches.IsSupported && cachedLevel && RunManager.instance
        && room != null && room == RoomControls.HostRoom && cachedLevel == RunManager.instance.levelCurrent
        && view.gameObject.scene != sourceScene;

    private void Suspend()
    {
        if (room == null || room != RoomControls.HostRoom)
            return;

        if (managesAccess && (room.IsOpen || Time.unscaledTime >= nextAccessAttempt))
            SetAccess(room, null, Time.unscaledTime);
        if (prefabCacheView != 0 && PhotonNetwork.RemoveBufferedRPCs(
            prefabCacheView, "PrefabsLoadRPC", new[] { PhotonNetwork.LocalPlayer.ActorNumber }))
            prefabCacheView = 0;
    }

    internal void BeginTransition()
    {
        var scene = sceneWithDeferredCompletion;
        if (room == null || room != RoomControls.HostRoom || !scene || scene != LevelGenerator.Instance
            || scene == closingScene)
            return;

        closingScene = scene;
        closingStartedAt = Time.unscaledTime;
        // 保留旧缓存直到原版切场景，服务器可能已接纳尚未收到预加载事件的客机。
        if (managesAccess)
            SetAccess(room, null, closingStartedAt);
    }

    // 超时后只跳过本场仍未确认入场的后来者，正常队员继续走原版退场等待。
    internal bool CanSkipOutro(PlayerAvatar avatar, float now) => room != null && room == RoomControls.HostRoom
        && closingScene && closingScene == LevelGenerator.Instance
        && now - closingStartedAt >= OutroJoinTimeout && avatar && avatar.photonView
        && FindArrival(closingScene!, avatar.photonView.Owner) is { GameplayConfirmed: false } arrival
        && arrival.Avatar == avatar;

    // 新主人接管后旧房主的场景缓存不可用，先关闭旧入口并重新准备缓存，准备完成后再由 RefreshAccess 开放。
    internal void OnHostTakeover()
    {
        RefreshRoom();
        if (room == null)
            return;
        if (room.IsOpen && PhotonNetwork.InRoom && PhotonNetwork.IsMasterClient)
            PhotonNetwork.SetRoomOpen(false);
        PrepareSceneCache();
        RefreshAccess(Time.unscaledTime, true);
    }

    internal void PrepareSceneCache()
    {
        RefreshRoom();
        cachedLevel = null;
        cachePreparationFailed = false;
        var current = room;
        var run = RunManager.instance;
        if (!IsSupported || !LateJoinLevelPatches.IsSupported || current == null || !CanConfigure(current) || !run || !run.levelCurrent)
            return;

        // 在玩家生成前准备场景缓存，以便进关后再开启中途加入时仍能补发场景。
        if (GetStage(run.levelCurrent) is not { } stage
            || (stage == Stage.Level && !LateJoinLevel.IsSupported))
            return;

        cachePreparationFailed = true;
        try
        {
            if (current.IsOpen || SupportsCacheCleanup?.Invoke(null, null) is not true
                || CachePersistenceKey?.GetValue(null) is not byte key
                || RunNetwork?.GetValue(run) is not RunManagerPUN manager || !manager
                || !manager.TryGetComponent<PhotonView>(out var view) || view.ViewID == 0)
            {
                logger.LogWarning($"Late join scene cache unavailable for {run.levelCurrent.name}.");
                return;
            }

            // 按 PUN 的清理方式移除上一场景的事件，保留跨场景的语音对象。
            var filter = new Hashtable { [key] = false };
            var options = new RaiseEventOptions
            {
                CachingOption = EventCaching.RemoveFromRoomCache,
                Receivers = ReceiverGroup.MasterClient
            };
            if (!PhotonNetwork.RaiseEvent(0, filter, options, SendOptions.SendReliable))
                return;

            view.RPC("UpdateLevelRPC", RpcTarget.OthersBuffered, run.levelCurrent.name, run.levelsCompleted, false);
            sourceScene = SceneManager.GetActiveScene();
            cachedLevel = run.levelCurrent;
            cachePreparationFailed = false;
            logger.LogInfo($"Late join scene cache prepared: {cachedLevel.name}.");
        }
        catch (Exception error)
        {
            logger.LogWarning($"Could not prepare late joining for {run.levelCurrent.name}: {error}");
        }
    }

    internal void Dispose()
    {
        try
        {
            var current = LevelGenerator.Instance;
            if (room != null && room == RoomControls.HostRoom && current && current != closingScene
                && cachedLevel && HasPreparedScene(current))
            {
                AppDomain.CurrentDomain.SetData(PreparedSceneKey,
                    (room, current, cachedLevel, sourceScene, prefabCacheView, PreparedSceneVersion));
                if (managesAccess)
                    SetAccess(room, null, Time.unscaledTime);
            }
            else
            {
                Suspend();
            }
            var scene = sceneWithDeferredCompletion;
            if (room != null && room == RoomControls.HostRoom && scene && scene == LevelGenerator.Instance
                && scene!.PhotonView && scene.PhotonView.ViewID != 0)
                scene.PhotonView.RPC("GenerateDone", RpcTarget.OthersBuffered);
        }
        catch (Exception error)
        {
            logger.LogWarning($"Could not restore late joining state on unload: {error}");
        }
    }

    internal void Register(Player player)
    {
        // 接纳关闭前已被服务器收下的玩家，仍可能在关闭后收到入房回调。
        var scene = admissionScene ? admissionScene : sceneWithDeferredCompletion;
        if (room == null || room != RoomControls.HostRoom || !scene || scene != LevelGenerator.Instance
            || room.GetPlayer(player.ActorNumber) != player || player.IsLocal
            || PlayerBans.Instance?.IsBanned(player) == true
            || FindArrival(scene!, player) != null)
            return;

        arrivals.Add(new Arrival(player, scene!, Time.unscaledTime));
        logger.LogInfo($"Late join entered: actor={player.ActorNumber}, phase={RoomControls.PhaseKey()}.");
    }

    private Arrival? FindArrival(LevelGenerator scene, Player? player) =>
        arrivals.Find(entry => entry.Scene == scene && entry.Player == player);

    internal bool IsJoining(PlayerAvatar avatar) => avatar.photonView
        && arrivals.Exists(entry => entry.Player == avatar.photonView.Owner && entry.SceneStartSentAt == null);

    internal bool QueueSpawn(LevelGenerator scene, PlayerAvatar avatar)
    {
        if (room == null || room != RoomControls.HostRoom || !avatar.photonView
            || FindArrival(scene, avatar.photonView.Owner) is not { } arrival)
            return false;

        arrival.Avatar = avatar;
        return true;
    }

    internal List<PlayerAvatar> GetSpawnPlayers(GameDirector director) =>
        spawnPlayers.Count == 0 ? director.PlayerList : spawnPlayers;

    // 仅本轮单独补出生的正式关卡玩家优先使用卡车空位。
    internal bool UseTruckSpawn(PlayerAvatar avatar) => spawnPlayers.Contains(avatar)
        && LevelGenerator.Instance && GetStage(LevelGenerator.Instance.Level) == Stage.Level;

    // 根据游戏的角色、地图和生成确认推进加入阶段，并记录加载过久或中途离场。
    internal void RefreshProgress(float now)
    {
        RefreshRoom();
        RefreshVoiceFollowups(now);
        Progress.Clear();
        if (room == null || ShowOutroProgress(room, now) || arrivals.Count == 0)
            return;

        var network = NetworkManager.instance;
        var instantiated = network ? LoadingStatus.AvatarsReady?.GetValue(network) as List<Player> : null;
        var currentScene = LevelGenerator.Instance;
        var modules = currentScene ? LoadingStatus.Modules?.GetValue(currentScene) as List<Player> : null;
        var ready = currentScene ? LoadingStatus.Spawn?.GetValue(currentScene) as List<Player> : null;
        for (int i = arrivals.Count - 1; i >= 0; i--)
        {
            var arrival = arrivals[i];
            int seconds = Mathf.FloorToInt(now - arrival.Started);
            bool left = !ReferenceEquals(room.GetPlayer(arrival.Player.ActorNumber), arrival.Player) || arrival.Player.IsInactive;
            if (left
                || !arrival.Scene || arrival.Scene != currentScene || PlayerBans.Instance?.IsBanned(arrival.Player) == true)
            {
                if (left || seconds >= LoadingStatus.DelayedAfterSeconds)
                {
                    Activity?.Add("activityLoadInterrupted", arrival.Player.NickName, PlayerBans.Account(arrival.Player),
                        stage: arrival.Stage, seconds: seconds);
                }
                logger.LogInfo($"Late join interrupted: actor={arrival.Player.ActorNumber}, stage={arrival.Stage}, elapsed={seconds}s.");
                arrivals.RemoveAt(i);
                continue;
            }

            var avatar = arrival.Avatar;
            if (arrival.SceneStartSentAt is { } sentAt)
            {
                // 原版客机可能缺少历史角色的开场确认而停在加载画面，定时幂等补发。
                float interval = now - sentAt <= 10f ? 2f : now - sentAt <= 30f ? 5f : 15f;
                if (!arrival.GameplayConfirmed && now - arrival.LastIntroSentAt >= interval
                    && now - sentAt <= 180f)
                    SendIntro(arrival);

                // 原版客机只有进入 Main 后才采集移动输入。自身动画结束只用于诊断。
                bool ownAnimation = avatar && LateJoinIntro.OwnAnimationCompleted(avatar);
                bool introObserved = ownAnimation || GetStage(arrival.Scene.Level) == Stage.Truck;
                bool moved = avatar && introObserved
                    && PlayerInput?.GetValue(avatar) is Vector3 direction && direction.sqrMagnitude > 0.01f;
                if (arrival.GameplayConfirmed || moved)
                {
                    if (avatar)
                    {
                        RoomInventory.Instance?.RestoreReturningDeath(avatar!);
                        LinkVoice(arrival);
                        LateJoinVouch.SendTo(arrival.Player);
                        QueueVoiceFollowup(arrival);
                    }
                    logger.LogInfo($"Late join entered gameplay: actor={arrival.Player.ActorNumber}, elapsed={seconds}s, "
                        + $"source={(arrival.GameplayConfirmed ? "confirm" : "movement")}.");
                    arrivals.RemoveAt(i);
                    continue;
                }

                RecordProgress(arrival, introObserved ? GameplayUnconfirmedStage : "midRunAwaitIntro", seconds,
                    !introObserved && now - sentAt >= LoadingStatus.DelayedAfterSeconds);
                continue;
            }

            if (avatar && arrival.Scene != closingScene && IsCurrentStage(arrival.Scene)
                && modules?.Contains(arrival.Player) == true)
            {
                if (!arrival.SpawnSent)
                    PrepareArrival(arrival, avatar!);
                var stageForArrival = GetStage(arrival.Scene.Level);
                bool inLevel = stageForArrival == Stage.Level;
                // 共享升级不依赖提取点状态；即使当前提取流程暂不可同步，也要先把升级补给后来者。
                if (arrival.SpawnSent && !arrival.PreparationFailed && ready?.Contains(arrival.Player) == true)
                {
                    try
                    {
                        TeamUpgrades.Instance?.SyncFinishingArrival(avatar!, arrival.Player);
                    }
                    catch (Exception error)
                    {
                        logger.LogError($"Late join upgrade sync failed: actor={arrival.Player.ActorNumber}, {error}");
                    }
                }
                // 门和世界状态也不应被提取流程阻塞。
                if (arrival.SpawnSent && !arrival.PreparationFailed && ready?.Contains(arrival.Player) == true
                    && !arrival.WorldSynced)
                {
                    try
                    {
                        LateJoinWorldState.Sync(arrival.Scene, arrival.Player);
                        arrival.WorldSynced = true;
                    }
                    catch (Exception error)
                    {
                        logger.LogWarning($"Late join world sync failed: actor={arrival.Player.ActorNumber}, {error}");
                    }
                }
                if (arrival.SpawnSent && !arrival.PreparationFailed && ready?.Contains(arrival.Player) == true
                    && (!inLevel || LateJoinLevel.CanSyncExtraction))
                {
                    try
                    {
                        if (inLevel)
                        {
                            LateJoinLevel.SyncAfterSpawn(arrival.Scene, arrival.Player);
                            LateJoinLevel.SyncActiveExtraction(arrival.Scene, arrival.Player);
                        }
                        else if (stageForArrival == Stage.Shop)
                        {
                            SyncShop(arrival);
                        }
                        RoomInventory.Instance?.SyncEquippedItems(arrival.Scene, arrival.Player);
                        SendIntro(arrival);
                        arrival.Scene.PhotonView.RPC("GenerateDone", arrival.Player);
                        arrival.SceneStartSentAt = now;
                        arrival.Stage = "midRunAwaitIntro";
                        logger.LogInfo($"Late join spawn confirmed and scene start sent: actor={arrival.Player.ActorNumber}, elapsed={seconds}s.");
                        Progress.Add((arrival.Player, arrival.Stage, seconds));
                        continue;
                    }
                    catch (Exception error)
                    {
                        arrival.PreparationFailed = true;
                        logger.LogError($"Late join final sync failed: actor={arrival.Player.ActorNumber}, {error}");
                    }
                }
            }

            string stage = arrival switch
            {
                { PreparationFailed: true } => "midRunPreparationFailed",
                { SpawnSent: true } => "midRunAwaitSpawn",
                _ when avatar && modules?.Contains(arrival.Player) == true
                    && arrival.AwaitingIdentity => "midRunAwaitIdentity",
                _ when instantiated?.Contains(arrival.Player) == true => "midRunAwaitModules",
                _ => "midRunAwaitAvatar"
            };
            RecordProgress(arrival, stage, seconds, seconds >= LoadingStatus.DelayedAfterSeconds);
        }
        Progress.Reverse();
    }

    // 超时诊断保留最后一个真实阶段，房主仍可处理这位玩家。
    private void RecordProgress(Arrival arrival, string stage, int seconds, bool delayed)
    {
        if (arrival.Stage != stage)
        {
            arrival.Stage = stage;
            logger.LogInfo($"Late join progress: actor={arrival.Player.ActorNumber}, stage={stage}, elapsed={seconds}s.");
        }
        if (!arrival.ReportedDelay && delayed)
        {
            arrival.ReportedDelay = true;
            logger.LogWarning($"Late join waiting: actor={arrival.Player.ActorNumber}, stage={stage}, elapsed={seconds}s.");
            Activity?.Add("activityLoadDelay", arrival.Player.NickName, PlayerBans.Account(arrival.Player), stage: stage, seconds: seconds);
        }
        if (stage == "midRunAwaitRejoin" && seconds > 0 && seconds % 30 == 0
            && Time.unscaledTime - arrival.LastWaitLog >= 25f)
        {
            arrival.LastWaitLog = Time.unscaledTime;
            logger.LogWarning($"Late join still waiting for gameplay: actor={arrival.Player.ActorNumber}, "
                + $"elapsed={seconds}s, introSends={arrival.IntroSends}.");
        }
        Progress.Add((arrival.Player, stage, seconds));
    }

    // 切关前原版逐帧等全员退场，显示实际挡住切关的角色供房主确认处理。
    private bool ShowOutroProgress(Room current, float now)
    {
        var run = RunManager.instance;
        var director = GameDirector.instance;
        if (!run || !director || Restarting?.GetValue(run) is not true || RestartingDone?.GetValue(run) is not false)
        {
            outroStartedAt = null;
            reportedOutroDelay = false;
            return false;
        }

        int seconds = Mathf.FloorToInt(now - (outroStartedAt ??= now));
        foreach (var avatar in director.PlayerList)
        {
            if (avatar && avatar.photonView && OutroDone?.GetValue(avatar) is false && !CanSkipOutro(avatar, now)
                && avatar.photonView.Owner is { IsInactive: false } player
                && ReferenceEquals(current.GetPlayer(player.ActorNumber, false), player))
                Progress.Add((player, "midRunAwaitOutro", seconds));
        }

        if (!reportedOutroDelay && seconds >= LoadingStatus.DelayedAfterSeconds && Progress.Count > 0)
        {
            reportedOutroDelay = true;
            foreach (var (player, _, _) in Progress)
                logger.LogWarning($"Scene transition waiting for outro: actor={player.ActorNumber}, elapsed={seconds}s.");
        }
        return true;
    }

    // 只接受还在当前关卡的同一位后来者回报，进度诊断不会改变任何游戏状态。
    internal void ConfirmGameplay(int sender, int viewId)
    {
        var scene = LevelGenerator.Instance;
        if (room == null || room != RoomControls.HostRoom || !scene || scene == closingScene
            || !scene.PhotonView || viewId <= 0 || scene.PhotonView.ViewID != viewId
            || room.GetPlayer(sender, false) is not { IsInactive: false, IsLocal: false } player
            || FindArrival(scene, player) is not { SceneStartSentAt: not null, GameplayConfirmed: false } arrival)
            return;

        arrival.GameplayConfirmed = true;
        LinkVoice(arrival);
        LateJoinVouch.SendTo(arrival.Player);
        QueueVoiceFollowup(arrival);
        logger.LogInfo($"Late join gameplay confirmed: actor={sender}, elapsed={Mathf.FloorToInt(Time.unscaledTime - arrival.Started)}s.");
    }

    // 补发后来者的语音链接；失败时由下一轮开场重发继续尝试。
    private void LinkVoice(Arrival arrival)
    {
        if (arrival.VoiceLinked || arrival.Avatar is not { } avatar)
            return;

        try
        {
            if (LateJoinVouch.SendVoiceToOthers(avatar) > 0)
                arrival.VoiceLinked = true;
        }
        catch (Exception error)
        {
            logger.LogWarning($"Late join voice relink failed: actor={arrival.Player.ActorNumber}, {error}");
        }
    }

    // 客机进入对局后，语音视图可能比角色晚创建；再补两次，覆盖慢客户端。
    private void QueueVoiceFollowup(Arrival arrival)
    {
        voiceFollowups.RemoveAll(entry => ReferenceEquals(entry.Player, arrival.Player));
        voiceFollowups.Add(new VoiceFollowup(arrival.Player, arrival.Scene, arrival.Avatar, Time.unscaledTime));
    }

    private void RefreshVoiceFollowups(float now)
    {
        for (int i = voiceFollowups.Count - 1; i >= 0; i--)
        {
            var followup = voiceFollowups[i];
            if (room == null || room != RoomControls.HostRoom
                || room.GetPlayer(followup.Player.ActorNumber, false) != followup.Player
                || followup.Player.IsInactive || followup.Scene != LevelGenerator.Instance)
            {
                voiceFollowups.RemoveAt(i);
                continue;
            }

            float elapsed = now - followup.Started;
            if (followup.Step == 0 && elapsed >= 2f)
            {
                RetryVoice(followup);
                followup.Step = 1;
            }
            else if (followup.Step == 1 && elapsed >= 5f)
            {
                RetryVoice(followup);
                voiceFollowups.RemoveAt(i);
            }
        }
    }

    private void RetryVoice(VoiceFollowup followup)
    {
        try
        {
            LateJoinVouch.SendTo(followup.Player);
            if (followup.Avatar is { } avatar)
                LateJoinVouch.SendVoiceToOthers(avatar);
        }
        catch (Exception error)
        {
            logger.LogWarning($"Late join voice follow-up failed: actor={followup.Player.ActorNumber}, {error}");
        }
    }

    // 只允许补发幂等的开场状态。出生、生成完成和场景物件的回放仍由各自的阶段控制。
    internal bool CanRetry(Player player) => GetRetryArrival(player) != null;

    internal bool TryRetry(Player player)
    {
        if (GetRetryArrival(player) is not { } arrival)
            return false;
        arrival.LastRetryAt = Time.unscaledTime;
        return SendIntro(arrival);
    }

    private Arrival? GetRetryArrival(Player player)
    {
        var scene = LevelGenerator.Instance;
        if (room == null || room != RoomControls.HostRoom || !scene || scene == closingScene
            || !PhotonNetwork.IsConnectedAndReady || player.IsInactive || room.GetPlayer(player.ActorNumber, false) != player
            || FindArrival(scene, player) is not { SceneStartSentAt: { } sent, GameplayConfirmed: false } arrival
            || Time.unscaledTime < Mathf.Max(sent + LoadingStatus.DelayedAfterSeconds, arrival.LastRetryAt + 5f))
            return null;
        return arrival;
    }

    // 开场确认是兼容补发。发送失败时仍让客机收到原版关卡完成消息。
    private bool SendIntro(Arrival arrival)
    {
        bool first = arrival.LastIntroSentAt == 0;
        arrival.LastIntroSentAt = Time.unscaledTime;
        arrival.IntroSends++;
        if (first || arrival.IntroSends % 10 == 0)
            logger.LogInfo($"Late join intro attempt: actor={arrival.Player.ActorNumber}, sends={arrival.IntroSends}.");
        try
        {
            int vouched = LateJoinVouch.SendTo(arrival.Player);
            if (first)
            {
                if (vouched > 0)
                    logger.LogInfo($"Late join vouch: actor={arrival.Player.ActorNumber}, avatars={vouched}.");
                else
                    logger.LogWarning($"Late join vouch found no avatars: actor={arrival.Player.ActorNumber}.");
            }
            LinkVoice(arrival);
            int viewId = arrival.Scene.PhotonView.ViewID;
            if (RoomStateSync.SendLateJoinIntro(arrival.Player, viewId))
                return true;
            logger.LogWarning($"Late join intro could not be queued: actor={arrival.Player.ActorNumber}.");
        }
        catch (Exception error)
        {
            logger.LogWarning($"Late join intro send failed: actor={arrival.Player.ActorNumber}, {error}");
        }
        return false;
    }

    private void PrepareArrival(Arrival arrival, PlayerAvatar avatar)
    {
        if (arrival.PreparationFailed || !StatsManager.instance)
            return;

        try
        {
            var director = GameDirector.instance;
            if (!director.PlayerList.Contains(avatar))
                return;
            arrival.AwaitingIdentity = (TeamUpgrades.Instance?.RequiresPlayerIdentity == true
                && string.IsNullOrEmpty(SemiFunc.PlayerGetSteamID(avatar)))
                || RoomInventory.Instance?.PrepareReturningHealth(avatar) == false;
            if (arrival.AwaitingIdentity)
                return;

            bool inLevel = GetStage(arrival.Scene.Level) == Stage.Level;
            TeamUpgrades.Instance?.PreparePlayer(avatar);
            PunManager.instance.SyncAllDictionaries();
            if (inLevel)
                LateJoinLevel.SyncBeforeSpawn(arrival.Scene, arrival.Player);

            foreach (var teammate in director.PlayerList)
            {
                if (!teammate || teammate == avatar || Spawned?.GetValue(teammate) is not true
                    || !teammate.photonView || teammate.photonView.ViewID == 0)
                    continue;

                teammate.photonView.RPC("SpawnRPC", arrival.Player,
                    teammate.transform.position, teammate.transform.rotation, false);
                if (inLevel)
                    LateJoinLevel.SyncTeammate(teammate, arrival.Player);
            }

            // Reuse the game's spawn and auxiliary objects without changing the live roster.
            spawnPlayers.Add(avatar);
            arrival.Scene.PlayerSpawn();
            arrival.SpawnSent = Spawned?.GetValue(avatar) is true;
            if (!arrival.SpawnSent)
                throw new InvalidOperationException("The native spawn did not mark the avatar as spawned.");
        }
        catch (Exception error)
        {
            arrival.PreparationFailed = true;
            logger.LogError($"Late join preparation failed: actor={arrival.Player.ActorNumber}, {error}");
        }
        finally
        {
            spawnPlayers.Clear();
        }
    }

    private static void SyncShop(Arrival arrival)
    {
        foreach (var item in UnityEngine.Object.FindObjectsByType<ItemAttributes>(FindObjectsSortMode.None))
        {
            if (item.gameObject.scene != arrival.Scene.gameObject.scene || ItemValue?.GetValue(item) is not int value || value <= 0
                || !item.TryGetComponent<PhotonView>(out var view) || view.ViewID == 0)
                continue;

            view.RPC(nameof(ItemAttributes.GetValueRPC), arrival.Player, value);
        }

        var shop = ShopManager.instance;
        if (!PunManager.instance.TryGetComponent<PhotonView>(out var managerView) || managerView.ViewID == 0
            || ShoppingNames?.GetValue(shop) is not List<string> names
            || ShoppingValues?.GetValue(shop) is not List<int> values)
            throw new InvalidOperationException("The shop network view or shopping list is unavailable.");

        managerView.RPC("UpdateShoppingListRPC", arrival.Player, shop.totalCost, names.ToArray(), values.ToArray());
    }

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
