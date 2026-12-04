using System;
using HarmonyLib;
using RoomTools.UI.Menu;
using UnityEngine;

namespace RoomTools.Game;

internal static class NativeMenu
{
    private static readonly AccessTools.FieldRef<MenuManager, MenuPage> CurrentPage =
        AccessTools.FieldRefAccess<MenuManager, MenuPage>("currentMenuPage");

    internal static RoomToolsWindow? Window { get; set; }
    internal static Func<bool>? IsCapturingShortcut { get; set; }
    internal static Func<bool>? IsOpeningShortcut { get; set; }
    internal static bool OwnsGameplayInput { get; set; }
    internal static int LastCloseFrame { get; set; } = -1;
    internal static bool BlocksGameInput => LastCloseFrame == Time.frameCount
        || OwnsGameplayInput || Window?.BlocksMouseInput() == true || IsCapturingShortcut?.Invoke() == true;

    internal static MenuPage? GetCurrentPage() =>
        MenuManager.instance ? CurrentPage(MenuManager.instance) : null;

    internal static bool IsAvailablePage(MenuPage? page)
    {
        if (!page || !page.isActiveAndEnabled)
            return false;

        if (page.menuPageIndex == MenuPageIndex.Main)
            return true;

        return page.menuPageIndex is MenuPageIndex.Escape or MenuPageIndex.Lobby && GameManager.instance;
    }

    internal static bool CanOpenInRun() =>
        MenuManager.instance && !GetCurrentPage() && RunManager.instance && RunManager.instance.levelCurrent
        && GameManager.instance && GameDirector.instance && CursorManager.instance
        && GameDirector.instance.currentState is GameDirector.gameState.Main or GameDirector.gameState.Death
        && !SemiFunc.MenuLevel();

    internal static void ShowRoomToolsCursor(bool duringLoading = false)
    {
        if (!duringLoading && CursorManager.instance)
            CursorManager.instance.Unlock(0.1f);
        else
            Cursor.lockState = CursorLockMode.None;
        if (MenuCursor.instance)
            MenuCursor.instance.OverrideHide(0.1f);
        Cursor.visible = true;
    }

    internal static void RestoreGameCursor(bool wasVisible, CursorLockMode lockMode)
    {
        if (MenuCursor.instance)
            MenuCursor.instance.OverrideHideReset();
        Cursor.lockState = lockMode;
        Cursor.visible = wasVisible;
    }

}
