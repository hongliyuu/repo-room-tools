using System;
using HarmonyLib;
using RoomTools.UI;
using UnityEngine;

namespace RoomTools.Game;

internal static class NativeMenu
{
    private static readonly AccessTools.FieldRef<MenuManager, MenuPage> CurrentPage =
        AccessTools.FieldRefAccess<MenuManager, MenuPage>("currentMenuPage");

    internal static RoomToolsWindow? Window { get; set; }
    internal static Func<bool>? IsCapturingShortcut { get; set; }
    internal static int LastCloseFrame { get; set; } = -1;
    internal static bool BlocksGameInput => LastCloseFrame == Time.frameCount
        || Window?.BlocksMouseInput() == true || IsCapturingShortcut?.Invoke() == true;

    internal static MenuPage? GetAvailablePage()
    {
        var manager = MenuManager.instance;
        var page = manager ? CurrentPage(manager) : null;
        if (!page || !page.isActiveAndEnabled)
            return null;

        if (page.menuPageIndex == MenuPageIndex.Main)
            return page;

        return page.menuPageIndex is MenuPageIndex.Escape or MenuPageIndex.Lobby
            && GameManager.instance && SemiFunc.IsMasterClientOrSingleplayer() ? page : null;
    }

    internal static MenuPage? TryOpenPause()
    {
        var manager = MenuManager.instance;
        if (!manager || CurrentPage(manager) || !MenuHolder.instance || !RunManager.instance
            || !GameManager.instance || !GameDirector.instance
            || GameDirector.instance.currentState == GameDirector.gameState.Load
            || SemiFunc.MenuLevel() || !SemiFunc.IsMasterClientOrSingleplayer())
            return null;

        return manager.PageOpen(MenuPageIndex.Escape, false);
    }

    internal static void ClosePauseIfCurrent(MenuPage page)
    {
        var manager = MenuManager.instance;
        if (page && manager && CurrentPage(manager) == page)
            page.PageStateSet(MenuPage.PageState.Closing);
    }

    internal static void ShowRoomToolsCursor()
    {
        if (CursorManager.instance)
            CursorManager.instance.Unlock(0.1f);
        if (MenuCursor.instance)
            MenuCursor.instance.OverrideHide(0.1f);
        Cursor.visible = true;
    }

    internal static void RestoreGameCursor(bool wasVisible)
    {
        if (MenuCursor.instance)
            MenuCursor.instance.OverrideHideReset();
        Cursor.visible = wasVisible;
    }

}
