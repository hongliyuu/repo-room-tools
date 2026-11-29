using System;
using System.Reflection;
using HarmonyLib;
using Photon.Pun;
using Photon.Realtime;
using Steamworks;
using Steamworks.Data;

namespace RoomTools.Game;

internal static class RoomControls
{
    private static readonly FieldInfo? CurrentLobby =
        AccessTools.Field(typeof(SteamLobbyManager), "currentLobby");
    private static readonly FieldInfo? WaitingForJoin =
        AccessTools.Field(typeof(MenuPageLobby), "joiningPlayer");

    internal static Room? CurrentRoom => PhotonNetwork.InRoom ? PhotonNetwork.CurrentRoom : null;
    internal static Room? HostRoom => CurrentRoom is { } room && PhotonNetwork.IsMasterClient ? room : null;

    private static bool IsLobby(Room room) => room == HostRoom && GameManager.instance && RunManager.instance
        && SemiFunc.RunIsLobbyMenu() && MenuPageLobby.instance && MenuPageLobby.instance.isActiveAndEnabled;

    internal static bool CanSetCapacity(Room room) => IsLobby(room) || (room == HostRoom && RoundControls.CanEdit);

    internal static bool CanChangeJoining(Room room) => IsLobby(room) && GetSteamLobby(room).HasValue;

    internal static bool CanInvite(Room room) => CanSetCapacity(room) && room.IsOpen
        && GetSteamLobby(room).HasValue && SteamClient.IsValid && SteamUtils.IsOverlayEnabled;

    internal static bool OpenInvite(Room room)
    {
        if (!CanInvite(room))
            return false;

        SteamLobbyManager.instance.OpenSteamOverlayToInvite();
        return true;
    }

    internal static int CapacityLimit => GameManager.instance ? GameManager.instance.maxPlayersPhoton : 0;

    internal static bool SetCapacity(Room room, int capacity)
    {
        if (!CanSetCapacity(room) || capacity < Math.Max(1, room.PlayerCount) || capacity > CapacityLimit)
            return false;

        GameManager.instance.SetMaxPlayers(capacity);
        return room.MaxPlayers == capacity;
    }

    internal static Lobby? GetSteamLobby(Room room)
    {
        var manager = SteamLobbyManager.instance;
        if (manager && CurrentLobby?.GetValue(manager) is Lobby lobby && lobby.Id.IsValid
            && lobby.GetData("RoomName") == room.Name)
            return lobby;
        return null;
    }

    internal static bool SetJoinable(Room room, bool joinable)
    {
        if (!IsLobby(room) || GetSteamLobby(room) is not { } lobby || !lobby.SetJoinable(joinable))
            return false;
        PhotonNetwork.SetRoomOpen(joinable);
        return room.IsOpen == joinable;
    }

    internal static bool CanStart(Room room) => IsLobby(room)
        && RunManager.instance.levelCurrent
        && SteamLobbyManager.instance
        && WaitingForJoin?.GetValue(MenuPageLobby.instance) is false;

    internal static bool Start(Room room)
    {
        if (!CanStart(room))
            return false;

        MenuPageLobby.instance.ButtonStart();
        return true;
    }

    internal static string JoinStatusKey(Room room)
    {
        if (PhaseKey() == "roomTransition")
            return "roomTransition";
        if (!room.IsOpen)
            return SemiFunc.RunIsLobbyMenu() ? "roomClosed" : "roomClosedInRun";
        if (room.MaxPlayers > 0 && room.PlayerCount >= room.MaxPlayers)
            return "roomFull";
        return SemiFunc.RunIsLobbyMenu() ? "roomOpen" : "roomOpenInRun";
    }

    internal static string PhaseKey()
    {
        if (!RunManager.instance || !RunManager.instance.levelCurrent)
            return "roomTransition";
        if (SemiFunc.RunIsLobbyMenu())
            return "roomLobby";
        if (GameDirector.instance && GameDirector.instance.currentState == GameDirector.gameState.Load)
            return "roomTransition";
        if (SemiFunc.RunIsLobby())
            return "roomTruck";
        if (SemiFunc.RunIsShop())
            return "roomShop";
        if (SemiFunc.RunIsLevel())
            return "roomLevel";
        return "roomTransition";
    }
}
