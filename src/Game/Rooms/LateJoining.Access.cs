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
    internal void RefreshAccess(float now, bool immediate = false)
    {
        RefreshRoom();
        var current = room;
        if (current == null || (!immediate && now < nextAccessAttempt))
            return;

        var scene = LevelGenerator.Instance;
        string? blocked = AccessBlockReason(current, scene);
        // 中途加入准备失败时不要强制关闭房间；只撤回本插件自己关过的状态。
        if (blocked == "midRunAccessFailed")
        {
            if (CanConfigure(current) && !current.IsOpen && PhotonNetwork.IsConnectedAndReady)
            {
                try
                {
                    if (RoomControls.GetSteamLobby(current) is { } lobby)
                        RoomControls.SetSteamJoinable(current, lobby, true);
                    PhotonNetwork.SetRoomOpen(true);
                }
                catch (Exception exception)
                {
                    logger.LogWarning($"Could not reopen room after late-join failure: {exception.Message}");
                }
            }
            managesAccess = false;
            admissionScene = null;
            if (lastAccessError != blocked)
                logger.LogWarning("Late joining access is unavailable; leaving the room open.");
            lastAccessError = blocked;
            return;
        }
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

}