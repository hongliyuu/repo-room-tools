using System.Collections.Generic;
using HarmonyLib;
using Photon.Realtime;

namespace RoomTools.Game;

internal sealed class ReturningPlayerState
{
    private static readonly AccessTools.FieldRef<PlayerAvatar, bool> Dead =
        AccessTools.FieldRefAccess<PlayerAvatar, bool>("deadSet");
    private static readonly AccessTools.FieldRef<PlayerHealth, int> Health =
        AccessTools.FieldRefAccess<PlayerHealth, int>("health");
    private static readonly AccessTools.FieldRef<PlayerHealth, bool> HealthReady =
        AccessTools.FieldRefAccess<PlayerHealth, bool>("healthSet");

    private readonly Dictionary<Player, (bool Dead, int? Health)> observed = new();
    private readonly Dictionary<string, (bool Dead, int? Health)> departed = new();

    // 此状态只在同一个场景实例有效。原版处理新关卡的出生和血量。
    internal void Clear()
    {
        observed.Clear();
        departed.Clear();
    }

    // Photon 可能先销毁角色，再通知房主玩家离开。保留最近一次已初始化的状态。
    internal void Observe(Player player, PlayerAvatar avatar)
    {
        if (!SemiFunc.RunIsLevel() || PlayerBans.Account(player) == null)
            return;

        var health = avatar.playerHealth;
        bool dead = Dead(avatar);
        if (dead || (health && HealthReady(health)))
            observed[player] = (dead, dead ? null : Health(health));
    }

    // 重连尚未完成就退出时，保留第一次离场的状态，避免初始角色覆盖它。
    internal void PlayerLeft(Player player)
    {
        if (observed.Remove(player, out var state) && PlayerBans.Account(player) is { } account)
            departed.TryAdd(account, state);
    }

    // 在原版同步统计字典前还原血量。Steam ID 仅用于定位该玩家在游戏内的统计项。
    internal bool PrepareHealth(PlayerAvatar avatar)
    {
        if (GetAccount(avatar) is not { } account || !departed.TryGetValue(account, out var state)
            || state.Health is not { } health || health <= 0)
            return true;

        string statsId = SemiFunc.PlayerGetSteamID(avatar);
        if (string.IsNullOrEmpty(statsId) || !StatsManager.instance)
            return false;

        StatsManager.instance.SetPlayerHealth(statsId, health, false);
        return true;
    }

    // 后来者到达可操作阶段后才走原版死亡流程，避免抢占开场和退场状态机。
    internal void RestoreDeath(PlayerAvatar avatar)
    {
        if (GetAccount(avatar) is not { } account || !departed.TryGetValue(account, out var state))
            return;

        if (state.Dead && !Dead(avatar))
            avatar.PlayerDeath(-1);

        if (!state.Dead || Dead(avatar))
            departed.Remove(account);
    }

    private static string? GetAccount(PlayerAvatar avatar) =>
        RoomControls.HostRoom is { } room && SemiFunc.RunIsLevel() && avatar && avatar.photonView
        && avatar.photonView.Owner is { IsInactive: false, IsLocal: false } owner
        && ReferenceEquals(room.GetPlayer(owner.ActorNumber), owner) ? PlayerBans.Account(owner) : null;
}
