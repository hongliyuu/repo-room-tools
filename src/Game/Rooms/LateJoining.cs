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
    // 阶段诊断由 Diagnostics/LateJoin 开关控制；警告和错误始终输出。
    internal bool Verbose { private get; set; }
    internal bool Enabled => enabled.Value;
    internal bool? DisplayEnabled => RoomStateSync.Read(enabled);
    internal ConfigEntry<bool> PrefixPublicRoomName { get; }
    internal RoomActivity? Activity { private get; set; }
    internal List<(Player Player, string Stage, int Seconds)> Progress { get; } = new();

    internal LateJoining(ConfigFile config, ManualLogSource logger)
    {
        this.logger = logger;
        enabled = config.Bind("LateJoining", "Enabled", true, "Allow mid-run joining when hosting.");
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

    internal void Diag(string message)
    {
        if (Verbose)
            logger.LogInfo(message);
    }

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
}
