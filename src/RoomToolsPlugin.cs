using System.Collections.Generic;
using System.Globalization;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using RoomTools.Features.Players;
using RoomTools.Features.Settings;
using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RoomTools;

[BepInPlugin(PluginId, "RoomTools", "0.0.1")]
public sealed class RoomToolsPlugin : BaseUnityPlugin
{
    private const string PluginId = "hongliyuu.roomtools";
    private readonly List<PlayerSummary> roster = new();
    private Harmony? harmony;
    private RoomToolsWindow? window;
    private ConfigEntry<KeyboardShortcut> toggleShortcut = null!;
    private PlayersPage playersPage = null!;
    private SettingsPage settingsPage = null!;
    private MenuPage? menuPage;
    private MenuPage? openedPause;
    private float nextRefresh;
    private bool wasCursorVisible;

#if ROOMTOOLS_MOUSE_DIAGNOSTICS
    private MouseDiagnostics? mouseDiagnostics;
#endif

    private void Awake()
    {
        toggleShortcut = Config.Bind("Input", "ToggleMenu", new KeyboardShortcut(KeyCode.Insert),
            "Keyboard shortcut to open or close RoomTools.");
        string language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        var text = new UiText(language);
        playersPage = new PlayersPage(text);
        settingsPage = new SettingsPage(text, toggleShortcut);
        window = new RoomToolsWindow(transform, text["close"], text["players"], text["settings"], playersPage, settingsPage);
#if ROOMTOOLS_MOUSE_DIAGNOSTICS
        mouseDiagnostics = new MouseDiagnostics(Logger, window.DiagnosticRoot);
        Logger.LogInfo("[MouseDiag] Mouse diagnostics enabled.");
#endif
        window.Closed += OnWindowClosed;
        NativeMenu.Window = window;
        NativeMenu.IsCapturingShortcut = () => window.IsOpen && settingsPage.IsCapturing;
        SceneManager.activeSceneChanged += OnSceneChanged;
        harmony = new Harmony(PluginId);
        harmony.PatchAll(typeof(RoomToolsPlugin).Assembly);
        Logger.LogInfo("RoomTools player list initialized.");
    }

#if ROOMTOOLS_MOUSE_DIAGNOSTICS
    private void Update()
    {
        if (window?.IsOpen == true)
            mouseDiagnostics?.Poll();
    }
#endif

    private void LateUpdate()
    {
        if (window == null)
            return;

        var page = NativeMenu.GetAvailablePage();
        if (menuPage != page)
            window.Close();
        menuPage = page;

        bool capturedInput = window.IsOpen && settingsPage.PollCapture();
        if (!capturedInput && toggleShortcut.Value.IsDown())
        {
            if (window.IsOpen)
                window.Close();
            else if (NativeMenu.LastCloseFrame != Time.frameCount && SemiFunc.NoTextInputsActive())
                OpenWindow();
        }

        if (!window.IsOpen)
            return;

        window.BlocksMouseInput();
        NativeMenu.ShowRoomToolsCursor();
        if (!capturedInput && UnityInput.Current.GetKeyDown(KeyCode.Escape))
        {
            window.Close();
            return;
        }

        if (Time.unscaledTime < nextRefresh)
            return;

        nextRefresh = Time.unscaledTime + 0.5f;
        if (menuPage!.menuPageIndex == MenuPageIndex.Main)
            roster.Clear();
        else
            PlayerRoster.ReadInto(roster);
        playersPage.SetPlayers(roster);
    }

    private void OpenWindow()
    {
        if (!menuPage)
        {
            openedPause = NativeMenu.TryOpenPause();
            if (!openedPause)
                return;
            menuPage = openedPause;
        }

        settingsPage.Refresh();
        wasCursorVisible = Cursor.visible;
        window!.Open();
        Logger.LogDebug($"RoomTools opened from {menuPage.menuPageIndex}.");
    }

    private void OnWindowClosed()
    {
        NativeMenu.RestoreGameCursor(wasCursorVisible);
        settingsPage.Refresh();
        NativeMenu.LastCloseFrame = Time.frameCount;
        nextRefresh = 0;
        if (openedPause is { } page)
            NativeMenu.ClosePauseIfCurrent(page);
        openedPause = null;
    }

    private void OnSceneChanged(Scene previous, Scene current)
    {
        menuPage = null;
        openedPause = null;
        window?.Close();
    }

    private void OnDestroy()
    {
        SceneManager.activeSceneChanged -= OnSceneChanged;
        harmony?.UnpatchSelf();
        window?.Close();
        window?.Dispose();
        if (NativeMenu.Window == window)
        {
            NativeMenu.Window = null;
            NativeMenu.IsCapturingShortcut = null;
        }
    }
}
