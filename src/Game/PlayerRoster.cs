using System.Collections.Generic;
using Photon.Pun;
using RoomTools.Features.Players;

namespace RoomTools.Game;

internal static class PlayerRoster
{
    internal static void ReadInto(List<PlayerSummary> players)
    {
        players.Clear();
        if (PhotonNetwork.InRoom)
        {
            foreach (var player in PhotonNetwork.PlayerList)
                players.Add(new PlayerSummary(player.NickName, player.IsMasterClient));
            return;
        }

        if (GameManager.Multiplayer() || !GameDirector.instance)
            return;

        foreach (var avatar in SemiFunc.PlayerGetAll())
        {
            if (avatar)
                players.Add(new PlayerSummary(SemiFunc.PlayerGetName(avatar), true));
        }
    }
}
