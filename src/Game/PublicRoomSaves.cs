using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using Photon.Realtime;
using RoomTools.Features.Saves;
using RoomTools.Localization;
using UnityEngine;
using UnityEngine.Events;

namespace RoomTools.Game;

internal static class PublicRoomSaves
{
    private static readonly AccessTools.FieldRef<MenuPage, MenuPage> PageUnder =
        AccessTools.FieldRefAccess<MenuPage, MenuPage>("pageUnderThisPage");
    private static (MenuPage Page, string RoomName, Action<string, string?> Confirm, int PreviousMode)? picker;
    private static (string Slot, List<string> Backups)? pendingLoad;
    private static (string Original, string Published, string? Slot)? pendingRoom;
    private static ConfigEntry<string>? lastRoomName;
    private static bool openingPublicRoomPrompt;
    private static ManualLogSource? logger;
    private static RoomActivity? activity;
    private static Func<UiText>? getText;

    internal static void Install(Harmony harmony, ConfigFile config, ManualLogSource log, RoomActivity records, Func<UiText> text)
    {
        harmony.PatchAll(typeof(CreateRoom));
        harmony.PatchAll(typeof(RoomNamePrompt));
        harmony.PatchAll(typeof(LoadGame));
        harmony.PatchAll(typeof(NewGame));
        harmony.PatchAll(typeof(GoBack));
        harmony.PatchAll(typeof(LoadInsteadOfCreate));
        harmony.PatchAll(typeof(RoomCreationResult));
        lastRoomName = config.Bind("Room", "LastPublicRoomName", string.Empty,
            "The original name entered for the last successfully created public room.");
        logger = log;
        activity = records;
        getText = text;
    }

    private static void Close()
    {
        if (picker is { } open)
        {
            if (open.Page && MenuManager.instance)
            {
                var current = NativeMenu.GetCurrentPage();
                if (current && PageUnder(current) == open.Page)
                {
                    MenuManager.instance.PageReactivatePageUnderThisPage(current);
                    current.PageStateSet(MenuPage.PageState.Closing);
                    current = open.Page;
                }
                if (current == open.Page)
                    MenuManager.instance.PageReactivatePageUnderThisPage(open.Page);
                open.Page.PageStateSet(MenuPage.PageState.Closing);
            }
            if (MainMenuOpen.instance)
                MainMenuOpen.instance.MainMenuSetState(open.PreviousMode);
        }
        picker = null;
    }

    internal static void Uninstall()
    {
        Close();
        pendingRoom = null;
        lastRoomName = null;
        getText = null;
        logger = null;
        activity = null;
    }

    [HarmonyPatch(typeof(MenuPageServerList), nameof(MenuPageServerList.ButtonCreateNew))]
    private static class CreateRoom
    {
        private static void Prefix(out bool __state)
        {
            __state = openingPublicRoomPrompt;
            openingPublicRoomPrompt = getText != null;
        }

        private static void Finalizer(bool __state) => openingPublicRoomPrompt = __state;
    }

    [HarmonyPatch(typeof(MenuManager), nameof(MenuManager.PagePopUpTextInput))]
    private static class RoomNamePrompt
    {
        private static void Prefix(MenuManager __instance, ref string defaultText, ref UnityAction<string> confirmEvent)
        {
            if (!openingPublicRoomPrompt || confirmEvent == null
                || NativeMenu.GetCurrentPage() is not { menuPageIndex: MenuPageIndex.ServerList } serverList)
                return;

            pendingRoom = null;
            if (lastRoomName?.Value is { Length: > 0 } remembered)
                defaultText = remembered;
            var nativeConfirm = confirmEvent;
            confirmEvent = roomName =>
            {
                if (!__instance || NativeMenu.GetCurrentPage() != serverList)
                    return;
                if (getText == null || !MainMenuOpen.instance || !StatsManager.instance)
                {
                    ConfirmNamedRoom(roomName, null);
                    return;
                }

                int previousMode = (int)MainMenuOpen.instance.MainMenuGetState();
                SemiFunc.MainMenuSetMultiplayer();
                var page = __instance.PageOpenOnTop(MenuPageIndex.Saves);
                picker = (page, roomName, ConfirmNamedRoom, previousMode);
            };

            void ConfirmNamedRoom(string roomName, string? slot)
            {
                string published = roomName;
                if (LateJoining.Instance?.PrefixPublicRoomName.Value == true && getText?.Invoke() is { } text)
                    published = text.WithLateJoinPrefix(roomName);
                nativeConfirm(published);
                pendingRoom = (roomName, published, slot);
            }
        }
    }

    [HarmonyPatch]
    private static class RoomCreationResult
    {
        private static readonly AccessTools.FieldRef<DataDirector, string> RequestedRoomName =
            AccessTools.FieldRefAccess<DataDirector, string>("networkServerName");
        private static readonly AccessTools.FieldRef<GameManager, bool> ConnectRandom =
            AccessTools.FieldRefAccess<GameManager, bool>("connectRandom");

        [HarmonyPostfix]
        [HarmonyPatch(typeof(NetworkConnect), nameof(NetworkConnect.OnJoinedRoom))]
        private static void RememberName()
        {
            var attempt = pendingRoom;
            pendingRoom = null;
            // OnJoinedRoom confirms the host entered, and the native request still holds the published name.
            if (attempt is not { } name || lastRoomName is not { } setting
                || RoomControls.HostRoom == null || !GameManager.instance || !ConnectRandom(GameManager.instance)
                || !DataDirector.instance
                || !string.Equals(RequestedRoomName(DataDirector.instance), name.Published, StringComparison.Ordinal))
                return;

            string? slot = name.Slot ?? (StatsManager.instance ? SaveProtectionPatch.ActiveSlot(StatsManager.instance) : null);
            activity?.AddSaveAction("activityPublicRoomSave", true, slot, slot == null ? "activityNewSave" : "roomPublic");

            try
            {
                setting.Value = name.Original;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                logger?.LogWarning($"Could not remember the public room name: {error.Message}");
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(NetworkConnect), nameof(NetworkConnect.OnCreateRoomFailed))]
        private static void OnFailed()
        {
            if (pendingRoom is { } attempt)
                RecordFailure(attempt.Slot);
            pendingRoom = null;
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(NetworkConnect), nameof(NetworkConnect.OnDisconnected))]
        private static void OnDisconnected(DisconnectCause __0)
        {
            // The native create flow can disconnect from its previous session before connecting.
            if (__0 != DisconnectCause.DisconnectByClientLogic)
                OnFailed();
        }
    }

    private static bool IsPicker(MenuPageSaves page) => picker is { } open && open.Page
        && page.gameObject == open.Page.gameObject;

    [HarmonyPatch(typeof(MenuPageSaves), nameof(MenuPageSaves.OnLoadGame))]
    private static class LoadGame
    {
        private static bool Prefix(MenuPageSaves __instance, bool ___currentSaveFileValid,
            string ___currentSaveFileName, List<string> ___currentSaveFileBackups)
        {
            if (!IsPicker(__instance))
                return true;
            if (___currentSaveFileValid && !string.IsNullOrEmpty(___currentSaveFileName))
                ConfirmRoom(___currentSaveFileName, ___currentSaveFileBackups);
            return false;
        }
    }

    [HarmonyPatch(typeof(MenuPageSaves), nameof(MenuPageSaves.OnNewGame))]
    private static class NewGame
    {
        private static bool Prefix(MenuPageSaves __instance, List<MenuElementSaveFile> ___saveFiles)
        {
            if (!IsPicker(__instance) || (__instance.maxSaveFiles > 0 && ___saveFiles.Count >= __instance.maxSaveFiles))
                return true;
            ConfirmRoom(null, null);
            return false;
        }
    }

    [HarmonyPatch(typeof(MenuPageSaves), nameof(MenuPageSaves.OnGoBack))]
    private static class GoBack
    {
        private static bool Prefix(MenuPageSaves __instance)
        {
            if (!IsPicker(__instance))
                return true;
            Close();
            return false;
        }
    }

    private static void ConfirmRoom(string? slot, List<string>? backups)
    {
        if (picker is not { } open || NativeMenu.GetCurrentPage() != open.Page)
            return;

        try
        {
            if (slot != null)
            {
                if (!SaveFiles.HasCheckpoint(Application.persistentDataPath, slot))
                    throw new InvalidOperationException("The selected save is no longer available.");
                pendingLoad = (slot, backups ?? new List<string>());
            }

            // Reuse the original callback so public-room setup keeps the game's ordering.
            open.Confirm(open.RoomName, slot);
            picker = null;
            if (MenuManager.instance)
                MenuManager.instance.PageCloseAll();
            logger?.LogInfo(slot == null ? "Creating a public room with a new save." : $"Creating a public room from save {slot}.");
        }
        catch (Exception error)
        {
            pendingRoom = null;
            RecordFailure(slot);
            logger?.LogWarning($"Could not start a public room from the save picker: {error}");
            if (MenuManager.instance && getText?.Invoke() is { } text)
                MenuManager.instance.PagePopUp(text["room"], Color.red, text["saveActionFailed"], text["close"], false);
        }
        finally
        {
            pendingLoad = null;
        }
    }

    private static void RecordFailure(string? slot) =>
        activity?.AddSaveAction("activityPublicRoomSave", false, slot, slot == null ? "activityNewSave" : "roomPublic");

    [HarmonyPatch(typeof(SemiFunc), nameof(SemiFunc.SaveFileCreate))]
    private static class LoadInsteadOfCreate
    {
        private static bool Prefix()
        {
            if (pendingLoad is not { } save)
                return true;

            pendingLoad = null;
            SemiFunc.SaveFileLoad(save.Slot, save.Backups);
            if (!StatsManager.instance || SaveProtectionPatch.ActiveSlot(StatsManager.instance) != save.Slot)
                throw new InvalidOperationException("The game did not load the selected save.");
            return false;
        }
    }
}
