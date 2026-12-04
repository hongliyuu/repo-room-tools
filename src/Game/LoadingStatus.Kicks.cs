using System.Collections.Generic;
using Photon.Realtime;

namespace RoomTools.Game;

internal sealed partial class LoadingStatus
{
    private const float KickTimeout = 5f;
    private readonly List<(Room Room, Player Target, Entry? Loading, float Sent, string Stage, int Wait)> kicks = new();

    internal bool IsKickPending(Player player) =>
        kicks.Exists(kick => ReferenceEquals(kick.Target, player));

    // 确认期间加载阶段可能变化，以当前房主权限和同一个 Photon 玩家为准。
    internal bool TryKick(Room room, Player player, Entry? entry, float now)
    {
        RefreshKicks(now);
        if (!ReferenceEquals(room, RoomControls.HostRoom) || IsKickPending(player)
            || (entry != null && !ReferenceEquals(entry.Player, player))
            || !PlayerRoster.TryKick(player))
            return false;

        kicks.Add((room, player, entry, now, entry?.StageKey ?? "", entry?.Seconds ?? 0));
        return true;
    }

    private void RefreshKicks(float now)
    {
        for (int index = kicks.Count - 1; index >= 0; index--)
        {
            var (room, player, entry, sent, stage, wait) = kicks[index];
            bool sameRoom = ReferenceEquals(room, RoomControls.CurrentRoom);
            bool left = sameRoom && !ReferenceEquals(room.GetPlayer(player.ActorNumber, false), player);
            if (sameRoom && !left && now - sent < KickTimeout)
                continue;

            string result = left ? "loadKickLeft" : "loadKickUnconfirmed";
            if (entry != null)
                entry.KickStatus = result;
            Activity?.Add(entry != null ? "activityLoadKick" : "activityKick", player.NickName, PlayerBans.Account(player),
                result: result, stage: stage, seconds: wait);
            kicks.RemoveAt(index);
        }
    }
}
