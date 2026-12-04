using System;
using System.Collections.Generic;
using System.Linq;

namespace RoomTools.Game;

internal sealed partial class TeamUpgrades
{
    private static int FindAttribute(ItemUpgrade item)
    {
        if (!item.isPlayerUpgrade)
            return -1;
        for (int i = 0; i < Attributes.Length; i++)
        {
            if (item.GetComponent(Attributes[i].ItemType))
                return i;
        }
        return -1;
    }

    internal (int Index, string Id, int Before, int? Health)? ReadPurchase(ItemUpgrade item, ItemToggle toggle)
    {
        if (!HasAuthority || !InRun || !StatsManager.instance || !PunManager.instance
            || !(Shared || rules.Any(rule => rule.Limit > 0)))
            return null;
        RefreshSession();
        int index = FindAttribute(item);
        if (index < 0 || (!Shared && rules[index].Limit == 0) || TogglePlayer?.GetValue(toggle) is not int actorViewId)
            return null;
        var buyer = SemiFunc.PlayerAvatarGetFromPhotonID(actorViewId);
        if (buyer == null || !buyer || (multiplayer && (!buyer.photonView || buyer.photonView.Owner is not { IsInactive: false })))
            return null;
        string id = SemiFunc.PlayerGetSteamID(buyer);
        if (string.IsNullOrEmpty(id))
            return null;
        var attribute = Attributes[index];
        int level = attribute.Levels(StatsManager.instance).GetValueOrDefault(id);
        int? hp = attribute.IsHealth && buyer.playerHealth ? Health?.GetValue(buyer.playerHealth) as int? : null;
        return (index, id, level, hp);
    }

    internal void FinishPurchase(int index, string id, int before, int? health)
    {
        var levels = Attributes[index].Levels(StatsManager.instance);
        if (levels.GetValueOrDefault(id) <= before)
            return;
        var rule = rules[index];
        try
        {
            if (Shared)
            {
                int previous = rule.TeamLevel ?? before;
                int target = NextSharedLevel(previous, rule.Limit);
                SetTeamLevel(index, target, id, target == previous ? health : null);
            }
            else if (rule.Limit > 0 && levels[id] > rule.Limit)
            {
                var avatar = SemiFunc.PlayerAvatarGetFromSteamID(id);
                if (avatar)
                    SetPlayerLevel(Attributes[index], avatar, id, levels[id], rule.Limit, health);
            }
        }
        catch (Exception error)
        {
            logger.LogError($"Could not share {Attributes[index].Name} after item use: {error}");
        }
    }

    internal static int NextSharedLevel(int current, int limit) =>
        (limit > 0 && current >= limit) || current == int.MaxValue ? current : current + 1;

}
