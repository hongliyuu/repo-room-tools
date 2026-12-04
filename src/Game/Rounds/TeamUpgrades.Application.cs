using System;
using System.Collections.Generic;
using System.Linq;
using Photon.Pun;
using Photon.Realtime;

namespace RoomTools.Game;

internal sealed partial class TeamUpgrades
{
    private void SetTeamLevel(int index, int level, string? purchaser = null, int? previousHealth = null)
    {
        var attribute = Attributes[index];
        var levels = attribute.Levels(StatsManager.instance);
        var applied = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (avatar, id) in Players())
        {
            if (!applied.Add(id) || HasTemporary(index, id))
                continue;
            var previous = levels.GetValueOrDefault(id);
            if (previous != level)
                SetPlayerLevel(attribute, avatar, id, previous, level, id == purchaser ? previousHealth : null);
            else if (id == purchaser)
                PunManager.instance.UpdateStat(attribute.Stat, id, level);
        }

        // Keep participants already represented in the save aligned even if they disconnected.
        foreach (string id in levels.Keys.Union(StatsManager.instance.playerNames.Keys).ToArray())
        {
            if (HasTemporary(index, id))
                continue;
            if (!applied.Contains(id) || level == 0)
                levels[id] = level;
        }
        rules[index].TeamLevel = level;
    }

    private void SetPlayerLevel(Attribute attribute, PlayerAvatar avatar, string id, int previous, int level,
        int? previousHealth)
    {
        var manager = PunManager.instance;
        bool initializing = multiplayer && LateJoining.Instance?.IsJoining(avatar) == true;
        int delta = level - previous;
        if (attribute.IsHealth && !initializing && avatar.playerHealth
            && HealthSet?.GetValue(avatar.playerHealth) is true && Health?.GetValue(avatar.playerHealth) is int hp)
        {
            int maxHealth = 100 + 20 * level;
            int health = Math.Min(previousHealth ?? hp, maxHealth);
            // The native negative health upgrade invokes Hurt on the owner.
            if (multiplayer)
                avatar.photonView.RPC(nameof(PlayerHealth.UpdateHealthRPC), RpcTarget.All, health, maxHealth, false, false);
            else
                avatar.playerHealth.UpdateHealthRPC(health, maxHealth, false, false, default);
        }
        else if (!initializing && !attribute.IsHealth)
        {
            if (multiplayer)
                manager.GetComponent<PhotonView>().RPC(nameof(PunManager.TesterUpgradeCommandRPC), RpcTarget.All,
                    id, attribute.Name, delta);
            else
                manager.TesterUpgradeCommandRPC(id, attribute.Name, delta, default);
        }

        // Publish the exact saved value as well as applying the vanilla live effect.
        manager.UpdateStat(attribute.Stat, id, level);
        attribute.Levels(StatsManager.instance)[id] = level;
    }

    private static IEnumerable<(PlayerAvatar Avatar, string Id)> Players()
    {
        if (!GameDirector.instance || !GameManager.instance)
            yield break;

        bool online = GameManager.Multiplayer();
        foreach (var avatar in SemiFunc.PlayerGetAll())
        {
            if (!avatar || (online && (!avatar.photonView || avatar.photonView.Owner is not { IsInactive: false })))
                continue;
            string id = SemiFunc.PlayerGetSteamID(avatar);
            if (!string.IsNullOrEmpty(id))
                yield return (avatar, id);
        }
    }

    // 原版发送玩家属性快照前，先把共享等级和适用上限写进游戏属性表。
    internal void PrepareNativeSnapshot()
    {
        if (!HasAuthority || !StatsManager.instance || !RequiresPlayerIdentity)
            return;
        RefreshSession();
        bool preparingScene = InRun && LevelGenerator.Instance && !LevelGenerator.Instance.Generated;
        var players = Players().ToArray();
        for (int i = 0; i < Attributes.Length; i++)
        {
            var rule = rules[i];
            if (!preparingScene && (!Shared || rule.TeamLevel.HasValue))
                continue;
            var levels = Attributes[i].Levels(StatsManager.instance);
            if (Shared)
            {
                int level = ClampLevel(rule.TeamLevel ?? levels.Values.DefaultIfEmpty().Max(), rule.Limit);
                rule.TeamLevel = level;
                foreach (var id in levels.Keys.Union(StatsManager.instance.playerNames.Keys).ToArray())
                    if (!HasTemporary(i, id))
                        levels[id] = level;
            }
            else if (rule.Limit > 0)
            {
                foreach (var id in levels.Keys.ToArray())
                    levels[id] = ClampLevel(levels[id], rule.Limit);
            }
            foreach (var (_, id) in players)
                PreparePlayer(i, id, broadcast: false);
        }
    }

    internal void PreparePlayer(PlayerAvatar avatar)
    {
        string id = SemiFunc.PlayerGetSteamID(avatar);
        if (HasAuthority && InRun && StatsManager.instance && !string.IsNullOrEmpty(id))
        {
            RefreshSession();
            for (int i = 0; i < Attributes.Length; i++)
                PreparePlayer(i, id, broadcast: false);
        }
    }

    internal void OnPlayerEntered(Player player)
    {
        if (PlayerBans.Instance?.IsBanned(player) == true)
            return;
        if (!HasAuthority || !InRun || !StatsManager.instance || !PunManager.instance || player.IsLocal
            || player.IsInactive || string.IsNullOrEmpty(player.UserId))
            return;
        if (!PunManager.instance.TryGetComponent<PhotonView>(out var view) || view.ViewID == 0)
            return;
        RefreshSession();
        for (int i = 0; i < Attributes.Length; i++)
            PreparePlayer(i, player.UserId, broadcast: true);
    }

    private static int HostLevel(int index)
    {
        var levels = Attributes[index].Levels(StatsManager.instance);
        var host = SemiFunc.PlayerAvatarLocal();
        string id = host ? SemiFunc.PlayerGetSteamID(host) : string.Empty;
        return string.IsNullOrEmpty(id) ? 0 : levels.GetValueOrDefault(id);
    }

    private void PreparePlayer(int index, string id, bool broadcast)
    {
        var rule = rules[index];
        var attribute = Attributes[index];
        var levels = attribute.Levels(StatsManager.instance);
        bool known = levels.TryGetValue(id, out int current);
        // 临时值优先于共享基准，不受该属性上限影响，但仍限制在游戏等级范围内。
        int level = temporary.TryGetValue((id, index), out var temp)
            ? Math.Min(temp.Level, attribute.Maximum)
            : ClampLevel(Shared ? HostLevel(index)
                : known ? current : rule.TeamLevel ?? current, rule.Limit);
        if (level == current && (!broadcast || !(rule.TeamLevel.HasValue || (known && rule.Limit > 0))))
            return;
        if (broadcast)
            PunManager.instance.UpdateStat(attribute.Stat, id, level);
        levels[id] = level;
    }

}
