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
    private const int PreparedSceneVersion = 2;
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
            allowedStages.Add(stage, config.Bind("LateJoining", stage.ToString(), false,
                $"Allow mid-run joining during {stage}."));
    }

    internal static bool CanConfigure(Room? current) => current != null && current == RoomControls.HostRoom
        && SteamClient.IsValid && RoomControls.GetSteamLobby(current) is { } lobby && lobby.IsOwnedBy(SteamClient.SteamId);

    internal static bool IsSupported => Instance != null && LateJoiningPatches.IsSupported && HandoffActive != null
        && LoadingStatus.AvatarsReady != null && Spawned != null && ItemValue != null
        && ShoppingNames != null && ShoppingValues != null && LoadingStatus.Modules != null && LoadingStatus.Spawn != null
        && RunNetwork != null && SupportsCacheCleanup != null && CachePersistenceKey != null;

    internal bool Allows(Stage stage) => allowedStages[stage].Value;
    internal bool? DisplayAllows(Stage stage) => RoomStateSync.Read(allowedStages[stage]);

    private static Stage? GetStage(Level level)
    {
        if (level == RunManager.instance.levelLobby)
            return Stage.Truck;
        if (SemiFunc.IsLevelShop(level))
            return Stage.Shop;
        return SemiFunc.RunIsLevel(level) && RunManager.instance.levels.Contains(level) ? Stage.Level : null;
    }

    internal void SetEnabled(Room current, bool value)
    {
        RefreshRoom();
        if (!IsSupported || current != room || !CanConfigure(current))
            return;

        enabled.Value = value;
        nextAccessAttempt = 0;
        RefreshAccess(Time.unscaledTime);
        logger.LogInfo($"Late joining enabled={value}.");
    }

    // 总开关和支持状态同时约束界面的编辑入口与设置写入。
    internal bool CanSetStage(Room? current, Stage stage) => Enabled && IsSupported && CanConfigure(current)
        && LateJoinLevelPatches.IsSupported
        && (stage != Stage.Level || LateJoinLevel.IsSupported);

    internal void SetStage(Room current, Stage stage, bool enabled)
    {
        RefreshRoom();
        if (current != room || !CanSetStage(current, stage))
            return;

        allowedStages[stage].Value = enabled;
        nextAccessAttempt = 0;
        RefreshAccess(Time.unscaledTime);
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

    // 阶段开关、场景缓存和房间公告都就绪后，才开放中途加入。
    internal void RefreshAccess(float now, bool immediate = false)
    {
        RefreshRoom();
        var current = room;
        if (current == null || (!immediate && now < nextAccessAttempt))
            return;

        var scene = LevelGenerator.Instance;
        var stage = IsCurrentStage(scene) ? GetStage(scene!.Level) : null;
        bool requested = Enabled && scene != closingScene && stage is { } activeStage && Allows(activeStage);
        bool hasSceneCache = requested && LateJoinLevelPatches.IsSupported && HasPreparedScene(scene!);
        bool stageReady = stage switch
        {
            Stage.Level => LateJoinLevel.CanAdmit,
            Stage.Shop => ShopManager.instance,
            _ => true
        };
        bool sceneSync = PhotonNetwork.AutomaticallySyncScene;
        bool advertised = scene && IsAdvertisedScene(current, scene.gameObject.scene);
        bool shouldOpen = hasSceneCache && stageReady && sceneSync && advertised;
        if (shouldOpen && managesAccess && current.IsOpen && scene == admissionScene && CanConfigure(current))
        {
            if (!string.IsNullOrWhiteSpace(RoomControls.PublicRoomName(current)))
                current.IsVisible = true;
            return;
        }

        if (!shouldOpen && !managesAccess)
        {
            lastAccessError = null;
        }
        else
            SetAccess(current, shouldOpen ? scene : null, now);

        // 手动应用人数时记录关闭原因所需的条件，避免每次轮询写日志。
        if (immediate && !current.IsOpen)
            logger.LogInfo($"Room remains closed after capacity change: players={current.PlayerCount}/{current.MaxPlayers}, "
                + $"enabled={Enabled}, stage={stage?.ToString() ?? "none"}, requested={requested}, "
                + $"sceneCache={hasSceneCache}, cacheFailed={cachePreparationFailed}, stageReady={stageReady}, "
                + $"sceneSync={sceneSync}, advertised={advertised}, steamOwner={CanConfigure(current)}, error={lastAccessError ?? "none"}.");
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
        // 热重载前可能已有客机收到 GenerateDone，补发房主自己的原版动画确认。
        if (scene == restoredScene && LoadingStatus.Spawn?.GetValue(scene) is List<Player> ready)
        {
            foreach (var player in ready)
            {
                if (!player.IsLocal && !player.IsInactive && room?.GetPlayer(player.ActorNumber) == player)
                    LateJoinIntro.SendHostAnimation(player);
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
        try
        {
            Suspend();
            var scene = sceneWithDeferredCompletion;
            if (room == null || room != RoomControls.HostRoom || !scene || scene != LevelGenerator.Instance
                || scene == closingScene || !scene!.PhotonView)
                return;

            closingScene = scene;
            foreach (var arrival in arrivals)
            {
                if (arrival.Scene == scene && arrival.SceneStartSentAt == null
                    && room.GetPlayer(arrival.Player.ActorNumber) == arrival.Player)
                    scene.PhotonView.RPC("GenerateDone", arrival.Player);
            }
        }
        catch (Exception error)
        {
            logger.LogWarning($"Could not finish closing late joining for this scene: {error}");
        }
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
        var scene = admissionScene;
        if (room == null || room != RoomControls.HostRoom || !scene || scene != LevelGenerator.Instance
            || room.GetPlayer(player.ActorNumber) != player || player.IsLocal
            || PlayerBans.Instance?.IsBanned(player) == true
            || FindArrival(scene!, player) != null)
            return;

        bool inLevel = GetStage(scene!.Level) == Stage.Level;
        var completed = inLevel ? LateJoinLevel.CompletedExtractions() : null;
        int active = inLevel ? LateJoinLevel.ActiveExtractionViewId() : 0;
        arrivals.Add(new Arrival(player, scene, Time.unscaledTime, completed, active));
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
        if (scene == closingScene)
        {
            scene.PhotonView.RPC("GenerateDone", arrival.Player);
            avatar.OutroStart();
        }
        return true;
    }

    internal List<PlayerAvatar> GetSpawnPlayers(GameDirector director) =>
        spawnPlayers.Count == 0 ? director.PlayerList : spawnPlayers;

    // 根据游戏的角色、地图和生成确认推进加入阶段，并记录加载过久或中途离场。
    internal void RefreshProgress(float now)
    {
        LateJoinIntro.RestoreOwnAnimation();
        RefreshRoom();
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
                if (arrival.GameplayConfirmed || now - sentAt >= LoadingStatus.DelayedAfterSeconds)
                {
                    if (!arrival.GameplayConfirmed)
                        logger.LogInfo($"Late join gameplay unconfirmed: actor={arrival.Player.ActorNumber}, "
                            + $"ownAnimation={avatar && LateJoinIntro.OwnAnimationCompleted(avatar)}.");
                    arrivals.RemoveAt(i);
                    continue;
                }

                Progress.Add((arrival.Player, "midRunAwaitIntro", seconds));
                continue;
            }

            if (avatar && arrival.Scene != closingScene && IsCurrentStage(arrival.Scene)
                && modules?.Contains(arrival.Player) == true)
            {
                if (!arrival.SpawnSent)
                    PrepareArrival(arrival, avatar!);
                if (arrival.SpawnSent && !arrival.PreparationFailed && ready?.Contains(arrival.Player) == true)
                {
                    try
                    {
                        TeamUpgrades.Instance?.SyncFinishingArrival(avatar!, arrival.Player);
                        if (GetStage(arrival.Scene.Level) == Stage.Level)
                        {
                            LateJoinLevel.SyncAfterSpawn(arrival.Scene, arrival.Player);
                            if (arrival.ActiveExtraction != 0)
                                LateJoinLevel.SyncActiveExtraction(arrival.Scene, arrival.Player, arrival.ActiveExtraction);
                            else
                                LateJoinLevel.SyncCompletedExtractions(arrival.Scene, arrival.Player, arrival.CompletedExtractions);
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
                    && TeamUpgrades.Instance?.RequiresPlayerIdentity == true
                    && string.IsNullOrEmpty(SemiFunc.PlayerGetSteamID(avatar!)) => "midRunAwaitIdentity",
                _ when instantiated?.Contains(arrival.Player) == true => "midRunAwaitModules",
                _ => "midRunAwaitAvatar"
            };
            if (arrival.Stage != stage)
            {
                arrival.Stage = stage;
                logger.LogInfo($"Late join progress: actor={arrival.Player.ActorNumber}, stage={stage}, elapsed={seconds}s.");
            }
            if (!arrival.ReportedDelay && seconds >= LoadingStatus.DelayedAfterSeconds)
            {
                arrival.ReportedDelay = true;
                logger.LogWarning($"Late join waiting: actor={arrival.Player.ActorNumber}, stage={stage}, elapsed={seconds}s.");
                Activity?.Add("activityLoadDelay", arrival.Player.NickName, PlayerBans.Account(arrival.Player), stage: stage, seconds: seconds);
            }
            Progress.Add((arrival.Player, stage, seconds));
        }
        Progress.Reverse();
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
            if (avatar && avatar.photonView && OutroDone?.GetValue(avatar) is false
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
        logger.LogInfo($"Late join gameplay confirmed: actor={sender}, elapsed={Mathf.FloorToInt(Time.unscaledTime - arrival.Started)}s.");
    }

    // 开场确认是兼容补发。发送失败时仍让客机收到原版关卡完成消息。
    private void SendIntro(Arrival arrival)
    {
        try
        {
            LateJoinIntro.SendHostAnimation(arrival.Player);
            int viewId = arrival.Scene.PhotonView.ViewID;
            if (!RoomStateSync.SendLateJoinIntro(arrival.Player, viewId))
                logger.LogWarning($"Late join intro could not be queued: actor={arrival.Player.ActorNumber}.");
        }
        catch (Exception error)
        {
            logger.LogWarning($"Late join intro send failed: actor={arrival.Player.ActorNumber}, {error}");
        }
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
            if (TeamUpgrades.Instance?.RequiresPlayerIdentity == true && string.IsNullOrEmpty(SemiFunc.PlayerGetSteamID(avatar)))
                return;

            bool inLevel = GetStage(arrival.Scene.Level) == Stage.Level;
            TeamUpgrades.Instance?.PreparePlayer(avatar);
            PunManager.instance.SyncAllDictionaries();
            TeamUpgrades.Instance?.SyncItemLocks(arrival.Player);
            if (SemiFunc.RunIsShop())
                SyncShop(arrival);
            else if (inLevel)
            {
                LateJoinLevel.SyncBeforeSpawn(arrival.Scene, arrival.Player);
                // 已完成点位的结束逻辑会解锁其他点位。先补发完成状态，生成确认后再同步当前点位。
                if (arrival.ActiveExtraction != 0)
                    LateJoinLevel.SyncCompletedExtractions(arrival.Scene, arrival.Player, arrival.CompletedExtractions);
            }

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
        internal readonly int[]? CompletedExtractions;
        internal readonly int ActiveExtraction;
        internal PlayerAvatar? Avatar;
        internal string Stage = "midRunAwaitAvatar";
        internal bool ReportedDelay;
        internal bool SpawnSent;
        internal bool PreparationFailed;
        internal float? SceneStartSentAt;
        internal bool GameplayConfirmed;

        internal Arrival(Player player, LevelGenerator scene, float started, int[]? completedExtractions, int activeExtraction)
        {
            Player = player;
            Scene = scene;
            Started = started;
            CompletedExtractions = completedExtractions;
            ActiveExtraction = activeExtraction;
        }
    }
}
