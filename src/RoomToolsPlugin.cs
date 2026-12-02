using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using Photon.Realtime;
using RoomTools.Features.Display;
using RoomTools.Features.Enemies;
using RoomTools.Features.Items;
using RoomTools.Features.Players;
using RoomTools.Features.Rooms;
using RoomTools.Features.Rounds;
using RoomTools.Features.Saves;
using RoomTools.Features.Settings;
using RoomTools.Features.Spawning;
using RoomTools.Features.Upgrades;
using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RoomTools;

[BepInPlugin(PluginId, "RoomTools", "0.0.1")]
[BepInDependency(CartCargoScaling.ScalerCoreId, BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency(TeammateCarryPage.CarryFriendId, BepInDependency.DependencyFlags.SoftDependency)]
public sealed class RoomToolsPlugin : BaseUnityPlugin
{
    private const string PluginId = "hongliyuu.roomtools";
    private readonly List<PlayerSummary> roster = new();
    private Harmony? harmony;
    private Harmony? saveProtectionHarmony;
    private Harmony? publicRoomSavesHarmony;
    private Harmony? lateJoiningHarmony;
    private Harmony? lateJoinLevelHarmony;
    private Harmony? teamUpgradeHarmony;
    private Harmony? abilitiesHarmony;
    private Harmony? thirdPersonHarmony;
    private RoomToolsWindow? window;
    private ConfigEntry<KeyboardShortcut> toggleShortcut = null!;
    private ConfigEntry<KeyboardShortcut> rosterShortcut = null!;
    private ConfigEntry<bool> rosterShortcutEnabled = null!;
    private ShortcutCapture shortcutCapture = null!;
    private ConfigEntry<string> languagePreference = null!;
    private ConfigEntry<int> interfaceScale = null!;
    private ConfigEntry<bool> microphoneMusicModeEnabled = null!;
    private MicrophoneMusicMode? microphoneMusicMode;
    private readonly NativePlayerListLayout nativePlayerListLayout = new();
    private ConfigEntry<bool> showRoomStatus = null!;
    private ConfigEntry<int> shopStockPercentage = null!;
    private ShopDrawRules shopDrawRules = null!;
    private string currentLanguage = string.Empty;
    private PlayersPage playersPage = null!;
    private PageTabs playerTabs = null!;
    private PlayerAbilities playerAbilities = null!;
    private ThirdPersonCamera thirdPerson = null!;
    private PlayerAbilitiesPage playerAbilitiesPage = null!;
    private BansPage bansPage = null!;
    private ActivityPage activityPage = null!;
    private PlayerBans playerBans = null!;
    private RoomActivity activity = null!;
    private RoomAdmins roomAdmins = null!;
    private RoomInventory? roomInventory;
    private ReviveRules reviveRules = null!;
    private RoomPage roomPage = null!;
    private RoundPage roundPage = null!;
    private ManualExtraction manualExtraction = null!;
    private SceneItemsPage sceneItemsPage = null!;
    private SceneItemsPage sceneVehiclesPage = null!;
    private SceneItemProtection sceneItemProtection = null!;
    private EnemyOrbRules enemyOrbRules = null!;
    private ItemUtilityRules itemUtility = null!;
    private CartCargoScaling cartCargoScaling = null!;
    private PageTabs itemTabs = null!;
    private PageTabs vehicleTabs = null!;
    private SpawnPage itemSpawnPage = null!;
    private PageTabs enemyTabs = null!;
    private EnemiesPage enemiesPage = null!;
    private SpawnPage enemySpawnPage = null!;
    private ConfigEntry<int> enemySpawnMultiplier = null!;
    private LabelSettings labelSettings = null!;
    private EnemyHealthSync enemyHealthSync = null!;
    private PageTabs labelTabs = null!;
    private WorldLabels worldLabels = null!;
    private SavesPage savesPage = null!;
    private LoadingPanel loadingPanel = null!;
    private RoomStatusOverlay roomStatusOverlay = null!;
    private readonly LoadingStatus loadingStatus = new();
    private RoomStateSync roomStateSync = null!;
    private bool saveProtectionInstalled;
    private LevelGenerator? checkpointCheckedFor;
    private LateJoining? lateJoining;
    private TeamUpgrades teamUpgrades = null!;
    private UpgradesPage upgradesPage = null!;
    private Room? activeRoom;
    private SettingsPage settingsPage = null!;
    private PageTabs settingsTabs = null!;
    private MenuPage? menuPage;
    private float nextRefresh;
    private float nextRoomCheck;
    private bool wasCursorVisible;
    private CursorLockMode previousCursorLock;
    private bool loadingCursor;

#if ROOMTOOLS_MOUSE_DIAGNOSTICS
    private MouseDiagnostics? mouseDiagnostics;
#endif

    // 创建游戏模块和菜单，并把补丁、事件订阅与对应的卸载入口配对。
    private void Awake()
    {
        toggleShortcut = Config.Bind("Input", "ToggleMenu", new KeyboardShortcut(KeyCode.Insert),
            "Keyboard shortcut to open or close RoomTools.");
        rosterShortcut = Config.Bind("Input", "RoomRoster", new KeyboardShortcut(KeyCode.LeftAlt),
            "Hold to show the room roster during gameplay.");
        rosterShortcutEnabled = Config.Bind("Input", "RoomRosterEnabled", true,
            "Allow the shortcut to show the room roster during gameplay.");
        languagePreference = Config.Bind("Interface", "Language", "auto", new ConfigDescription(
            "RoomTools display language.", new AcceptableValueList<string>("auto", "zh", "en")));
        interfaceScale = Config.Bind("Interface", "ScalePercent", 100, new ConfigDescription(
            "RoomTools interface scale in percent.", new AcceptableValueRange<int>(SettingsPage.MinimumScale, SettingsPage.MaximumScale)));
        // 保留旧配置键，升级后继续读取用户原有的麦克风开关偏好。
        microphoneMusicModeEnabled = Config.Bind("Voice", "DisableMicrophoneNoiseSuppression", false,
            "Bypass Photon Voice microphone processing when playing music.");
        var interfaceScaleUpdated = Config.Bind("Interface", "ScaleBaselineUpdated", false,
            "Tracks migration to the smaller default interface scale.");
        var interfaceScaleRebased = Config.Bind("Interface", "ScaleRebasedTo90", false,
            "Tracks migration from the previous interface scale baseline.");
        if (!interfaceScaleRebased.Value)
        {
            int previous = interfaceScale.Value;
            float previousBase = interfaceScaleUpdated.Value ? 0.9f : 1f;
            interfaceScale.Value = previous == 100 ? 100
                : Mathf.RoundToInt(previous * previousBase / RoomToolsWindow.BaseInterfaceScale);
            interfaceScaleUpdated.Value = true;
            interfaceScaleRebased.Value = true;
        }
        showRoomStatus = Config.Bind("Interface", "ShowRoomStatus", false, "Show room status and late join progress on screen.");
        labelSettings = new LabelSettings(Config);
        enemyHealthSync = new EnemyHealthSync();
        enemySpawnMultiplier = Config.Bind("Enemies", "SpawnMultiplier", 1, new ConfigDescription(
            "Enemy count multiplier applied when generating the next level.",
            new AcceptableValueRange<int>(1, EnemyControls.MaximumMultiplier)));
        shopStockPercentage = Config.Bind("Shop", "StockPercentage", ShopStock.PercentPerMultiplier, new ConfigDescription(
            "Stock targets for the next generated shop, in steps of 100%. Values are rounded to the nearest step.",
            new AcceptableValueRange<int>(ShopStock.PercentPerMultiplier, ShopStock.MaximumMultiplier * ShopStock.PercentPerMultiplier)));
        reviveRules = new ReviveRules(Config);
        LateJoining.Instance = lateJoining = new LateJoining(Config, Logger);
        teamUpgrades = new TeamUpgrades(Config, Logger);
        teamUpgradeHarmony = new Harmony($"{PluginId}.teamupgrades");
        try
        {
            TeamUpgradePatches.Install(teamUpgradeHarmony);
            TeamUpgrades.Instance = teamUpgrades;
        }
        catch (System.Exception error)
        {
            teamUpgradeHarmony.UnpatchSelf();
            Logger.LogWarning($"Team upgrade patches are unavailable: {error}");
        }
        harmony = new Harmony(PluginId);
        try
        {
            harmony.PatchAll(typeof(EnemyControls.SpawnCounts));
            EnemyControls.SpawnMultiplier = enemySpawnMultiplier;
        }
        catch (System.Exception error)
        {
            Logger.LogWarning($"Enemy spawn multiplier is unavailable: {error}");
        }
        try
        {
            EnemyControls.InstallProtection(harmony);
        }
        catch (System.Exception error)
        {
            Logger.LogWarning($"Enemy invincibility is unavailable: {error}");
        }
        try
        {
            EnemyControls.InstallFreeze(harmony);
        }
        catch (System.Exception error)
        {
            Logger.LogWarning($"Enemy freeze is unavailable: {error}");
        }
        try
        {
            harmony.PatchAll(typeof(EnemyControls.MenuKillRespawn));
        }
        catch (System.Exception error)
        {
            Logger.LogWarning($"Enemy respawn protection after menu kills is unavailable: {error}");
        }
        activity = new RoomActivity(Logger);
        manualExtraction = new ManualExtraction(Config, Logger, activity);
        try
        {
            manualExtraction.Install(harmony);
        }
        catch (System.Exception error)
        {
            Logger.LogWarning($"Manual extraction is unavailable: {error}");
        }
        abilitiesHarmony = new Harmony($"{PluginId}.abilities");
        playerAbilities = new PlayerAbilities(Config);
        try
        {
            playerAbilities.Install(abilitiesHarmony);
        }
        catch (System.Exception error)
        {
            abilitiesHarmony.UnpatchSelf();
            Logger.LogWarning($"Player abilities are unavailable: {error}");
        }
        playerBans = new PlayerBans(Config, Logger, activity);
        PlayerBans.Install(harmony);
        PlayerMute.Install(harmony);
        microphoneMusicMode = new MicrophoneMusicMode(microphoneMusicModeEnabled);
        microphoneMusicMode.Install(harmony);
        try
        {
            roomInventory = new RoomInventory(Logger);
            harmony.PatchAll(typeof(RoomInventory));
            RoomInventory.Instance = roomInventory;
        }
        catch (System.Exception error)
        {
            Logger.LogWarning($"Inventory drop on departure is unavailable: {error}");
        }
        PlayerBans.Instance = playerBans;
        roomAdmins = new RoomAdmins(Config, Logger, activity, ApplyAdminAction, NotifyAdminResult);
        loadingStatus.Activity = activity;
        lateJoining.Activity = activity;
        try
        {
            harmony.PatchAll(typeof(ShopStock));
            harmony.PatchAll(typeof(ShopFloorStock));
            ShopStock.Percentage = shopStockPercentage;
        }
        catch (System.Exception error)
        {
            Logger.LogWarning($"Shop stock settings are unavailable: {error}");
        }
        sceneItemProtection = new SceneItemProtection(Config);
        try
        {
            sceneItemProtection.Install(harmony);
        }
        catch (System.Exception error)
        {
            Logger.LogWarning($"Scene item damage protection is unavailable: {error}");
        }
        enemyOrbRules = new EnemyOrbRules(Config);
        enemyOrbRules.Install(harmony, Logger);
        itemUtility = new ItemUtilityRules(Config);
        cartCargoScaling = new CartCargoScaling(Config, Logger);
        cartCargoScaling.Install(harmony);
        try
        {
            itemUtility.Install(harmony);
        }
        catch (System.Exception error)
        {
            Logger.LogWarning($"Item and vehicle rules are unavailable: {error}");
        }
        saveProtectionHarmony = new Harmony($"{PluginId}.saveprotection");
        try
        {
            SaveProtectionPatch.Install(saveProtectionHarmony);
            saveProtectionInstalled = true;
        }
        catch (System.Exception error)
        {
            saveProtectionHarmony.UnpatchSelf();
            Logger.LogWarning($"Automatic save protection is unavailable: {error}");
        }
        shopDrawRules = new ShopDrawRules(Config, () => new UiText(currentLanguage),
            (message, success) => window?.Notify(message, success, duringGameplay: true),
            () => window?.IsOpen == false && !NativeMenu.BlocksGameInput && SemiFunc.NoTextInputsActive());
        try
        {
            shopDrawRules.Install(harmony);
        }
        catch (System.Exception error)
        {
            Logger.LogWarning($"Shop draw settings are unavailable: {error}");
        }
        publicRoomSavesHarmony = new Harmony($"{PluginId}.publicroomsaves");
        try
        {
            PublicRoomSaves.Install(publicRoomSavesHarmony, Config, Logger, activity, () => new UiText(currentLanguage));
        }
        catch (System.Exception error)
        {
            publicRoomSavesHarmony.UnpatchSelf();
            Logger.LogWarning($"Public room save selection is unavailable: {error}");
        }
        try
        {
            harmony.PatchAll(typeof(WipeRestartPatch));
            WipeRestartPatch.PollAutomaticRevival = PollAutomaticRevival;
            WipeRestartPatch.RestoreCheckpoint = RestoreCheckpoint;
        }
        catch (System.Exception error)
        {
            Logger.LogWarning($"Restarting the current level after a wipe is unavailable: {error}");
        }
        thirdPerson = new ThirdPersonCamera(Config);
        thirdPersonHarmony = new Harmony($"{PluginId}.thirdperson");
        try
        {
            thirdPerson.Install(thirdPersonHarmony);
        }
        catch (System.Exception error)
        {
            thirdPersonHarmony.UnpatchSelf();
            Logger.LogWarning($"Third-person camera is unavailable: {error}");
        }
        roomStateSync = new RoomStateSync(teamUpgrades, loadingStatus, Config);
        BuildWindow(UiText.ResolveLanguage(languagePreference.Value));
        NativeMenu.IsCapturingShortcut = () => window?.IsOpen == true && shortcutCapture.IsCapturing;
        NativeMenu.IsOpeningShortcut = IsOpeningShortcut;
        SceneManager.activeSceneChanged += OnSceneChanged;
        ModalInputPatches.Install(harmony);
        try
        {
            NativePlayerListLayout.Install(harmony);
            NativePlayerListLayout.Instance = nativePlayerListLayout;
        }
        catch (System.Exception error)
        {
            Logger.LogWarning($"Native player list layout is unavailable: {error}");
        }
        lateJoiningHarmony = new Harmony($"{PluginId}.latejoining");
        try
        {
            LateJoiningPatches.Install(lateJoiningHarmony);
        }
        catch (System.Exception error)
        {
            LateJoining.Instance = null;
            lateJoiningHarmony.UnpatchSelf();
            Logger.LogWarning($"Late joining patches are unavailable: {error}");
        }
        if (LateJoining.IsSupported)
        {
            lateJoinLevelHarmony = new Harmony($"{PluginId}.latejoinlevel");
            try
            {
                lateJoinLevelHarmony.PatchAll(typeof(LateJoinLevelPatches));
            }
            catch (System.Exception error)
            {
                LateJoinLevelPatches.Reset();
                lateJoinLevelHarmony.UnpatchSelf();
                Logger.LogWarning($"In-level joining patches are unavailable: {error}");
            }
        }
        Logger.LogInfo("RoomTools player list initialized.");
    }

    private void BuildWindow(string language)
    {
        var layout = window?.Layout;
        int roomTab = roomPage?.Tabs.Selected ?? 0;
        int playerTab = playerTabs?.Selected ?? 0;
        int roundTab = roundPage?.Tabs.Selected ?? 0;
        int itemTab = itemTabs?.Selected ?? 0;
        int vehicleTab = vehicleTabs?.Selected ?? 0;
        var itemSpawnKind = itemSpawnPage?.Kind ?? SpawnCatalog.Kind.Equipment;
        int enemyTab = enemyTabs?.Selected ?? 0;
        int labelTab = labelTabs?.Selected ?? 0;
        int settingsTab = settingsTabs?.Selected ?? 0;
        bool reopen = window?.IsOpen == true;
        window?.Close();
        window?.Dispose();
        currentLanguage = language;
        var text = new UiText(language);
        shortcutCapture = new ShortcutCapture(text);
        playersPage = new PlayersPage(text, player => RevivePlayer(player, automatic: false),
            player => ApplyPlayerAction(player, "heal", PlayerRoster.TryHeal),
            player => ApplyPlayerAction(player, "kick", PlayerRoster.TryKick),
            CopyPlayerOutfit, playerBans, activity, roomAdmins, MovePlayer, playerAbilities, shortcutCapture, Notify);
        bansPage = new BansPage(text, playerBans, roomAdmins, Notify);
        playerAbilitiesPage = new PlayerAbilitiesPage(text, reviveRules, player => RevivePlayer(player, automatic: false),
            player => ApplyPlayerAction(player, "heal", PlayerRoster.TryHeal), ReturnTeamToTruck, Notify);
        playerTabs = new PageTabs(text["players"], (text["playersOnline"], playersPage),
            (text["playerAbilities"], playerAbilitiesPage), (text["playersBans"], bansPage));
        playerTabs.Select(playerTab);
        var carryPage = new TeammateCarryPage(text);
        activityPage = new ActivityPage(text, activity);
        settingsPage = new SettingsPage(text, toggleShortcut, shortcutCapture,
            languagePreference, interfaceScale, microphoneMusicModeEnabled,
            percent => window?.SetScale(percent));
        settingsTabs = new PageTabs(text["settings"], (text["settingsGeneral"], settingsPage),
            (text["activity"], activityPage));
        settingsTabs.Select(settingsTab);
        savesPage = new SavesPage(text, Logger, activity, () => window?.Close(), saveProtectionInstalled);
        loadingPanel = new LoadingPanel(text, loadingStatus, rosterShortcut);
        roomPage = new RoomPage(text, Logger, savesPage, lateJoining!, showRoomStatus.Value, SetRoomStatusDisplay,
            shortcutCapture, rosterShortcut, rosterShortcutEnabled);
        roomPage.Tabs.Select(roomTab);
        roundPage = new RoundPage(text, Logger, new ShopPage(text, Logger, shopStockPercentage, shopDrawRules, activity),
            manualExtraction, activity, Notify);
        roundPage.Tabs.Select(roundTab);
        upgradesPage = new UpgradesPage(text, teamUpgrades, roomStateSync, Logger, activity);
        sceneItemsPage = new SceneItemsPage(text, sceneItemProtection, Config, Logger, Notify, orbRules: enemyOrbRules);
        sceneVehiclesPage = new SceneItemsPage(text, sceneItemProtection, Config, Logger, Notify, vehiclesOnly: true);
        itemSpawnPage = new SpawnPage(text, itemSpawnKind, Logger, Notify);
        itemTabs = new PageTabs(text["items"], (text["sceneItems"], sceneItemsPage),
            (text["spawnItems"], itemSpawnPage),
            (text["itemBattery"], ItemUtilityPages.Battery(text, itemUtility)));
        itemTabs.Select(itemTab);
        vehicleTabs = new PageTabs(text["vehicles"], (text["sceneVehicles"], sceneVehiclesPage),
            (text["vehicleSettings"], ItemUtilityPages.Vehicles(text, itemUtility)),
            (text["itemCartSettings"], ItemUtilityPages.Cart(text, cartCargoScaling)));
        vehicleTabs.Select(vehicleTab);
        enemiesPage = new EnemiesPage(text, enemySpawnMultiplier, enemyHealthSync, Logger, Notify);
        enemySpawnPage = new SpawnPage(text, SpawnCatalog.Kind.Enemies, Logger, Notify);
        enemyTabs = new PageTabs(text["spawnEnemies"], (text["enemyList"], enemiesPage), (text["spawnMonsters"], enemySpawnPage));
        enemyTabs.Select(enemyTab);
        labelTabs = new PageTabs(text["labelsPage"],
            (text["labelsAlways"], LabelPages.Build(text, labelSettings, shortcutCapture, scanning: false)),
            (text["labelsScan"], LabelPages.Build(text, labelSettings, shortcutCapture, scanning: true)));
        labelTabs.Select(labelTab);
        worldLabels = new WorldLabels(text, labelSettings, enemyHealthSync);
        var appearancePage = new AppearancePage(text, thirdPerson, shortcutCapture);
        roomStatusOverlay = new RoomStatusOverlay(text);
        window = new RoomToolsWindow(transform, text["close"], loadingPanel, roomStatusOverlay, worldLabels, layout, interfaceScale.Value,
            (text["room"], roomPage), (text["players"], playerTabs), (text["round"], roundPage),
            (text["spawnEnemies"], enemyTabs), (text["items"], itemTabs), (text["vehicles"], vehicleTabs),
            (text["appearancePage"], appearancePage), (text["labelsPage"], labelTabs),
            (text["upgrades"], upgradesPage), (text["carryTitle"], carryPage), (text["settings"], settingsTabs));
#if ROOMTOOLS_MOUSE_DIAGNOSTICS
        mouseDiagnostics = new MouseDiagnostics(Logger, window.DiagnosticRoot);
        Logger.LogInfo("[MouseDiag] Mouse diagnostics enabled.");
#endif
        window.Closed += OnWindowClosed;
        NativeMenu.Window = window;
        if (reopen)
            OpenWindow();

        void Notify(string message, bool success) => window?.Notify(message, success);
    }

#if ROOMTOOLS_MOUSE_DIAGNOSTICS
    private void Update()
    {
        if (window?.IsOpen == true)
            mouseDiagnostics?.Poll();
    }
#endif

    // 按帧调度物理交互和输入，每半秒同步房间状态，再用最新状态刷新菜单。
    private void LateUpdate()
    {
        if (window == null)
            return;

        var room = RoomControls.CurrentRoom;
        if (room != activeRoom)
        {
            activeRoom = room;
            EnemyControls.ResetFreezes();
            thirdPerson.Reset();
            reviveRules.Reset();
            playerAbilitiesPage.ResetConfirmation();
            checkpointCheckedFor = null;
            playersPage.ClearSelection();
            playersPage.SetPlayers(System.Array.Empty<PlayerSummary>());
            roundPage.Reset();
            sceneItemsPage.Reset();
            sceneVehiclesPage.Reset();
            worldLabels.Reset();
            roomPage.Tabs.Select(0);
            if (room != null)
                window.ShowPage(0);
            nextRoomCheck = nextRefresh = 0;
        }

        float now = Time.unscaledTime;
        EnemyControls.RefreshFreezes(now);
        bool refreshRoom = now >= nextRoomCheck;
        if (refreshRoom)
        {
            nextRoomCheck = now + 0.5f;
            teamUpgrades.RefreshSession();
            teamUpgrades.RestoreRules();
            string language = UiText.ResolveLanguage(languagePreference.Value);
            if (language != currentLanguage)
                BuildWindow(language);
            roomStateSync.Refresh(now);
            loadingStatus.Refresh(now, roomStateSync.Loading);
            playerBans.Refresh();
            roomAdmins.Refresh();
            shopDrawRules.RefreshRoom();
            RoomInventory.Instance?.Refresh();
            lateJoining?.RefreshAccess(now);
            lateJoining?.RefreshProgress(now);
            PollAutomaticRevival();
            EnsureFirstCheckpoint();
            RefreshRoomStatusOverlay();
            if (window.IsOpen)
            {
                roomPage.Refresh(room);
                roomPage.RefreshJoinProgress();
                bansPage.Refresh();
                activityPage.Refresh();
                if (playerAbilitiesPage.panel != null)
                    playerAbilitiesPage.Refresh();
                if (roundPage.panel != null)
                    roundPage.Refresh();
                if (upgradesPage.panel != null)
                    upgradesPage.Refresh();
                if (sceneItemsPage.panel != null)
                    sceneItemsPage.Refresh();
                if (sceneVehiclesPage.panel != null)
                    sceneVehiclesPage.Refresh();
                RefreshSpawnAndEnemyPages();
                window.SetRoomStatus(roomPage.StatusText);
            }
        }

        cartCargoScaling.Refresh();
        manualExtraction.Refresh();

        var page = NativeMenu.GetCurrentPage();
        NativePlayerListLayout.Instance?.Refresh(page);
        if (window.IsOpen && (menuPage != page
            || (NativeMenu.OwnsGameplayInput ? !NativeMenu.CanOpenInRun() : !NativeMenu.IsAvailablePage(page))))
            window.Close();
        menuPage = page;

        bool capturedInput = window.IsOpen && shortcutCapture.Poll();
        if (!capturedInput && !window.IsEditingText && toggleShortcut.Value.IsDown())
        {
            if (window.IsOpen)
                window.Close();
            else if (CanOpenWindow(page))
                OpenWindow();
        }

        bool gameplay = !window.IsOpen && !page && GameDirector.instance
            && GameDirector.instance.currentState is GameDirector.gameState.Main or GameDirector.gameState.Death;
        bool expandRoster = gameplay && rosterShortcutEnabled.Value && loadingPanel.ShortcutHeld()
            && RunManager.instance && RunManager.instance.levelCurrent && !SemiFunc.MenuLevel() && SemiFunc.NoTextInputsActive();
        loadingPanel.Refresh(RoomControls.CurrentRoom, lateJoining!, expandRoster, Application.isFocused && !window.IsOpen && !page,
            refreshRoom);
        UpdateLoadingCursor(loadingPanel.Interactive);

        bool acceptsGameplayInput = gameplay && !loadingCursor && !NativeMenu.BlocksGameInput
            && !capturedInput && SemiFunc.NoTextInputsActive();
        itemUtility.LiftInput.Read(Application.isFocused && acceptsGameplayInput);
        playerAbilities.Refresh(acceptsGameplayInput);
        if (acceptsGameplayInput && ShortcutPressed(playerAbilities.FlightShortcut.Value))
            playerAbilities.ToggleFlight();
        if (acceptsGameplayInput && thirdPerson.Available && ShortcutPressed(thirdPerson.Shortcut.Value)
            && PlayerRoster.GetLife(SemiFunc.PlayerAvatarLocal()) == PlayerLife.Alive)
            thirdPerson.Enabled.Value = !thirdPerson.Enabled.Value;
        bool scanPressed = acceptsGameplayInput && labelSettings.Scan.Enabled.Value
            && ShortcutPressed(labelSettings.ScanShortcut.Value);
        enemyHealthSync.Refresh(window.IsOpen && enemiesPage.panel != null || gameplay &&
            (labelSettings.Always.Includes(LabelSettings.Kind.Enemy, LabelSettings.Detail.Health)
             || labelSettings.Scan.Includes(LabelSettings.Kind.Enemy, LabelSettings.Detail.Health)));
        worldLabels.Refresh(gameplay, scanPressed);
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

        RefreshPlayers();
    }

    private void SetRoomStatusDisplay(bool shown)
    {
        showRoomStatus.Value = shown;
        RefreshRoomStatusOverlay();
    }

    private void RefreshRoomStatusOverlay() => roomStatusOverlay.Refresh(
        showRoomStatus.Value ? RoomControls.CurrentRoom : null);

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

    // 推进当前房间的自动复活。团灭处理也会调用这里，返回值决定是否暂留本关。
    private bool PollAutomaticRevival()
    {
        if (!reviveRules.Automatic || !RoundControls.CanReviveInLevel || RoomControls.CurrentRoom != activeRoom)
        {
            reviveRules.Reset();
            return false;
        }

        PlayerRoster.ReadInto(roster);
        return reviveRules.Tick(roster, Time.unscaledTime, player => RevivePlayer(player, automatic: true));
    }

    // 等关卡生成且有存活玩家后检查当前档位，缺少检查点时写入首份存档。
    private void EnsureFirstCheckpoint()
    {
        var generator = LevelGenerator.Instance;
        var stats = StatsManager.instance;
        if (!saveProtectionInstalled || !generator || !generator.Generated || generator == checkpointCheckedFor
            || !RoundControls.CanEdit || !PlayerRoster.IsActiveRound() || !stats
            || !PlayerRoster.HasLivingPlayer())
            return;

        checkpointCheckedFor = generator;
        try
        {
            string? slot = SaveProtectionPatch.ActiveSlot(stats);
            if (string.IsNullOrEmpty(slot))
            {
                if (GameManager.Multiplayer() && (RoomControls.HostRoom is not { } room
                    || RoomControls.PublicRoomName(room) == null))
                    return;
                SemiFunc.SaveFileCreate();
                slot = SaveProtectionPatch.ActiveSlot(stats);
            }
            if (string.IsNullOrEmpty(slot))
                return;

            if (!SaveFiles.HasCheckpoint(Application.persistentDataPath, slot))
                stats.SaveFileSave();
            Logger.LogInfo($"Active save slot={slot}, checkpointExists={SaveFiles.HasCheckpoint(Application.persistentDataPath, slot)}.");
        }
        catch (System.Exception error)
        {
            Logger.LogWarning($"Could not establish the first checkpoint: {error}");
        }
    }

    // 团灭重开只读关数匹配的检查点，避免把其他关的进度套到正在重开的地图。
    private void RestoreCheckpoint(RunManager run)
    {
        var stats = StatsManager.instance;
        if (!saveProtectionInstalled || !stats
            || SaveProtectionPatch.ActiveSlot(stats) is not { Length: > 0 } slot)
            return;

        try
        {
            string gameData = Application.persistentDataPath;
            if (!SaveFiles.HasCheckpoint(gameData, slot)
                || !int.TryParse(stats.SaveFileGetRunLevel(slot, string.Empty), out int savedLevel)
                || savedLevel != run.levelsCompleted)
            {
                Logger.LogWarning($"No checkpoint for level {run.levelsCompleted + 1} in {slot}. Restarting the current map with live run stats.");
                return;
            }

            stats.LoadGame(slot, stats.SaveFileGetBackups(folderName: slot, rootPath: System.IO.Path.Combine(gameData, "saves")));
            Logger.LogInfo($"Restored save slot={slot}, restarting {run.levelCurrent.name}, level={savedLevel + 1}.");
        }
        catch (System.Exception error)
        {
            Logger.LogWarning($"Could not restore checkpoint {slot}: {error}");
        }
    }

    // 手动复活、自动复活和管理员请求共用同一入口，并记录触发方式和结果。
    private ReviveResult RevivePlayer(PlayerSummary player, bool automatic, string? operatorName = null)
    {
        if (RoomControls.CurrentRoom != activeRoom)
            return ReviveResult.PlayerUnavailable;

        nextRefresh = 0;
        try
        {
            var result = PlayerRoster.TryRevive(player, reviveRules.HealthPercent, reviveRules.Location);
            Logger.LogInfo($"Revive actor={player.ActorNumber}, avatar={player.AvatarId}, automatic={automatic}, location={reviveRules.Location}, healthPercent={reviveRules.HealthPercent}, result={result}.");
            activity.Add(automatic ? "activityAutoRevive" : "activityRevive", player.Name, player.AccountId,
                result.ToString(), operatorName: operatorName);
            return result;
        }
        catch (System.Exception error)
        {
            Logger.LogError($"Revive actor={player.ActorNumber}, avatar={player.AvatarId} failed: {error}");
            activity.Add(automatic ? "activityAutoRevive" : "activityRevive", player.Name, player.AccountId,
                "activityFailed", operatorName: operatorName);
            return ReviveResult.Unconfirmed;
        }
    }

    private bool ApplyPlayerAction(PlayerSummary player, string action, System.Func<PlayerSummary, bool> apply,
        string? operatorName = null)
    {
        if (RoomControls.CurrentRoom != activeRoom)
            return false;

        nextRefresh = 0;
        try
        {
            bool dispatched = apply(player);
            Logger.LogInfo($"Player action={action}, actor={player.ActorNumber}, dispatched={dispatched}.");
            activity.Add(action == "kick" ? "activityKick" : "activityHeal", player.Name, player.AccountId,
                dispatched ? "activitySent" : "activityFailed", operatorName: operatorName);
            return dispatched;
        }
        catch (System.Exception error)
        {
            Logger.LogError($"Player action={action}, actor={player.ActorNumber} failed: {error}");
            activity.Add(action == "kick" ? "activityKick" : "activityHeal", player.Name, player.AccountId, "activityFailed",
                operatorName: operatorName);
            return false;
        }
    }

    private string MovePlayer(PlayerSummary player, PlayerRoster.Move action) => MovePlayer(player, action, null);

    // 全队回卡车共享一份落点分配状态，避免多人使用同一个位置。
    private (int Sent, int Eligible) ReturnTeamToTruck()
    {
        var truck = TruckSafetySpawnPoint.instance;
        if (!truck || RoomControls.CurrentRoom != activeRoom || !RoundControls.CanEdit || !PlayerRoster.IsActiveRound())
            return (0, 0);

        PlayerRoster.ReadInto(roster);
        var eligible = roster.FindAll(PlayerRoster.CanReturnToTruck);
        if (eligible.Count == 0)
            return (0, 0);

        var landing = new PlayerRoster.TeamTruckLanding(truck.transform.position);
        int sent = 0;
        foreach (var player in eligible)
            if (MovePlayer(player, PlayerRoster.Move.ToTruck, landing) == "playerMoveSent")
                sent++;
        return (sent, eligible.Count);
    }

    private string MovePlayer(PlayerSummary player, PlayerRoster.Move action, PlayerRoster.TeamTruckLanding? teamLanding)
    {
        if (RoomControls.CurrentRoom != activeRoom)
            return "playerActionUnavailable";
        string result;
        try
        {
            result = PlayerRoster.MovePlayer(player, action, teamLanding);
        }
        catch (System.Exception error)
        {
            Logger.LogError($"Player move={action}, actor={player.ActorNumber} failed: {error}");
            result = "playerActionUnavailable";
        }
        string caption = action switch
        {
            PlayerRoster.Move.ToPlayer => "playerMoveTo",
            PlayerRoster.Move.BringPlayer => "playerMoveHere",
            _ => "playerMoveTruck",
        };
        activity.Add(caption, player.Name, player.AccountId, result);
        nextRefresh = 0;
        return result;
    }

    private bool ApplyAdminAction(Player sender, int actor, RoomAdmins.Action action)
    {
        if (!roomAdmins.ResolvePlayer(actor, out var target))
            return false;
        string operatorName = string.IsNullOrWhiteSpace(sender.NickName) ? $"#{sender.ActorNumber}" : sender.NickName;
        return action switch
        {
            RoomAdmins.Action.Heal => ApplyPlayerAction(target, "heal", PlayerRoster.TryHeal, operatorName),
            RoomAdmins.Action.Revive => RevivePlayer(target, automatic: false, operatorName) == ReviveResult.Revived,
            RoomAdmins.Action.Kick => ApplyPlayerAction(target, "kick", PlayerRoster.TryKick, operatorName),
            _ => false
        };
    }

    private void NotifyAdminResult(bool success) =>
        window?.Notify(new UiText(currentLanguage)[success ? "adminRequestAccepted" : "adminRequestUnconfirmed"], success);

    private (bool Changed, int Items, int Skipped)? CopyPlayerOutfit(PlayerSummary player)
    {
        if (RoomControls.CurrentRoom != activeRoom)
            return null;

        try
        {
            var result = PlayerOutfit.TryCopy(player);
            Logger.LogInfo(result is { } outfit
                ? $"Copy outfit actor={player.ActorNumber}, changed={outfit.Changed}, equipped={outfit.Items}, skipped={outfit.Skipped}."
                : $"Copy outfit actor={player.ActorNumber}: could not confirm local outfit.");
            return result;
        }
        catch (System.Exception error)
        {
            Logger.LogError($"Copy outfit actor={player.ActorNumber} failed: {error}");
            return null;
        }
    }

    private bool IsOpeningShortcut() => window?.IsOpen == false && toggleShortcut.Value.IsDown()
        && CanOpenWindow(NativeMenu.GetCurrentPage());

    // 只要求主键刚按下且所选修饰键按住，让移动时也能触发扫描和飞行。
    private static bool ShortcutPressed(KeyboardShortcut shortcut)
    {
        var input = UnityInput.Current;
        if (shortcut.MainKey == KeyCode.None || !input.GetKeyDown(shortcut.MainKey))
            return false;
        foreach (var modifier in shortcut.Modifiers)
        {
            if (!input.GetKey(modifier))
                return false;
        }
        return true;
    }

    private static bool CanOpenWindow(MenuPage? page) => NativeMenu.LastCloseFrame != Time.frameCount
        && (NativeMenu.IsAvailablePage(page) || NativeMenu.CanOpenInRun()) && SemiFunc.NoTextInputsActive();

    private void OpenWindow()
    {
        UpdateLoadingCursor(false);
        shortcutCapture.Reset();
        roomPage.Refresh(RoomControls.CurrentRoom);
        roomPage.RefreshJoinProgress();
        if (roundPage.panel != null)
            roundPage.Refresh();
        if (sceneItemsPage.panel != null)
            sceneItemsPage.Refresh();
        if (sceneVehiclesPage.panel != null)
            sceneVehiclesPage.Refresh();
        RefreshSpawnAndEnemyPages();
        upgradesPage.Refresh();
        wasCursorVisible = Cursor.visible;
        previousCursorLock = Cursor.lockState;
        NativeMenu.OwnsGameplayInput = !menuPage;
        window!.SetRoomStatus(roomPage.StatusText);
        window.Open();
        Logger.LogDebug($"RoomTools opened from {(menuPage ? menuPage.menuPageIndex.ToString() : "gameplay")}.");
    }

    private void OnWindowClosed()
    {
        settingsPage.FinishScaleDrag();
        playersPage.HideKickConfirmation();
        playerAbilitiesPage.ResetConfirmation();
        bansPage.ResetConfirmation();
        roomPage.ResetConfirmation();
        roundPage.ResetConfirmation();
        savesPage.ResetConfirmation();
        sceneItemsPage.ResetConfirmation();
        sceneVehiclesPage.ResetConfirmation();
        enemiesPage.ResetConfirmation();
        NativeMenu.OwnsGameplayInput = false;
        NativeMenu.RestoreGameCursor(wasCursorVisible, previousCursorLock);
        shortcutCapture.Reset();
        NativeMenu.LastCloseFrame = Time.frameCount;
        nextRefresh = 0;
    }

    private void RefreshSpawnAndEnemyPages()
    {
        if (itemSpawnPage.panel != null)
            itemSpawnPage.Refresh();
        if (enemiesPage.panel != null)
            enemiesPage.Refresh();
        if (enemySpawnPage.panel != null)
            enemySpawnPage.Refresh();
    }

    // 退出旧场景时清理关联的飞行、载具、复活和名单状态，下一帧重新检查房间。
    private void OnSceneChanged(Scene previous, Scene current)
    {
        itemUtility.LiftInput.Reset();
        EnemyControls.ResetProtection();
        EnemyControls.ResetFreezes();
        EnemyControls.ResetMenuKills();
        playerAbilities.StopFlight();
        thirdPerson.Reset();
        playerAbilitiesPage.ResetConfirmation();
        cartCargoScaling.Reset();
        reviveRules.Reset();
        checkpointCheckedFor = null;
        menuPage = null;
        playersPage.ClearSelection();
        roster.Clear();
        playersPage.SetPlayers(roster);
        roundPage.Reset();
        sceneItemsPage.Reset();
        sceneVehiclesPage.Reset();
        worldLabels.Reset();
        teamUpgrades.ForgetDestroyedItems();
        loadingPanel?.Hide();
        UpdateLoadingCursor(false);
        nextRoomCheck = 0;
        window?.Close();
    }

    // 退出游戏或 F6 重载时清理补丁、事件和静态实例，避免旧插件继续处理游戏回调。
    private void OnDestroy()
    {
        microphoneMusicMode?.Dispose();
        playerAbilities?.Dispose();
        thirdPerson?.Uninstall();
        thirdPersonHarmony?.UnpatchSelf();
        abilitiesHarmony?.UnpatchSelf();
        cartCargoScaling?.Reset();
        roomAdmins?.Dispose();
        roomStateSync?.Dispose();
        if (RoomInventory.Instance == roomInventory)
            RoomInventory.Instance = null;
        enemyHealthSync?.Dispose();
        EnemyControls.SpawnMultiplier = null;
        EnemyControls.UninstallProtection();
        EnemyControls.ResetFreezes();
        EnemyControls.ResetMenuKills();
        if (PlayerBans.Instance == playerBans)
            PlayerBans.Instance = null;
        ShopStock.Percentage = null;
        shopDrawRules?.Uninstall();
        SceneItemProtection.Instance = null;
        enemyOrbRules?.Uninstall();
        manualExtraction?.Uninstall();
        itemUtility?.LiftInput.Dispose();
        ItemUtilityRules.Instance = null;
        WipeRestartPatch.PollAutomaticRevival = null;
        WipeRestartPatch.RestoreCheckpoint = null;
        SceneManager.activeSceneChanged -= OnSceneChanged;
        if (NativePlayerListLayout.Instance == nativePlayerListLayout)
        {
            nativePlayerListLayout.Restore();
            NativePlayerListLayout.Instance = null;
        }
        if (LateJoining.Instance == lateJoining)
        {
            lateJoining?.Dispose();
            LateJoining.Instance = null;
        }
        harmony?.UnpatchSelf();
        PublicRoomSaves.Uninstall();
        publicRoomSavesHarmony?.UnpatchSelf();
        saveProtectionHarmony?.UnpatchSelf();
        lateJoiningHarmony?.UnpatchSelf();
        lateJoinLevelHarmony?.UnpatchSelf();
        if (TeamUpgrades.Instance == teamUpgrades)
        {
            TeamUpgrades.Instance = null;
            teamUpgrades.Dispose();
        }
        teamUpgradeHarmony?.UnpatchSelf();
        UpdateLoadingCursor(false);
        window?.Close();
        window?.Dispose();
        if (NativeMenu.Window == window)
        {
            NativeMenu.Window = null;
            NativeMenu.IsCapturingShortcut = null;
            NativeMenu.IsOpeningShortcut = null;
        }
    }
}
