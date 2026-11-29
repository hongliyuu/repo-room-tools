using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Photon.Pun;
using RoomTools.Features.Players;

namespace RoomTools.Game;

internal static class PlayerRoster
{
    private static readonly FieldInfo? DeadSet = AccessTools.Field(typeof(PlayerAvatar), "deadSet");
    private static readonly FieldInfo? Disabled = AccessTools.Field(typeof(PlayerAvatar), "isDisabled");
    private static readonly FieldInfo? DeathHead = AccessTools.Field(typeof(PlayerAvatar), "playerDeathHead");
    private static readonly FieldInfo? PlayerPing = AccessTools.Field(typeof(PlayerAvatar), "playerPing");
    private static readonly FieldInfo? Health = AccessTools.Field(typeof(PlayerHealth), "health");
    private static readonly FieldInfo? MaxHealth = AccessTools.Field(typeof(PlayerHealth), "maxHealth");
    private static readonly FieldInfo? HealthSet = AccessTools.Field(typeof(PlayerHealth), "healthSet");

    internal static void ReadInto(List<PlayerSummary> players)
    {
        players.Clear();
        if (!GameManager.instance)
            return;

        var avatars = GameDirector.instance ? SemiFunc.PlayerGetAll() : null;
        bool inRound = IsActiveRound() && SemiFunc.IsMasterClientOrSingleplayer();
        if (GameManager.Multiplayer())
        {
            if (!PhotonNetwork.InRoom)
                return;

            foreach (var player in PhotonNetwork.PlayerList)
            {
                if (!player.IsInactive)
                {
                    int actor = player.ActorNumber;
                    players.Add(Summarize(actor, FindAvatar(avatars, actor), player.NickName, player.IsMasterClient, inRound));
                }
            }
            return;
        }

        if (avatars == null)
            return;

        foreach (var avatar in avatars)
        {
            if (avatar)
                players.Add(Summarize(0, avatar, SemiFunc.PlayerGetName(avatar), true, inRound));
        }
    }

    internal static ReviveResult TryRevive(PlayerSummary selected, int health)
    {
        if (!GameManager.instance || !SemiFunc.IsMasterClientOrSingleplayer())
            return ReviveResult.HostRequired;
        if (!IsActiveRound())
            return ReviveResult.OutsideRound;

        var avatar = ResolveAvatar(selected);
        if (!avatar)
            return ReviveResult.PlayerUnavailable;

        var life = GetLife(avatar);
        if (life == PlayerLife.Alive)
            return ReviveResult.PlayerAlive;
        if (life != PlayerLife.Dead)
            return ReviveResult.PlayerNotReady;

        avatar.Revive(false);
        // The game's RpcTarget.All dispatch also runs the revival on the host immediately.
        if (GetLife(avatar) != PlayerLife.Alive)
            return ReviveResult.Unconfirmed;

        // The vanilla endpoint gives 1 HP to the owner. Apply the remaining amount through its regular heal RPC.
        if (health > 1 && avatar.playerHealth)
            avatar.playerHealth.HealOther(health - 1, false);
        return ReviveResult.Revived;
    }

    internal static bool TryHeal(PlayerSummary selected)
    {
        if (!GameManager.instance || !SemiFunc.IsMasterClientOrSingleplayer() || !IsActiveRound())
            return false;

        var avatar = ResolveAvatar(selected);
        if (!avatar || GetLife(avatar) != PlayerLife.Alive || TryReadHealth(avatar) is not { } hp || hp.Current >= hp.Max)
            return false;

        avatar.playerHealth.HealOther(hp.Max, true);
        return true;
    }

    internal static bool CanKick(PlayerSummary selected) => selected.ActorNumber > 0 && !selected.IsHost
        && NetworkManager.instance && RoomControls.HostRoom?.GetPlayer(selected.ActorNumber, false)
            is { IsInactive: false, IsMasterClient: false };

    internal static bool TryKick(PlayerSummary selected)
    {
        if (!CanKick(selected))
            return false;

        var player = RoomControls.HostRoom?.GetPlayer(selected.ActorNumber, false);
        if (player == null)
            return false;

        NetworkManager.instance.KickPlayer(player);
        return true;
    }

    internal static bool IsActiveRound() =>
        GameDirector.instance && GameDirector.instance.currentState == GameDirector.gameState.Main
        && RunManager.instance && RunManager.instance.levelCurrent && SemiFunc.RunIsLevel();

    internal static PlayerAvatar? ResolveAvatar(PlayerSummary selected)
    {
        bool multiplayer = GameManager.Multiplayer();
        if (multiplayer != (selected.ActorNumber > 0))
            return null;
        if (multiplayer && PhotonNetwork.CurrentRoom?.GetPlayer(selected.ActorNumber, false)
            is not { IsInactive: false })
            return null;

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

    private static PlayerSummary Summarize(int actor, PlayerAvatar? avatar, string name, bool isHost, bool inRound)
    {
        var life = GetLife(avatar);
        int? ping = actor > 0 && avatar && PlayerPing?.GetValue(avatar) is int ms && ms > 0 ? ms : null;
        var hp = RunManager.instance && !SemiFunc.RunIsLobbyMenu() ? TryReadHealth(avatar) : null;
        return new PlayerSummary(actor, avatar ? avatar.GetInstanceID() : 0, name, isHost, life,
            inRound && life == PlayerLife.Dead, ping, hp);
    }

    internal static (int Current, int Max)? TryReadHealth(PlayerAvatar? avatar)
    {
        if (!avatar || !avatar.playerHealth || HealthSet?.GetValue(avatar.playerHealth) is not true
            || Health?.GetValue(avatar.playerHealth) is not int current
            || MaxHealth?.GetValue(avatar.playerHealth) is not int maximum || maximum <= 0)
            return null;
        return (current, maximum);
    }

    private static PlayerLife GetLife(PlayerAvatar? avatar)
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
