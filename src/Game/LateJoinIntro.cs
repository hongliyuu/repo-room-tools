using System.Reflection;
using HarmonyLib;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;

namespace RoomTools.Game;

internal static class LateJoinIntro
{
    private const string AnimationRpc = nameof(PlayerAvatar.LoadingLevelAnimationCompletedRPC);
    private static readonly FieldInfo? AvatarCompleted =
        AccessTools.Field(typeof(PlayerAvatar), "levelAnimationCompleted");
    private static readonly FieldInfo? AnimationStarted =
        AccessTools.Field(typeof(LoadingUI), "levelAnimationStarted");
    private static readonly FieldInfo? AnimationCompleted =
        AccessTools.Field(typeof(LoadingUI), "levelAnimationCompleted");
    private static (Room Room, LevelGenerator Scene, int Host)? pending;
    private static PlayerAvatar? cachedAvatar;

    internal static void Install(Harmony harmony)
    {
        harmony.PatchAll(typeof(CacheOwnAnimation));
        harmony.PatchAll(typeof(FinishLocalIntro));
        harmony.PatchAll(typeof(ReportGameplay));
    }

    internal static bool OwnAnimationCompleted(PlayerAvatar avatar) => AvatarCompleted?.GetValue(avatar) is true;

    // 热重载后不会再触发原版动画回调，已完成的本地角色补发一次自己的确认。
    internal static void RestoreOwnAnimation()
    {
        if (RoomControls.CurrentRoom == null || !GameDirector.instance
            || GameDirector.instance.currentState != GameDirector.gameState.Main
            || !LevelGenerator.Instance || !LevelGenerator.Instance.Generated)
            return;

        var avatar = SemiFunc.PlayerAvatarLocal();
        if (avatar && cachedAvatar != avatar && avatar.gameObject.scene == LevelGenerator.Instance.gameObject.scene
            && OwnAnimationCompleted(avatar))
            CacheAnimation(avatar);
    }

    private static bool CacheAnimation(PlayerAvatar avatar)
    {
        var view = avatar.photonView;
        if (!PhotonNetwork.InRoom || !PhotonNetwork.IsConnectedAndReady || !view || view.ViewID == 0
            || view.Owner != PhotonNetwork.LocalPlayer || view.PersistAcrossSceneReset)
            return false;

        if (cachedAvatar != avatar)
        {
            view.RPC(AnimationRpc, RpcTarget.AllBuffered);
            cachedAvatar = avatar;
        }
        return true;
    }

    [HarmonyPatch(typeof(PlayerAvatar), "LoadingLevelAnimationCompleted")]
    private static class CacheOwnAnimation
    {
        // 角色每关重新创建。保留所有者的原版确认，供同关后续加入的人重放。
        private static bool Prefix(PlayerAvatar __instance) => !CacheAnimation(__instance);
    }

    // 原版只接受角色所有者的动画确认。房主只补发自己已完成的确认。
    internal static void SendHostAnimation(Player player)
    {
        var avatar = SemiFunc.PlayerAvatarLocal();
        if (avatar && avatar.photonView && avatar.photonView.ViewID != 0
            && avatar.photonView.Owner == PhotonNetwork.LocalPlayer
            && OwnAnimationCompleted(avatar))
            avatar.photonView.RPC(AnimationRpc, player);
    }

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
            Debug.Log($"RoomTools late join intro received: view={viewId}.");
        }
    }

    // 后来者仍要等地图生成和自己的动画，其他角色过去的动画确认不会重放给它。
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
                return;

            var avatar = SemiFunc.PlayerAvatarLocal();
            if (director.currentState == GameDirector.gameState.Start
                && AnimationCompleted?.GetValue(__instance) is false && avatar && avatar.photonView
                && avatar.photonView.Owner == PhotonNetwork.LocalPlayer && OwnAnimationCompleted(avatar))
                AnimationCompleted.SetValue(__instance, true);
        }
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
