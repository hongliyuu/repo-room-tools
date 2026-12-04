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

}