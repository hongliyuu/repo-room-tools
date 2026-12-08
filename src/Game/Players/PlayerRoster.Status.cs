using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;

namespace RoomTools.Game;

internal static partial class PlayerRoster
{
    internal static bool TryHeal(PlayerSummary selected)
    {
        if (!GameManager.instance || !SemiFunc.IsMasterClientOrSingleplayer()
            || !GameDirector.instance || GameDirector.instance.currentState != GameDirector.gameState.Main)
            return false;

        var avatar = ResolveAvatar(selected);
        if (!avatar || GetLife(avatar) != PlayerLife.Alive || TryReadHealth(avatar) is not { } hp || hp.Current >= hp.Max)
            return false;

        avatar.playerHealth.HealOther(hp.Max, true);
        return true;
    }

    internal static bool IsDown(PlayerSummary selected) =>
        ResolveAvatar(selected) is { } avatar && IsTumbling?.GetValue(avatar) is true;

    internal static bool CanKillPlayer(PlayerSummary selected) =>
        GameManager.instance && SemiFunc.IsMasterClientOrSingleplayer()
        && GameDirector.instance && GameDirector.instance.currentState == GameDirector.gameState.Main
        && ResolveAvatar(selected) is { } avatar && GetLife(avatar) == PlayerLife.Alive;

    internal static bool TryKillPlayer(PlayerSummary selected)
    {
        if (!CanKillPlayer(selected) || ResolveAvatar(selected) is not { } avatar)
            return false;
        avatar.photonView.RPC(nameof(PlayerAvatar.PlayerDeathRPC), RpcTarget.All, -1);
        return true;
    }

    internal static bool CanKnockdown(PlayerSummary selected) =>
        GameManager.instance && SemiFunc.IsMasterClientOrSingleplayer()
        && GameDirector.instance && GameDirector.instance.currentState == GameDirector.gameState.Main
        && ResolveAvatar(selected) is { } avatar && !PlayerAbilities.StaggerImmune(avatar)
        && GetLife(avatar) == PlayerLife.Alive
        && Tumble?.GetValue(avatar) is PlayerTumble tumble && tumble;

    internal static bool TryKnockdown(PlayerSummary selected)
    {
        if (!CanKnockdown(selected) || ResolveAvatar(selected) is not { } avatar
            || Tumble?.GetValue(avatar) is not PlayerTumble tumble || !tumble)
            return false;
        tumble.TumbleRequest(true, false);
        tumble.TumbleOverride(true);
        tumble.TumbleOverrideTime(3600f);
        // 抓取时原版会把 override 时间压到 1 秒；stun 用最大值保持，避免倒下后自行起身。
        tumble.TumbleStunTime(3600f);
        return true;
    }

    internal static bool CanStandUp(PlayerSummary selected) =>
        GameManager.instance && SemiFunc.IsMasterClientOrSingleplayer() && IsDown(selected)
        && ResolveAvatar(selected) is { } avatar && Tumble?.GetValue(avatar) is PlayerTumble tumble && tumble;

    internal static bool TryStandUp(PlayerSummary selected)
    {
        if (!CanStandUp(selected) || ResolveAvatar(selected) is not { } avatar
            || Tumble?.GetValue(avatar) is not PlayerTumble tumble || !tumble)
            return false;
        tumble.TumbleOverride(false);
        tumble.TumbleOverrideTime(0f);
        tumble.TumbleRequest(false, false);
        return true;
    }

    internal static bool CanTransferHost(PlayerSummary selected) =>
        GameManager.instance && SemiFunc.IsMasterClientOrSingleplayer() && selected.ActorNumber > 0
        && !selected.IsHost && PlayerAbilities.RoomToolsInstalled(selected) == true
        && PhotonNetwork.CurrentRoom?.GetPlayer(selected.ActorNumber, false)
            is { IsInactive: false } player && player.ActorNumber != PhotonNetwork.LocalPlayer?.ActorNumber;

    internal static bool TryTransferHost(PlayerSummary selected)
    {
        if (!CanTransferHost(selected) || RoomControls.CurrentRoom?.GetPlayer(selected.ActorNumber, false) is not { } player)
            return false;
        return PhotonNetwork.SetMasterClient(player);
    }

    internal static bool CanKick(PlayerSummary selected) => selected.ActorNumber > 0 && !selected.IsHost
        && RoomControls.HostRoom?.GetPlayer(selected.ActorNumber, false) is { } player
        && CanKick(player) && (selected.AccountId == null || selected.AccountId == PlayerBans.Account(player));

    internal static bool CanKick(Player player) => NetworkManager.instance && !player.IsInactive
        && !player.IsMasterClient && !player.IsLocal
        && ReferenceEquals(RoomControls.HostRoom?.GetPlayer(player.ActorNumber, false), player);

    internal static bool TryKick(PlayerSummary selected)
    {
        return CanKick(selected) && RoomControls.HostRoom?.GetPlayer(selected.ActorNumber, false) is { } player
            && TryKick(player);
    }

    // 使用原版房主踢出入口，事件码由游戏统一维护。
    internal static bool TryKick(Player player)
    {
        if (!CanKick(player) || !NetworkManager.instance)
            return false;

        NetworkManager.instance.KickPlayer(player);
        return true;
    }

    internal static bool IsActiveRound() =>
        GameDirector.instance && GameDirector.instance.currentState == GameDirector.gameState.Main
        && RunManager.instance && RunManager.instance.levelCurrent && SemiFunc.RunIsLevel();

    internal static bool HasLivingPlayer() =>
        GameDirector.instance && SemiFunc.PlayerGetAll().Any(avatar => GetLife(avatar) == PlayerLife.Alive);

    internal static PlayerAvatar? ResolveAvatar(PlayerSummary selected)
    {
        bool multiplayer = GameManager.Multiplayer();
        if (multiplayer != (selected.ActorNumber > 0))
            return null;
        if (multiplayer)
        {
            var player = PhotonNetwork.CurrentRoom?.GetPlayer(selected.ActorNumber, false);
            if (player is not { IsInactive: false }
                || selected.AccountId != null && selected.AccountId != PlayerBans.Account(player))
                return null;
        }

        var avatar = FindAvatar(SemiFunc.PlayerGetAll(), selected.ActorNumber, selected.AvatarId);
        return avatar && (!multiplayer || avatar.photonView.Owner?.IsInactive == false) ? avatar : null;
    }

    private static PlayerAvatar? FindAvatar(List<PlayerAvatar>? avatars, int actor, int? requiredAvatarId = null)
    {
        if (avatars == null)
            return null;

        foreach (var avatar in avatars)
        {
            if (!avatar || (requiredAvatarId.HasValue && avatar.GetInstanceID() != requiredAvatarId.Value))
                continue;

            if (actor == 0 || (avatar.photonView && avatar.photonView.OwnerActorNr == actor))
                return avatar;
        }
        return null;
    }

    internal static (float? Distance, int? Ping) ReadDistanceAndPing(Player? player)
    {
        if (player == null)
            return (0f, null);

        if (player.IsLocal)
        {
            int ping = PhotonNetwork.GetPing();
            return (0f, ping > 0 ? ping : null);
        }

        if (player.IsInactive || !GameDirector.instance)
            return (null, null);

        var avatar = FindAvatar(SemiFunc.PlayerGetAll(), player.ActorNumber);
        var local = SemiFunc.PlayerAvatarLocal();
        float? distance = null;
        if (HasDistancePosition(avatar) && HasDistancePosition(local))
        {
            float meters = Vector3.Distance(local!.transform.position, avatar!.transform.position);
            if (float.IsFinite(meters))
                distance = meters;
        }
        return (distance, ReadPing(avatar));
    }

    // 商店和中途加入时 avatar 可能尚未完成出生定位，距离只按存活判断，不依赖 spawned。
    private static bool HasDistancePosition(PlayerAvatar? avatar) =>
        avatar && GetLife(avatar) == PlayerLife.Alive;

    private static int? ReadPing(PlayerAvatar? avatar) =>
        avatar && PlayerPing?.GetValue(avatar) is int ms && ms > 0 ? ms : null;

    private static PlayerSummary Summarize(int actor, PlayerAvatar? avatar, string name, bool isHost, bool inRound,
        string? accountId = null)
    {
        var life = GetLife(avatar);
        int? ping = actor > 0 ? ReadPing(avatar) : null;
        var hp = RunManager.instance && !SemiFunc.RunIsLobbyMenu() ? TryReadHealth(avatar) : null;
        bool appearing = inRound && life == PlayerLife.Dead && IsDeathHeadAppearing(avatar!);
        bool canRevive = inRound && life == PlayerLife.Dead && !appearing;
        bool seen = canRevive && DeathHead?.GetValue(avatar) is PlayerDeathHead head && HeadSeen?.GetValue(head) is true;
        return new PlayerSummary(actor, avatar ? avatar.GetInstanceID() : 0, name, isHost, life, canRevive, seen,
            appearing, ping, hp, accountId, ReadDistance(avatar));
    }

    // 死亡后身体位置不再代表玩家所在，因此只在双方存活且已生成时读距离。
    private static float? ReadDistance(PlayerAvatar? avatar)
    {
        var local = SemiFunc.PlayerAvatarLocal();
        if (!HasDistancePosition(avatar) || !HasDistancePosition(local))
            return null;
        if (avatar == local)
            return 0f;
        float meters = Vector3.Distance(local!.transform.position, avatar!.transform.position);
        return float.IsFinite(meters) ? meters : null;
    }

    private static bool IsDeathHeadAppearing(PlayerAvatar avatar) =>
        DeathHead?.GetValue(avatar) is PlayerDeathHead head && HeadAppearance?.GetValue(head) is float time && time > 0f;

    internal static PlayerDeathHead? GetDeathHead(PlayerAvatar avatar) =>
        DeathHead?.GetValue(avatar) is PlayerDeathHead head && head ? head : null;

    internal static bool IsDisabled(PlayerAvatar avatar) => Disabled?.GetValue(avatar) is true;

    internal static (int Current, int Max)? TryReadHealth(PlayerAvatar? avatar)
    {
        if (!avatar)
            return null;
        if (avatar.playerHealth && HealthSet?.GetValue(avatar.playerHealth) is true
            && Health?.GetValue(avatar.playerHealth) is int current
            && MaxHealth?.GetValue(avatar.playerHealth) is int maximum && maximum > 0)
            return (current, maximum);
        // 商店不生成关卡，血量初始化协程不会完成，改读存档血量。
        if (!SemiFunc.RunIsShop() || !StatsManager.instance)
            return null;
        string steamId = SemiFunc.PlayerGetSteamID(avatar);
        int saved = StatsManager.instance.GetPlayerHealth(steamId);
        if (saved <= 0)
            return null;
        int limit = 100 + StatsManager.instance.GetPlayerMaxHealth(steamId);
        return (Mathf.Clamp(saved, 0, limit), limit);
    }

    internal static PlayerLife GetLife(PlayerAvatar? avatar)
    {
        if (!avatar || DeadSet?.GetValue(avatar) is not bool dead
            || Disabled?.GetValue(avatar) is not bool disabled)
            return PlayerLife.Unknown;
        if (!dead)
            return disabled ? PlayerLife.Unknown : PlayerLife.Alive;

        return disabled && DeathHead?.GetValue(avatar) is PlayerDeathHead head && head
            ? PlayerLife.Dead
            : PlayerLife.Dying;
    }
}