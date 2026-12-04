using System;
using System.Collections.Generic;
using HarmonyLib;
using Photon.Realtime;
using RoomTools.Features.Players;
using UnityEngine;

namespace RoomTools.Game;

internal static class PlayerMute
{
    internal const int DefaultVolume = 100;
    internal const int MaximumVolume = 200;
    private const string SessionKey = "hongliyuu.roomtools.mute";
    private static readonly System.Reflection.FieldInfo? VoiceGain = AccessTools.Field(typeof(PlayerVoiceChat), "voiceGain");
    private static readonly System.Reflection.FieldInfo? AvatarVoice = AccessTools.Field(typeof(PlayerAvatar), "voiceChat");
    private static readonly System.Reflection.FieldInfo? AvatarAccount = AccessTools.Field(typeof(PlayerAvatar), "steamID");
    private static Room? room;
    private static HashSet<Player> muted = new();

    internal static void Install(Harmony harmony) => harmony.Patch(
        AccessTools.DeclaredMethod(typeof(PlayerVoiceChat), "Update"),
        prefix: new HarmonyMethod(typeof(PlayerMute), nameof(Apply)));

    internal static bool CanToggle(PlayerSummary selected) => Resolve(selected) != null;
    internal static bool IsMuted(PlayerSummary selected) => Resolve(selected) is { } player && muted.Contains(player);

    internal static bool? Toggle(PlayerSummary selected)
    {
        if (Resolve(selected) is not { } player)
            return null;
        if (muted.Remove(player))
            return false;
        muted.Add(player);
        return true;
    }

    internal static void Forget(Player player) => muted.Remove(player);

    internal static int? ReadVolume(PlayerSummary selected) =>
        ResolveVoice(selected, out _) is { } voice && VoiceGain?.GetValue(voice) is float gain
            ? Mathf.Clamp(Mathf.RoundToInt(gain * MaximumVolume), 0, MaximumVolume) : null;

    internal static void SetVolume(PlayerSummary selected, int volume)
    {
        if (VoiceGain == null || ResolveVoice(selected, out var id) is not { } voice)
            return;
        float gain = Mathf.Clamp(volume, 0, MaximumVolume) / (float)MaximumVolume;
        VoiceGain.SetValue(voice, gain);
        if (!string.IsNullOrEmpty(id) && GameManager.instance)
            GameManager.instance.PlayerMicrophoneSettingSet(id, gain);
    }

    private static PlayerVoiceChat? ResolveVoice(PlayerSummary selected, out string? id)
    {
        id = null;
        if (Resolve(selected) is not { } player)
            return null;
        var avatar = GameDirector.instance ? PlayerRoster.ResolveAvatar(selected) : null;
        id = avatar && AvatarAccount?.GetValue(avatar) is string { Length: > 0 } account ? account : player.UserId;
        var voice = avatar && AvatarVoice?.GetValue(avatar) is PlayerVoiceChat chat && chat
            ? chat : RunManager.instance ? SemiFunc.PlayerVoiceChatGetFromPhotonPlayer(player) : null;
        return voice ? voice : null;
    }

    private static Player? Resolve(PlayerSummary selected)
    {
        Refresh();
        var player = room?.GetPlayer(selected.ActorNumber, false);
        return player is { IsLocal: false, IsInactive: false }
            && (selected.AccountId == null || selected.AccountId == PlayerBans.Account(player)) ? player : null;
    }

    private static void Refresh()
    {
        var current = RoomControls.CurrentRoom;
        if (current == room)
            return;
        room = current;
        muted = current != null && AppDomain.CurrentDomain.GetData(SessionKey)
            is ValueTuple<Room, HashSet<Player>> previous && previous.Item1 == current ? previous.Item2 : new();
        AppDomain.CurrentDomain.SetData(SessionKey, current == null ? null : (current, muted));
    }

    private static void Apply(PlayerAvatar ___playerAvatar, ref float ___overrideVolumeMuteTimer)
    {
        Refresh();
        if (muted.Count > 0 && ___playerAvatar && ___playerAvatar.photonView
            && ___playerAvatar.photonView.Owner is { } player && muted.Contains(player))
            ___overrideVolumeMuteTimer = Math.Max(___overrideVolumeMuteTimer, 0.1f);
    }
}
