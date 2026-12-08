using System.Reflection;
using HarmonyLib;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;

namespace RoomTools.Game;

internal static class LateJoinIntro
{
    private static readonly FieldInfo? AvatarCompleted =
        AccessTools.Field(typeof(PlayerAvatar), "levelAnimationCompleted");
    private static readonly FieldInfo? AnimationStarted =
        AccessTools.Field(typeof(LoadingUI), "levelAnimationStarted");
    private static readonly FieldInfo? AnimationCompleted =
        AccessTools.Field(typeof(LoadingUI), "levelAnimationCompleted");
    private static (Room Room, LevelGenerator Scene, int Host)? pending;
    private static float waitStarted;
    private static float lastWaitLog;

    internal static void Install(Harmony harmony)
    {
        harmony.PatchAll(typeof(FinishLocalIntro));
        harmony.PatchAll(typeof(ReportGameplay));
    }

    internal static bool OwnAnimationCompleted(PlayerAvatar avatar) => AvatarCompleted?.GetValue(avatar) is true;

    // 客机只接收当前房主对当前关卡发来的入场确认。
    internal static void Receive(int sender, int viewId)
    {
        var scene = LevelGenerator.Instance;
        if (RoomControls.CurrentRoom is { } room && !PhotonNetwork.IsMasterClient
            && sender == room.MasterClientId && viewId > 0
            && scene && scene.PhotonView && scene.PhotonView.ViewID == viewId)
        {
            // 重试可能在原版已关闭加载界面后到达，这时直接回报当前场景已入场。
            if (GameDirector.instance && GameDirector.instance.currentState == GameDirector.gameState.Main)
            {
                RoomStateSync.SendLateJoinReady(sender, viewId);
                return;
            }
            pending = (room, scene, sender);
            waitStarted = Time.unscaledTime;
            lastWaitLog = 0f;
            Debug.Log($"RoomTools late join intro received: view={viewId}.");
        }
    }

    // 装了 RoomTools 的客机只等自己的动画，其他角色的确认由房主代发。
    [HarmonyPatch(typeof(LoadingUI), "LateUpdate")]
    private static class FinishLocalIntro
    {
        private static void Postfix(LoadingUI __instance)
        {
            if (pending is not { } intro)
                return;
            if (RoomControls.CurrentRoom != intro.Room || intro.Room.MasterClientId != intro.Host
                || !intro.Scene || intro.Scene != LevelGenerator.Instance)
            {
                pending = null;
                return;
            }

            var director = GameDirector.instance;
            if (!intro.Scene.Generated || !director || AnimationStarted?.GetValue(__instance) is not true)
            {
                ReportWait(intro, __instance, director);
                return;
            }

            var avatar = SemiFunc.PlayerAvatarLocal();
            if (director.currentState == GameDirector.gameState.Start
                && AnimationCompleted?.GetValue(__instance) is false && avatar && avatar.photonView
                && avatar.photonView.Owner == PhotonNetwork.LocalPlayer && OwnAnimationCompleted(avatar))
            {
                AnimationCompleted.SetValue(__instance, true);
                return;
            }
            ReportWait(intro, __instance, director);
        }
    }

    // 收到确认后仍停在加载界面时，记录客机侧缺的是场景、动画还是状态切换。
    private static void ReportWait((Room Room, LevelGenerator Scene, int Host) intro, LoadingUI ui, GameDirector? director)
    {
        float now = Time.unscaledTime;
        if (now - waitStarted < 10f || now - lastWaitLog < 10f)
            return;
        lastWaitLog = now;
        var avatar = SemiFunc.PlayerAvatarLocal();
        LateJoining.Instance?.Diag($"Late join intro waiting: view={(intro.Scene.PhotonView ? intro.Scene.PhotonView.ViewID : 0)}, "
            + $"seconds={Mathf.FloorToInt(now - waitStarted)}, generated={intro.Scene.Generated}, "
            + $"animStarted={AnimationStarted?.GetValue(ui) is true}, animDone={AnimationCompleted?.GetValue(ui) is true}, "
            + $"state={(director ? director.currentState.ToString() : "none")}, avatar={avatar && avatar.photonView}.");
    }

    // 原版进入 Main 前会停用 LoadingUI，因此从 GameDirector 回报这次开始已完成。
    [HarmonyPatch(typeof(GameDirector), "gameStateStart")]
    private static class ReportGameplay
    {
        private static void Postfix(GameDirector __instance)
        {
            if (__instance.currentState != GameDirector.gameState.Main || pending is not { } intro)
                return;

            pending = null;
            if (RoomControls.CurrentRoom != intro.Room || intro.Room.MasterClientId != intro.Host
                || !intro.Scene || intro.Scene != LevelGenerator.Instance || !intro.Scene.PhotonView)
                return;

            int viewId = intro.Scene.PhotonView.ViewID;
            if (RoomStateSync.SendLateJoinReady(intro.Host, viewId))
                Debug.Log($"RoomTools late join entered gameplay: view={viewId}.");
            else
                Debug.LogWarning($"RoomTools could not report late join gameplay: view={viewId}.");
        }
    }
}
