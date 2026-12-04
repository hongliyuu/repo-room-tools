using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;

namespace RoomTools.Game;

// 房主代发只允许角色所有者发送的开场、语音和肤色消息。
// 只在目标客机的本地视图上临时借出所有权，发完立即还原。
internal static class LateJoinVouch
{
    private static readonly MethodInfo? OwnershipUpdate =
        AccessTools.DeclaredMethod(typeof(PhotonNetwork), "OwnershipUpdate");
    private static readonly FieldInfo? VoiceChat = AccessTools.Field(typeof(PlayerAvatar), "voiceChat");
    private static readonly FieldInfo? Colors = AccessTools.Field(typeof(PlayerCosmetics), "colorsEquipped");

    internal static bool IsSupported => OwnershipUpdate?.GetParameters().Length == 2
        && VoiceChat != null && Colors != null;

    // 给后来者补发所有在场角色的开场确认、语音链接和肤色。
    // 返回已处理的人数；同一批消息可重复发送。
    internal static int SendTo(Player joiner)
    {
        var director = GameDirector.instance;
        if (!IsSupported || !PhotonNetwork.IsMasterClient || !PhotonNetwork.InRoom
            || !PhotonNetwork.IsConnectedAndReady || !director || joiner == null
            || PhotonNetwork.CurrentRoom?.GetPlayer(joiner.ActorNumber) != joiner)
            return 0;

        int host = PhotonNetwork.LocalPlayer.ActorNumber;
        int sent = 0;
        foreach (var avatar in director.PlayerList)
        {
            if (!avatar || !avatar.photonView || avatar.photonView.ViewID == 0
                || avatar.photonView.Owner == null
                || avatar.photonView.OwnerActorNr == joiner.ActorNumber)
                continue;

            var views = Views(avatar);
            bool selfOwned = avatar.photonView.OwnerActorNr == host;
            bool loaned = selfOwned || Loan(views, joiner, host);
            if (!loaned)
                continue;

            try
            {
                avatar.photonView.RPC(nameof(PlayerAvatar.LoadingLevelAnimationCompletedRPC), joiner);
                SendVoice(avatar, joiner);
                SendColors(avatar, joiner);
                sent++;
            }
            catch (Exception error)
            {
                Debug.LogWarning($"RoomTools vouch failed for {avatar.name}: {error.Message}");
            }
            finally
            {
                if (!selfOwned)
                    Restore(views, joiner);
            }
        }
        return sent;
    }

    // 后来者进入对局后，把他的语音链接补发给房主和每个已有客机。
    internal static int SendVoiceToOthers(PlayerAvatar avatar)
    {
        if (!IsSupported || !PhotonNetwork.IsMasterClient || !PhotonNetwork.InRoom
            || !avatar || !avatar.photonView
            || avatar.photonView.Owner is not { IsLocal: false } joiner
            || PlayerRoster.IsDisabled(avatar)
            || VoiceChat?.GetValue(avatar) is not PlayerVoiceChat voice || !voice
            || !voice.TryGetComponent(out PhotonView voiceView) || voiceView.ViewID == 0)
            return 0;

        // 房主本地按原版消息结构绑定，随后只向其他客机重放。
        try
        {
            avatar.UpdateMyPlayerVoiceChat(voiceView.ViewID,
                new PhotonMessageInfo(joiner, PhotonNetwork.ServerTimestamp, avatar.photonView));
        }
        catch (Exception error)
        {
            Debug.LogWarning($"RoomTools voice link failed for {avatar.name}: {error.Message}");
            return 0;
        }

        int host = PhotonNetwork.LocalPlayer.ActorNumber;
        var views = new List<PhotonView>(2) { avatar.photonView, voiceView };
        int sent = 1;
        foreach (var player in PhotonNetwork.PlayerListOthers)
        {
            if (player.ActorNumber == joiner.ActorNumber || !Loan(views, player, host))
                continue;

            try
            {
                avatar.photonView.RPC(nameof(PlayerAvatar.UpdateMyPlayerVoiceChat), player, voiceView.ViewID);
                sent++;
            }
            catch (Exception error)
            {
                Debug.LogWarning($"RoomTools voice relink failed for {player.NickName}: {error.Message}");
            }
            finally
            {
                Restore(views, player);
            }
        }
        return sent;
    }

    // 角色、语音和死亡头颅的肤色视图都参与临时借出，接收端的校验可能落在其中任一视图。
    private static List<PhotonView> Views(PlayerAvatar avatar)
    {
        var views = new List<PhotonView>(4);
        Add(views, avatar.photonView);
        Add(views, avatar.playerCosmetics);
        if (PlayerRoster.GetDeathHead(avatar) is { } head)
            Add(views, head.playerCosmetics);
        Add(views, VoiceChat?.GetValue(avatar) as PlayerVoiceChat);
        return views;
    }

    private static void Add(List<PhotonView> views, Component? component)
    {
        if (component && component.TryGetComponent(out PhotonView view) && view.ViewID != 0
            && views.TrueForAll(existing => existing.ViewID != view.ViewID))
            views.Add(view);
    }

    private static void SendVoice(PlayerAvatar avatar, Player joiner)
    {
        if (PlayerRoster.IsDisabled(avatar)
            || VoiceChat?.GetValue(avatar) is not PlayerVoiceChat voice || !voice
            || !voice.TryGetComponent(out PhotonView view) || view.ViewID == 0)
            return;

        avatar.photonView.RPC(nameof(PlayerAvatar.UpdateMyPlayerVoiceChat), joiner, view.ViewID);
    }

    private static void SendColors(PlayerAvatar avatar, Player joiner)
    {
        SendColors(avatar.playerCosmetics, joiner);
        if (PlayerRoster.GetDeathHead(avatar) is { } head)
            SendColors(head.playerCosmetics, joiner);
    }

    private static void SendColors(PlayerCosmetics? cosmetics, Player joiner)
    {
        if (!cosmetics || Colors?.GetValue(cosmetics) is not int[] colors || colors.Length == 0
            || Array.Exists(colors, color => color < 0)
            || !cosmetics.TryGetComponent(out PhotonView view) || view.ViewID == 0)
            return;

        view.RPC("SetupColorsRPC", joiner, colors);
    }

    // 只把目标客机上这些视图的所有者临时改成房主。
    private static bool Loan(List<PhotonView> views, Player target, int owner)
    {
        var pairs = new List<int>(views.Count * 2);
        foreach (var view in views)
        {
            if (view.Owner != null && view.OwnerActorNr != owner)
            {
                pairs.Add(view.ViewID);
                pairs.Add(owner);
            }
        }
        return pairs.Count > 0 && Raise(pairs, target);
    }

    private static void Restore(List<PhotonView> views, Player target)
    {
        var pairs = new List<int>(views.Count * 2);
        foreach (var view in views)
        {
            if (view.Owner != null && view.OwnerActorNr > 0)
            {
                pairs.Add(view.ViewID);
                pairs.Add(view.OwnerActorNr);
            }
        }
        if (pairs.Count > 0)
            Raise(pairs, target);
    }

    private static bool Raise(List<int> pairs, Player target)
    {
        try
        {
            OwnershipUpdate!.Invoke(null, new object[] { pairs.ToArray(), target.ActorNumber });
            return true;
        }
        catch (Exception error)
        {
            Debug.LogWarning($"RoomTools ownership update failed for {target.ActorNumber}: {error.Message}");
            return false;
        }
    }
}
