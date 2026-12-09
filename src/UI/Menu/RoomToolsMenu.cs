using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using Photon.Pun;
using Photon.Realtime;
using RoomTools.Features.Changelog;
using RoomTools.Features.Display;
using RoomTools.Features.Enemies;
using RoomTools.Features.Items;
using RoomTools.Features.Mods;
using RoomTools.Features.Vehicles;
using RoomTools.Features.Players;
using RoomTools.Features.Rooms;
using RoomTools.Features.Rounds;
using RoomTools.Features.Saves;
using RoomTools.Features.Settings;
using RoomTools.Features.Spawning;
using RoomTools.Features.Upgrades;
using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI.Controls;
using RoomTools.UI.Controls.Fields;
using RoomTools.UI.Styling;
using UnityEngine;
using UnityEngine.UIElements;
using Cursor = UnityEngine.Cursor;

namespace RoomTools.UI.Menu;

internal sealed class RoomToolsMenu : IDisposable
{
    private readonly ConfigFile config;
    private readonly ManualLogSource logger;
    private readonly Transform parent;
    private readonly LoadingStatus loadingStatus;
    private readonly LateJoining lateJoining;
    private readonly LabelSettings labelSettings;
    private readonly MinimapSettings minimapSettings;
    private readonly EnemyHealthSync enemyHealthSync;
    private readonly ConfigEntry<KeyboardShortcut> toggleShortcut;
    private readonly ConfigEntry<KeyboardShortcut> rosterShortcut;
    private readonly ConfigEntry<bool> rosterShortcutEnabled;
    private readonly ConfigEntry<string> languagePreference;
    private readonly ConfigEntry<string> themePreference;
    private readonly ConfigEntry<int> interfaceScale;
    private readonly ConfigEntry<int> roomCapacity;
    private readonly MatchStatusSettings matchStatusSettings;
    private readonly ChangelogDocument changelog;
    private readonly ChangelogUpdateCheck updateCheck;
    private readonly ConfigEntry<string> seenChangelogVersion;
    private readonly List<Func<UiText, (string Caption, string Icon, VisualElement Page)>> pageFactories = new();
    private readonly List<(VisualElement Element, Action? Refresh, Action? Reset, Action? Close)> watchedPages = new();
    private readonly List<PlayerSummary> roster = new();
    private readonly Dictionary<int, string> knownPlayers = new();
    private Room? knownRoom;
    private RoomToolsWindow? window;
    private ShortcutCapture shortcutCapture = null!;
    private PlayersPage playersPage = null!;
    private RoomPage roomPage = null!;
    private EnemiesPage enemiesPage = null!;
    private LoadingPanel loadingPanel = null!;
    private MatchStatusHud matchStatusHud = null!;
    private WorldLabels worldLabels = null!;
    private Minimap minimap = null!;
    private MenuPage? menuPage;
    private float nextRefresh;
    private bool wasCursorVisible;
    private CursorLockMode previousCursorLock;
    private bool loadingCursor;
    private bool capturedInput;
    private string? settingsSaveFailure;
    private int settingsIndex = -1;
    private bool announcedChangelog;
#if ROOMTOOLS_MOUSE_DIAGNOSTICS
    private MouseDiagnostics? mouseDiagnostics;
#endif

    internal RoomToolsMenu(ConfigFile config, ManualLogSource logger, Transform parent, LoadingStatus loadingStatus,
        LateJoining lateJoining, LabelSettings labelSettings, MinimapSettings minimapSettings, EnemyHealthSync enemyHealthSync,
        ChangelogDocument changelog)
    {
        this.config = config;
        this.logger = logger;
        this.parent = parent;
        this.loadingStatus = loadingStatus;
        this.lateJoining = lateJoining;
        this.labelSettings = labelSettings;
        this.minimapSettings = minimapSettings;
        this.enemyHealthSync = enemyHealthSync;
        this.changelog = changelog;
        updateCheck = new ChangelogUpdateCheck(changelog.CurrentVersion);

        toggleShortcut = config.Bind("Input", "ToggleMenu", new KeyboardShortcut(KeyCode.Insert),
            "Keyboard shortcut to open or close RoomTools.");
        rosterShortcut = config.Bind("Input", "RoomRoster", new KeyboardShortcut(KeyCode.LeftAlt),
            "Hold to show the loading and room player panel during gameplay.");
        rosterShortcutEnabled = config.Bind("Input", "RoomRosterEnabled", true,
            "Allow the shortcut to show the loading and room player panel during gameplay.");
        languagePreference = config.Bind("Interface", "Language", UiLanguage.Auto, new ConfigDescription(
            "RoomTools display language.", new AcceptableValueList<string>(UiLanguage.PreferenceIds)));
        themePreference = config.Bind("Interface", "Theme", UiTheme.Default.Key, new ConfigDescription(
            "RoomTools interface color scheme.", new AcceptableValueList<string>(UiTheme.Keys)));
        interfaceScale = config.Bind("Interface", "ScalePercent", SettingsPage.DefaultScale, new ConfigDescription(
            "RoomTools interface scale in percent.", new AcceptableValueList<int>(SettingsPage.ScalePresets)));
        roomCapacity = config.Bind("Room", "Capacity", 6, new ConfigDescription(
            "Saved room player limit.", new AcceptableValueRange<int>(1, 20)));
        matchStatusSettings = new MatchStatusSettings(config);
        seenChangelogVersion = config.Bind("Changelog", "SeenVersion", string.Empty,
            "Last plugin version whose changelog was opened; empty means no read version yet.");
        // 首次安装没有已读版本，直接记下当前版本作为基线，之后的版本升级才会提示。
        if (seenChangelogVersion.Value.Length == 0)
            seenChangelogVersion.Value = changelog.CurrentVersion;
    }

    internal UiText Text { get; private set; } = null!;
    internal bool IsOpen => window?.IsOpen == true;
    internal bool IsEnemyListVisible => IsOpen && enemiesPage.panel != null;

    internal void AddRoom(ConfigEntry<bool> preventDeletion, ConfigEntry<bool> restartAfterWipe, RoomActivity activity) =>
        AddPage<RoomPage>("room", "home", (text, previous) =>
    {
        var saves = new SaveSettingsPage(text, preventDeletion, restartAfterWipe);
        roomPage = new RoomPage(text, logger, saves, lateJoining, activity, matchStatusSettings, roomCapacity,
            shortcutCapture, rosterShortcut, rosterShortcutEnabled, Notify);
        roomPage.Tabs.Select(previous?.Tabs.Selected ?? 0);
        return roomPage;
    });

    internal void AddPlayers(PlayerActions actions, ReviveRules rules, PlayerBans bans, RoomAdmins admins,
        RoomActivity activity, PlayerAbilities abilities) => AddPage<PageTabs>("players", "user", (text, previous) =>
    {
        playersPage = new PlayersPage(text, actions, bans, activity, admins, abilities, shortcutCapture, Notify);
        playersPage.RegisterCallback<AttachToPanelEvent>(_ => InvalidatePlayers());
        var bansPage = new BansPage(text, bans, admins, Notify);
        Watch(playersPage, reset: playersPage.ClearSelection);
        Watch(bansPage, bansPage.Refresh);
        return Tabs(text, "players", previous,
            (text["playersOnline"], playersPage), (text["playersBans"], bansPage));
    });

    internal void AddGameplay(ConfigEntry<int> stock, ShopDrawRules draw, ManualExtraction extraction,
        DepartureGate departure,
        BatteryRules battery, ChargingStationRules station,
        TeamUpgrades upgrades, RoomStateSync roomSync, ReviveRules reviveRules, CrouchHealRules crouchHeal,
        RoomActivity activity) =>
        AddPage<PageTabs>("gameplay", "store", (text, previous) =>
        {
            var round = new RoundPage(text, logger, new ShopPage(text, logger, stock, draw, activity, Notify), extraction, departure, activity, Notify);
            var upgradePage = new UpgradesPage(text, upgrades, roomSync, logger, activity, Notify);
            var revivePage = new PlayerAbilitiesPage(text, reviveRules, crouchHeal);
            var powerPage = ItemRulesPage.Power(text, battery, station);
            Watch(round, round.Refresh, round.Reset);
            Watch(upgradePage, upgradePage.Refresh);
            Watch(powerPage, powerPage.Refresh);
            return Tabs(text, "gameplay", previous,
                (text["round"], round), (text["upgrades"], upgradePage), (text["reviveRules"], revivePage),
                (text["itemPowerAndCharging"], powerPage));
        });

    internal void AddEnemies(ConfigEntry<int> multiplier, EnemyOrbRules orbs) =>
        AddPage<PageTabs>("spawnEnemies", "skull", (text, previous) =>
    {
        enemiesPage = new EnemiesPage(text, enemyHealthSync, logger, Notify);
        var enemySpawn = new SpawnPage(text, SpawnCatalog.Kind.Enemies, logger, Notify);
        var enemySettings = new EnemySettingsPage(text, multiplier, orbs);
        Watch(enemiesPage, enemiesPage.Refresh);
        Watch(enemySpawn, () => enemySpawn.Refresh());
        Watch(enemySettings, enemySettings.Refresh);
        return Tabs(text, "spawnEnemies", previous,
            (text["enemyList"], enemiesPage), (text["spawnMonsters"], enemySpawn),
            (text["enemySettings"], enemySettings));
    });

    internal void AddItems(SceneItemProtection protection) =>
        AddPage<ItemsPage>("items", "treasure", (text, previous) =>
    {
        var items = new ItemsPage(text, config, protection, logger, Notify, previous);
        Watch(items.SceneList, items.SceneList.Refresh, items.SceneList.Reset);
        Watch(items.Protection, items.Protection.Refresh);
        Watch(items.Spawn, () => items.Spawn.Refresh());
        return items;
    });

    internal void AddVehicles(VehicleRules vehicleRules, VehicleCargoRules cargoRules, BatteryRules battery) =>
        AddPage<PageTabs>("vehicles", "cart", (text, previous) =>
    {
        var vehicles = new SceneObjectsList(text, logger, Notify);
        Watch(vehicles, vehicles.Refresh, vehicles.Reset);
        var vehicleSpawn = new SpawnPage(text, SpawnCatalog.Kind.Vehicles, logger, Notify);
        Watch(vehicleSpawn, () => vehicleSpawn.Refresh());
        var vehicleSettings = VehicleSettingsPages.Vehicles(text, vehicleRules, cargoRules, battery);

        return Tabs(text, "vehicles", previous, (text["sceneVehicles"], vehicles),
            (text["spawnVehicles"], vehicleSpawn), (text["vehicleSettings"], vehicleSettings));
    });

    internal void AddLocal(ThirdPersonCamera camera, OutOfBodyCamera outOfBody, PlayerAbilities abilities,
        MinimapSettings minimapSettings) =>
        AddPage<PageTabs>("local", "shirt", (text, previous) =>
    {
        var localAbilities = new LocalAbilitiesPage(text, abilities, shortcutCapture, Notify);
        var appearance = new AppearancePage(text, camera, outOfBody, shortcutCapture);
        var always = new LabelPage(text, labelSettings, shortcutCapture, scanning: false);
        var scan = new LabelPage(text, labelSettings, shortcutCapture, scanning: true);
        var minimapPage = new MinimapPage(text, minimapSettings);
        Watch(always, close: always.CloseColorPickers);
        Watch(scan, close: scan.CloseColorPickers);
        return Tabs(text, "local", previous,
            (text["localAbilities"], localAbilities), (text["appearancePage"], appearance),
            (text["labelsAlways"], always), (text["labelsScan"], scan), (text["minimapPage"], minimapPage));
    });

    internal void AddMods() => AddPage<PageTabs>("modsTitle", "cards", (text, previous) =>
    {
        var mods = new ModsPage(text);
        var recommended = new RecommendedModsPage(text);
        return Tabs(text, "modsTitle", previous,
            (text["modsInstalled"], mods), (text["modsRecommended"], recommended));
    });

    // 打开页面即记住当前版本，侧栏提示随之收起，重启后不再重复提示。
    private void MarkChangelogRead()
    {
        if (ChangelogDocument.IsUnread(seenChangelogVersion.Value, changelog.CurrentVersion))
            seenChangelogVersion.Value = changelog.CurrentVersion;
        window?.SetNavigationBadge(settingsIndex, false);
    }

    internal void AddSettings(ConfigEntry<bool> musicMode, RoomActivity activity, ConfigEntry<bool> loadingPerformanceLog,
        ConfigEntry<bool> loadingPanelLog, ConfigEntry<bool> lateJoinLog)
    {
        settingsIndex = pageFactories.Count;
        AddPage<PageTabs>("settings", "settings", (text, previous) =>
        {
            var settings = new SettingsPage(text, toggleShortcut, shortcutCapture, languagePreference, themePreference, interfaceScale, musicMode,
                percent => window?.SetScale(percent), key => settingsSaveFailure = key, RestoreDefaults);
            var log = new ActivityPage(text, activity, loadingPerformanceLog, loadingPanelLog, lateJoinLog);
            var changelogPage = new ChangelogPage(text, changelog, updateCheck, MarkChangelogRead);
            Watch(log, log.Refresh);
            Watch(changelogPage, changelogPage.Refresh);
            return Tabs(text, "settings", previous, (text["settingsGeneral"], settings), (text["activity"], log),
                (text["changelogTitle"], changelogPage));
        });
    }

    // 恢复配置后重建菜单，让语言、主题、快捷键和各页面立即读取新值。
    private void RestoreDefaults()
    {
        if (!RoomToolsConfigStore.TryRestoreDefaults(config, out var restored))
        {
            Notify(Text["settingsRestoreDefaultsFailed"], false);
            return;
        }

        BuildWindow(UiText.ResolveLanguage(languagePreference.Value), GetTheme());
        Notify(Text.Format("settingsRestoreDefaultsDone", restored), true);
    }

    // 每个菜单登记一次构建方式。重建窗口时用旧页面恢复该菜单自己的选中状态。
    private void AddPage<T>(string caption, string icon, Func<UiText, T?, T> build) where T : VisualElement
    {
        T? previous = null;
        pageFactories.Add(text => (text[caption], icon, previous = build(text, previous)));
    }

    private void Watch(VisualElement element, Action? refresh = null, Action? reset = null, Action? close = null) =>
        watchedPages.Add((element, refresh, reset, close));

    private static PageTabs Tabs(UiText text, string title, PageTabs? previous, params (string, VisualElement)[] tabs)
    {
        var page = new PageTabs(text[title], tabs);
        page.Select(previous?.Selected ?? 0);
        return page;
    }

    internal void Initialize()
    {
        BuildWindow(UiText.ResolveLanguage(languagePreference.Value), GetTheme());
        NativeMenu.IsCapturingShortcut = () => IsOpen && shortcutCapture.IsCapturing;
        NativeMenu.IsOpeningShortcut = IsOpeningShortcut;
    }

    internal void Notify(string message, bool success) => Notify(message, success, duringGameplay: false);

    internal void Notify(string message, bool success, bool duringGameplay) =>
        window?.Notify(message, success, duringGameplay);

    internal void InvalidatePlayers() => nextRefresh = 0;

    // 从本地设置读取配色和语言，沿用同一个重建入口更新整套控件。
    internal void RefreshAppearance()
    {
        var language = UiText.ResolveLanguage(languagePreference.Value);
        var theme = GetTheme();
        if (language != Text.Language || theme != UiStyle.Theme)
            BuildWindow(language, theme);
        // 切换语言或主题可能重建窗口，在新窗口上显示保存失败提示。
        if (settingsSaveFailure is { } key)
        {
            settingsSaveFailure = null;
            Notify(Text[key], false);
        }
    }

    private UiTheme GetTheme() => UiTheme.Options[UiTheme.IndexOf(themePreference.Value)];

    // 重建时恢复窗口大小、位置和当前菜单。
    private void BuildWindow(UiLanguage language, UiTheme theme)
    {
        var layout = window?.Layout;
        bool reopen = window?.IsOpen == true;
        window?.Close();
        window?.Dispose();
        watchedPages.Clear();
        UiStyle.Theme = theme;
        var text = Text = new UiText(language);
        shortcutCapture = new ShortcutCapture(text);
        loadingPanel = new LoadingPanel(text, loadingStatus, rosterShortcut);
        matchStatusHud = new MatchStatusHud(text, matchStatusSettings, toggleShortcut);
        worldLabels = new WorldLabels(text, labelSettings, enemyHealthSync);
        minimap = new Minimap(minimapSettings);
        var pages = pageFactories.Select(build => build(text)).ToArray();
        window = new RoomToolsWindow(parent, text, loadingPanel, matchStatusHud, worldLabels, minimap, layout,
            interfaceScale.Value, pages);
#if ROOMTOOLS_MOUSE_DIAGNOSTICS
        mouseDiagnostics = new MouseDiagnostics(logger, window.DiagnosticRoot);
        logger.LogInfo("[MouseDiag] Mouse diagnostics enabled.");
#endif
        window.Closed += OnWindowClosed;
        NativeMenu.Window = window;
        if (settingsIndex >= 0)
            window.SetNavigationBadge(settingsIndex,
                ChangelogDocument.IsUnread(seenChangelogVersion.Value, changelog.CurrentVersion));
        if (reopen)
            OpenWindow();
    }

#if ROOMTOOLS_MOUSE_DIAGNOSTICS
    internal void PollMouseDiagnostics()
    {
        if (IsOpen)
            mouseDiagnostics?.Poll();
    }
#endif

    // 主窗口关闭时房间状态浮层仍需要更新。
    internal void Refresh(Room? room)
    {
        RefreshMatchStatus();
        if (IsOpen)
            RefreshWindow(room);
    }

    private void RefreshWindow(Room? room)
    {
        roomPage.Refresh(room);
        foreach (var page in watchedPages)
            if (page.Element.panel != null)
                page.Refresh?.Invoke();
        UpdateStatusBar(room);
    }

    // 底部状态栏只展示上下文，不把状态文案当作权限判断来源。
    private void UpdateStatusBar(Room? room)
    {
        if (room == null)
        {
            window!.SetStatusBar(Text["statusNoRoom"], "—", Text["roomLobby"], "—");
            return;
        }

        string identity = RoomControls.HostRoom != null ? Text["statusHost"]
            : RoomAdmins.CanAdminRequest ? Text["statusAdmin"] : Text["statusPlayer"];
        string roomName = MatchStatusHud.DescribeRoomTitle(Text, room);
        string roomState = $"{roomName} · {MatchStatusHud.DescribeOccupancy(Text, room)}";
        string scene = Text[RoomControls.PhaseKey()];
        string sync = RoomControls.HostRoom != null ? Text["statusHostState"]
            : RoomStateSync.HasHostSettings ? Text["statusSynced"] : Text["statusWaitingSync"];
        window!.SetStatusBar(identity, roomState, scene, sync);
    }

    // 处理菜单与加载看板的输入，分别返回对局显示状态和是否可接收对局快捷键。
    internal (bool Gameplay, bool AcceptsGameplayInput) UpdateInput(MenuPage? page, bool refreshRoom)
    {
        var window = this.window!;
        if (window.IsOpen && (menuPage != page
            || (NativeMenu.OwnsGameplayInput ? !NativeMenu.CanOpenInRun() : !NativeMenu.IsAvailablePage(page))))
            window.Close();
        menuPage = page;

        capturedInput = window.IsOpen && shortcutCapture.Poll();
        if (!capturedInput && !window.IsEditingText && toggleShortcut.Value.IsDown())
        {
            if (window.IsOpen)
                window.Close();
            else if (CanOpenWindow(page))
                OpenWindow();
        }

        bool gameplay = !window.IsOpen && !page && GameDirector.instance
            && GameDirector.instance.currentState is GameDirector.gameState.Main or GameDirector.gameState.Death;
        bool waitingForOutro = !window.IsOpen && !page && RoomControls.HostRoom != null
            && lateJoining.Progress.Exists(entry => entry.Stage == "midRunAwaitOutro");
        bool rosterHeld = loadingPanel.ShortcutHeld();
        bool expandRoster = (gameplay || waitingForOutro) && rosterShortcutEnabled.Value && rosterHeld
            && RunManager.instance && RunManager.instance.levelCurrent && !SemiFunc.MenuLevel() && SemiFunc.NoTextInputsActive();
        // 加载看板独立于原版页面接管输入；只避开主窗口打开和失焦，避免点击被整列禁用。
        loadingPanel.Refresh(RoomControls.CurrentRoom, lateJoining, expandRoster, Application.isFocused && !window.IsOpen,
            refreshRoom);
        UpdateLoadingCursor(loadingPanel.Interactive);

        bool acceptsGameplayInput = gameplay && !loadingCursor && !NativeMenu.BlocksGameInput
            && !capturedInput && SemiFunc.NoTextInputsActive();
        return (gameplay, acceptsGameplayInput);
    }

    internal void RefreshWorldLabels(bool gameplay, bool scanPressed)
    {
        worldLabels.Refresh(gameplay, scanPressed);
        // 设置页打开时也保持小地图可见，拖动位置滑条或点重置能立即看到效果。
        minimap.Refresh(gameplay || (window?.IsOpen == true && SemiFunc.RunIsLevel()));
    }

    // 处理主窗口的鼠标与 Esc，只有玩家名单页可见时才轮询名单。
    internal void FinishFrame()
    {
        var window = this.window!;
        if (!window.IsOpen)
        {
            if (window.LoadingOwnsInput && UnityInput.Current.GetKeyDown(KeyCode.Escape))
                window.DismissConfirmation();
            return;
        }

        window.BlocksMouseInput();
        NativeMenu.ShowRoomToolsCursor();
        if (!capturedInput && UnityInput.Current.GetKeyDown(KeyCode.Escape))
        {
            if (!window.DismissConfirmation())
                window.Close();
            return;
        }

        if (playersPage.panel == null || Time.unscaledTime < nextRefresh)
            return;

        RefreshPlayers();
    }

    internal void OnRoomChanged(Room? room)
    {
        ResetScenePages();
        roomPage.Tabs.Select(0);
        if (room != null)
            window?.ShowPage(0);
        nextRefresh = 0;
    }

    internal void OnSceneChanged()
    {
        menuPage = null;
        ResetScenePages();
        loadingPanel.Hide();
        UpdateLoadingCursor(false);
        window?.Close();
    }

    // 清除关联旧房间或关卡对象的选择、确认和标签。
    private void ResetScenePages()
    {
        foreach (var page in watchedPages)
            page.Reset?.Invoke();
        roster.Clear();
        playersPage.SetPlayers(roster);
        worldLabels.Reset();
        minimap.Reset();
    }

    private void RefreshMatchStatus()
    {
        var current = RoomControls.CurrentRoom;
        matchStatusHud.Refresh(current);
        UpdatePlayerPresence(current);
    }

    private void UpdatePlayerPresence(Room? current)
    {
        if (current != knownRoom)
        {
            knownRoom = current;
            knownPlayers.Clear();
            if (current != null)
                foreach (var player in current.Players.Values)
                    knownPlayers[player.ActorNumber] = player.NickName ?? string.Empty;
            return;
        }
        if (current == null)
            return;

        var present = new HashSet<int>();
        foreach (var player in current.Players.Values)
        {
            present.Add(player.ActorNumber);
            string name = player.NickName ?? string.Empty;
            if (!knownPlayers.TryGetValue(player.ActorNumber, out var previous))
            {
                knownPlayers[player.ActorNumber] = name;
                matchStatusHud.ShowPlayerJoined(name);
            }
            else if (previous != name)
                knownPlayers[player.ActorNumber] = name;
        }
        foreach (int actor in knownPlayers.Keys.Where(actor => !present.Contains(actor)).ToArray())
        {
            matchStatusHud.ShowPlayerLeft(knownPlayers[actor]);
            knownPlayers.Remove(actor);
        }
    }

    // 加载看板可操作时暂时接管光标，结束后恢复当时的显示和锁定状态。
    private void UpdateLoadingCursor(bool visible)
    {
        if (visible)
        {
            if (!loadingCursor)
            {
                wasCursorVisible = Cursor.visible;
                previousCursorLock = Cursor.lockState;
                loadingCursor = true;
            }
            NativeMenu.ShowRoomToolsCursor(duringLoading: true);
            return;
        }

        if (loadingCursor)
        {
            loadingCursor = false;
            NativeMenu.RestoreGameCursor(wasCursorVisible, previousCursorLock);
            NativeMenu.LastCloseFrame = Time.frameCount;
        }
    }

    private void RefreshPlayers()
    {
        nextRefresh = Time.unscaledTime + 0.5f;
        if (menuPage && menuPage.menuPageIndex == MenuPageIndex.Main)
            roster.Clear();
        else
            PlayerRoster.ReadInto(roster);
        playersPage.SetPlayers(roster);
    }

    private bool IsOpeningShortcut() => !IsOpen && toggleShortcut.Value.IsDown()
        && CanOpenWindow(NativeMenu.GetCurrentPage());

    // 跳过关闭面板的同一帧，避免同一个按键事件让面板立刻重新打开。
    private static bool CanOpenWindow(MenuPage? page) => NativeMenu.LastCloseFrame != Time.frameCount
        && (NativeMenu.IsAvailablePage(page) || NativeMenu.CanOpenInRun()) && SemiFunc.NoTextInputsActive();

    // 先释放加载看板的光标，再保存原版光标状态，供主窗口关闭时恢复。
    private void OpenWindow()
    {
        UpdateLoadingCursor(false);
        shortcutCapture.Reset();
        RefreshWindow(RoomControls.CurrentRoom);
        wasCursorVisible = Cursor.visible;
        previousCursorLock = Cursor.lockState;
        NativeMenu.OwnsGameplayInput = !menuPage;
        window!.Open();
        logger.LogDebug($"RoomTools opened from {(menuPage ? menuPage.menuPageIndex.ToString() : "gameplay")}.");
        updateCheck.Request();
        if (!announcedChangelog && ChangelogDocument.IsUnread(seenChangelogVersion.Value, changelog.CurrentVersion))
        {
            announcedChangelog = true;
            window.Notify(Text["changelogUnread"], true);
        }
    }

    // 清理操作确认和快捷键录制，再把光标交回游戏。
    private void OnWindowClosed()
    {
        foreach (var page in watchedPages)
            page.Close?.Invoke();
        NativeMenu.OwnsGameplayInput = false;
        NativeMenu.RestoreGameCursor(wasCursorVisible, previousCursorLock);
        shortcutCapture.Reset();
        NativeMenu.LastCloseFrame = Time.frameCount;
        nextRefresh = 0;
    }

    // 热重载只清理本实例挂在原版菜单接入层的回调，避免清掉其他窗口的注册。
    public void Dispose()
    {
        UpdateLoadingCursor(false);
        window?.Close();
        window?.Dispose();
        if (window != null && NativeMenu.Window == window)
        {
            NativeMenu.Window = null;
            NativeMenu.IsCapturingShortcut = null;
            NativeMenu.IsOpeningShortcut = null;
        }
        window = null;
        watchedPages.Clear();
        pageFactories.Clear();
    }
}
