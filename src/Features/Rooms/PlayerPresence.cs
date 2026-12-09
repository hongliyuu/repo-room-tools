using System;
using HarmonyLib;
using Photon.Realtime;
using RoomTools.Game;

namespace RoomTools.Features.Rooms;

// 房内进出以 Photon 回调为准：对比成员快照会漏掉快速进出，也会让提示晚半秒才出现。
internal static class PlayerPresence
{
    internal static event Action<string>? Joined;
    internal static event Action<string>? Left;

    internal static void Install(Harmony harmony)
    {
        harmony.Patch(AccessTools.Method(typeof(NetworkManager), nameof(NetworkManager.OnPlayerEnteredRoom)),
            postfix: new HarmonyMethod(typeof(PlayerPresence), nameof(PlayerEntered)));
        harmony.Patch(AccessTools.Method(typeof(NetworkManager), nameof(NetworkManager.OnPlayerLeftRoom)),
            postfix: new HarmonyMethod(typeof(PlayerPresence), nameof(PlayerLeft)));
    }

    private static void PlayerEntered(Player newPlayer)
    {
        if (newPlayer == null || newPlayer.IsLocal)
            return;
        Joined?.Invoke(newPlayer.NickName ?? string.Empty);
    }

    private static void PlayerLeft(Player otherPlayer)
    {
        if (otherPlayer == null || otherPlayer.IsLocal)
            return;
        Left?.Invoke(otherPlayer.NickName ?? string.Empty);
    }
}
