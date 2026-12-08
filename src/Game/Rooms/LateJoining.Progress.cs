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
                Diag($"Late join interrupted: actor={arrival.Player.ActorNumber}, stage={arrival.Stage}, elapsed={seconds}s.");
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
                    Diag($"Late join entered gameplay: actor={arrival.Player.ActorNumber}, elapsed={seconds}s, "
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
                        // 属性字典只补一次；生命上限和角色缓存值仍每轮核对，等待客机完成生成。
                        if (!arrival.UpgradesSynced)
                        {
                            TeamUpgrades.Instance?.SyncFinishingArrival(avatar!, arrival.Player);
                            arrival.UpgradesSynced = true;
                        }
                        TeamUpgrades.Instance?.RefreshArrivalState(avatar!);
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
                        Diag($"Late join spawn confirmed and scene start sent: actor={arrival.Player.ActorNumber}, elapsed={seconds}s.");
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

            // 提取进行中会暂停装备与开场同步，单独用一个阶段说明卡在哪里。
            bool blockedByExtraction = arrival.SpawnSent && arrival.Scene
                && GetStage(arrival.Scene.Level) == Stage.Level && !LateJoinLevel.CanSyncExtraction;
            string stage = arrival switch
            {
                { PreparationFailed: true } => "midRunPreparationFailed",
                { SpawnSent: true } when blockedByExtraction => "midRunAwaitExtraction",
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
            Diag($"Late join progress: actor={arrival.Player.ActorNumber}, stage={stage}, elapsed={seconds}s.");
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
}
