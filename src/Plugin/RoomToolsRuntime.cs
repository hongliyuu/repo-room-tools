using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using Photon.Realtime;
using RoomTools.Features.Changelog;
using RoomTools.Features.Display;
using RoomTools.Features.Items;
using RoomTools.Features.Players;
using RoomTools.Features.Rooms;
using RoomTools.Features.Saves;
using RoomTools.Features.Vehicles;
using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI.Menu;
using UnityEngine;

namespace RoomTools.Plugin;

internal sealed class RoomToolsRuntime : IDisposable
{
    private readonly ConfigFile config;
    private readonly ManualLogSource logger;
    private readonly string pluginVersion;
    private readonly Action<string> writeDiagnostic;
    private readonly PluginLifetime lifetime;
    private readonly LoadingStatus loadingStatus = new();
    private RoomToolsMenu? menu;
    private ConfigEntry<bool> loadingPerformanceLog = null!;
    private ConfigEntry<bool> loadingPanelLog = null!;
    private ConfigEntry<bool> lateJoinLog = null!;
    private ConfigEntry<bool> minimapLog = null!;
    private PlayerAbilities playerAbilities = null!;
    private ThirdPersonCamera thirdPerson = null!;
    private OutOfBodyCamera outOfBody = null!;
    private PlayerBans playerBans = null!;
    private PlayerActions playerActions = null!;
    private CrouchHealRules crouchHeal = null!;
    private RoomAdmins roomAdmins = null!;
    private RunCheckpoints checkpoints = null!;
    private ManualExtraction manualExtraction = null!;
    private DepartureGate departureGate = null!;
    private VehicleRules vehicleRules = null!;
    private VehicleCargoRules vehicleCargoRules = null!;
    private ShopDrawRules shopDrawRules = null!;
    private LabelSettings labelSettings = null!;
    private MinimapSettings minimapSettings = null!;
    private EnemyHealthSync enemyHealthSync = null!;
    private RoomStateSync roomStateSync = null!;
    private LateJoining? lateJoining;
    private TeamUpgrades teamUpgrades = null!;
    private Room? activeRoom;
    private float nextRoomCheck;

    private RoomToolsRuntime(ConfigFile config, ManualLogSource logger, string pluginId, string pluginVersion)
    {
        this.config = config;
        this.logger = logger;
        this.pluginVersion = pluginVersion;
        writeDiagnostic = message => logger.LogInfo(message);
        lifetime = new PluginLifetime(pluginId, logger);
    }

    // 启动完成后，由 BepInEx 入口接入 Unity 生命周期。启动中断时清理已经安装的模块。
    internal static RoomToolsRuntime Start(ConfigFile config, ManualLogSource logger, Transform parent, string pluginId,
        string pluginVersion)
    {
        var runtime = new RoomToolsRuntime(config, logger, pluginId, pluginVersion);
        try
        {
            runtime.Initialize(parent);
            return runtime;
        }
        catch
        {
            runtime.Dispose();
            throw;
        }
    }

    private void Initialize(Transform parent)
    {
        var activity = new RoomActivity(logger);
        loadingPerformanceLog = config.Bind("Diagnostics", "LoadingPerformance", false, "Log loading performance events on the host.");
        loadingPanelLog = config.Bind("Diagnostics", "LoadingPanel", false, "Log loading panel visibility changes and blockers.");
        lateJoinLog = config.Bind("Diagnostics", "LateJoin", false,
            "Log late-join access, arrival stages, world sync and intro waits.");
        minimapLog = config.Bind("Diagnostics", "Minimap", false,
            "Log minimap visibility decisions and camera state to the BepInEx log.");
        var reviveRules = new ReviveRules(config);
        crouchHeal = new CrouchHealRules(config);
        playerActions = new PlayerActions(reviveRules, activity, logger, () => activeRoom, () => menu?.InvalidatePlayers());

        var joins = ConfigureRoom(activity);
        var enemySpawnMultiplier = ConfigureEnemies();
        var voiceSetting = ConfigurePlayers(activity);
        var shopStockPercentage = ConfigureRound(activity);
        var (itemProtection, orbRules, battery, station) = ConfigureItems();
        ConfigureVehicles();
        var (preventDeletion, restartAfterWipe) = ConfigureSaves(activity);
        // 房间同步在功能配置全部绑定后收集设置，晚加入补丁则在菜单建好之后挂载。
        roomStateSync = new RoomStateSync(teamUpgrades, loadingStatus, config);
        lifetime.Add(roomStateSync.Dispose);
        menu = new RoomToolsMenu(config, logger, parent, loadingStatus, joins, labelSettings, minimapSettings, enemyHealthSync,
            minimapLog, new ChangelogDocument(pluginVersion));
        lifetime.Add(menu.Dispose);
        menu.AddRoom(preventDeletion, restartAfterWipe, activity);
        menu.AddPlayers(playerActions, reviveRules, playerBans, roomAdmins, activity, playerAbilities);
        menu.AddGameplay(shopStockPercentage, shopDrawRules, manualExtraction, departureGate, battery, station,
            teamUpgrades, roomStateSync, reviveRules, crouchHeal, activity);
        menu.AddEnemies(enemySpawnMultiplier, orbRules);
        menu.AddItems(itemProtection);
        menu.AddVehicles(vehicleRules, vehicleCargoRules, battery);
        menu.AddLocal(thirdPerson, outOfBody, playerAbilities, minimapSettings);
        menu.AddMods();
        menu.AddSettings(voiceSetting, activity, loadingPerformanceLog, loadingPanelLog, lateJoinLog);
        menu.Initialize();

        InstallMenuPatches();
        InstallLateJoining(joins);
        logger.LogInfo("RoomTools player list initialized.");
    }

    private LateJoining ConfigureRoom(RoomActivity activity)
    {
        var joins = new LateJoining(config, logger) { Activity = activity };
        loadingStatus.Activity = activity;
        teamUpgrades = new TeamUpgrades(config, logger);
        lifetime.Install("teamupgrades", harmony =>
        {
            TeamUpgradePatches.Install(harmony);
            TeamUpgrades.Instance = teamUpgrades;
        }, () =>
        {
            TeamUpgrades.Instance = null;
            teamUpgrades.Dispose();
        });

        lifetime.Install("inventory", harmony =>
        {
            RoomInventory.Install(harmony);
            RoomInventory.Instance = new RoomInventory(config, logger);
        }, () => RoomInventory.Instance = null);
        roomAdmins = new RoomAdmins(config, logger, activity, playerActions.ApplyAdminAction, AdminWorldActions.Execute,
            AdminSpawnActions.Execute, NotifyAdminResult);
        lifetime.Add(roomAdmins.Dispose);

        return joins;
    }

    private ConfigEntry<int> ConfigureEnemies()
    {
        labelSettings = new LabelSettings(config);
        minimapSettings = new MinimapSettings(config);
        enemyHealthSync = new EnemyHealthSync();
        lifetime.Add(enemyHealthSync.Dispose);

        var enemySpawnMultiplier = config.Bind("Enemies", "SpawnMultiplier", 1, new ConfigDescription(
            "Enemy count multiplier applied when generating the next level.",
            new AcceptableValueRange<int>(1, EnemyControls.MaximumMultiplier)));
        lifetime.Install("enemy-spawn", harmony =>
        {
            harmony.PatchAll(typeof(EnemyControls.SpawnCounts));
            EnemyControls.SpawnMultiplier = enemySpawnMultiplier;
        }, () => EnemyControls.SpawnMultiplier = null);
        lifetime.Install("enemy-protection", EnemyControls.InstallProtection, EnemyControls.UninstallProtection);
        lifetime.Install("enemy-freeze", EnemyControls.InstallFreeze, EnemyControls.UninstallFreeze);
        lifetime.Install("enemy-respawn", harmony =>
        {
            harmony.PatchAll(typeof(EnemyControls.MenuKillRespawn));
            harmony.PatchAll(typeof(EnemyControls.MenuKillRespawnRpc));
        }, EnemyControls.ResetMenuKills);

        return enemySpawnMultiplier;
    }

    private ConfigEntry<bool> ConfigurePlayers(RoomActivity activity)
    {
        playerAbilities = new PlayerAbilities(config);
        lifetime.Install("abilities", playerAbilities.Install, playerAbilities.Dispose);
        playerBans = new PlayerBans(config, logger, activity);
        lifetime.Install("bans", harmony =>
        {
            PlayerBans.Install(harmony);
            PlayerBans.Instance = playerBans;
        }, () => PlayerBans.Instance = null);
        lifetime.Install("mute", PlayerMute.Install);
        var voiceSetting = config.Bind("Voice", "MicrophoneMusicMode", false,
            "Bypass Photon Voice microphone processing when playing music.");
        var microphone = new MicrophoneMusicMode(voiceSetting);
        lifetime.Install("microphone", microphone.Install, microphone.Dispose);
        thirdPerson = new ThirdPersonCamera(config);
        lifetime.Install("thirdperson", thirdPerson.Install, thirdPerson.Uninstall);
        outOfBody = new OutOfBodyCamera(config);
        lifetime.Install("outofbody", outOfBody.Install, outOfBody.Uninstall);

        return voiceSetting;
    }

    private ConfigEntry<int> ConfigureRound(RoomActivity activity)
    {
        manualExtraction = new ManualExtraction(config, logger, activity);
        lifetime.Install("extraction", manualExtraction.Install, manualExtraction.Uninstall);
        departureGate = new DepartureGate(config, MenuText);
        lifetime.Install("departure", departureGate.Install, departureGate.Uninstall);
        var shopStockPercentage = config.Bind("Shop", "StockPercentage", ShopStock.PercentPerMultiplier, new ConfigDescription(
            "Stock targets for the next generated shop, in steps of 100%. Values are rounded to the nearest step.",
            new AcceptableValueRange<int>(ShopStock.PercentPerMultiplier, ShopStock.MaximumMultiplier * ShopStock.PercentPerMultiplier)));
        lifetime.Install("shop-stock", harmony =>
        {
            harmony.PatchAll(typeof(ShopStock));
            harmony.PatchAll(typeof(ShopFloorStock));
            harmony.PatchAll(typeof(PurchasedItemCarry));
            ShopStock.Percentage = shopStockPercentage;
        }, () => ShopStock.Percentage = null);
        shopDrawRules = new ShopDrawRules(config, MenuText,
            (message, success) => menu?.Notify(message, success, duringGameplay: true),
            () => menu?.IsOpen == false && !NativeMenu.BlocksGameInput && SemiFunc.NoTextInputsActive());
        lifetime.Install("shop-draw", shopDrawRules.Install, shopDrawRules.Uninstall);
        return shopStockPercentage;
    }

    // 配置在房间同步启动前全部绑定，各功能独立安装和卸载补丁。
    private (SceneItemProtection Protection, EnemyOrbRules Orbs, BatteryRules Battery, ChargingStationRules Station) ConfigureItems()
    {
        var sceneItemProtection = new SceneItemProtection(config);
        lifetime.Install("item-protection", sceneItemProtection.Install, sceneItemProtection.Uninstall);
        var enemyOrbRules = new EnemyOrbRules(config);
        lifetime.Install("orbs", harmony => enemyOrbRules.Install(harmony, logger), enemyOrbRules.Uninstall);
        var battery = new BatteryRules(config);
        lifetime.Install("battery", battery.Install, battery.Uninstall);
        var station = new ChargingStationRules(config);
        lifetime.Install("charging-station", station.Install, station.Uninstall);
        return (sceneItemProtection, enemyOrbRules, battery, station);
    }

    // 载具在自身补丁组安装驾驶输入，购物车缩放使用单独的装卸周期。
    private void ConfigureVehicles()
    {
        vehicleRules = new VehicleRules(config);
        vehicleCargoRules = new VehicleCargoRules(config);
        lifetime.Install("vehicles", vehicleRules.Install, vehicleRules.Uninstall);
        lifetime.Install("vehicle-cargo", vehicleCargoRules.Install, vehicleCargoRules.Uninstall);
    }

    // 两个存档开关即时控制补丁，团灭时仍先判断自动复活能否触发。
    private (ConfigEntry<bool> PreventDeletion, ConfigEntry<bool> RestartAfterWipe) ConfigureSaves(RoomActivity activity)
    {
        var preventDeletion = config.Bind("Saves", "PreventAutomaticDeletion", true, "Prevent automatic save deletion.");
        var restartAfterWipe = config.Bind("Saves", "RestartAfterWipe", true, "Restart the current level from its checkpoint after a team wipe.");
        checkpoints = new RunCheckpoints(logger, lifetime.Install("saveprotection",
            harmony => SaveProtectionPatch.Install(harmony, preventDeletion), SaveProtectionPatch.Uninstall));
        lifetime.Install("publicroomsaves", harmony => PublicRoomSaves.Install(harmony, config, logger, activity, MenuText),
            PublicRoomSaves.Uninstall);
        lifetime.Install("wipe-restart", harmony =>
        {
            harmony.PatchAll(typeof(WipeRestartPatch));
            WipeRestartPatch.PollAutomaticRevival = playerActions.PollAutomaticRevival;
            WipeRestartPatch.RestoreCheckpoint = checkpoints.RestoreCheckpoint;
            WipeRestartPatch.RestartAfterWipe = restartAfterWipe;
        }, () =>
        {
            WipeRestartPatch.PollAutomaticRevival = null;
            WipeRestartPatch.RestoreCheckpoint = null;
            WipeRestartPatch.RestartAfterWipe = null;
        });
        return (preventDeletion, restartAfterWipe);
    }

    private void InstallMenuPatches()
    {
        lifetime.Install("menu-input", ModalInputPatches.Install);
        lifetime.Install("presence", harmony =>
        {
            PlayerPresence.Install(harmony);
            PlayerPresence.Joined += OnPlayerJoined;
            PlayerPresence.Left += OnPlayerLeft;
        }, () =>
        {
            PlayerPresence.Joined -= OnPlayerJoined;
            PlayerPresence.Left -= OnPlayerLeft;
        });
        var playerList = new NativePlayerListLayout();
        lifetime.Install("player-list", harmony =>
        {
            NativePlayerListLayout.Install(harmony);
            NativePlayerListLayout.Instance = playerList;
        }, () =>
        {
            if (NativePlayerListLayout.Instance == playerList)
            {
                NativePlayerListLayout.Instance = null;
                playerList.Restore();
            }
        });
    }

    private void OnPlayerJoined(string name) => menu?.ShowPlayerJoined(name);

    private void OnPlayerLeft(string name) => menu?.ShowPlayerLeft(name);

    private void InstallLateJoining(LateJoining joins)
    {
        if (lifetime.Install("latejoining", harmony =>
        {
            LateJoiningPatches.Install(harmony);
            LateJoining.Instance = joins;
        }, () =>
        {
            if (LateJoining.Instance == joins)
                joins.Dispose();
            LateJoining.Instance = null;
        }))
        {
            lateJoining = joins;
            if (LateJoining.IsSupported)
                lifetime.Install("latejoinlevel", harmony => harmony.PatchAll(typeof(LateJoinLevelPatches)), LateJoinLevelPatches.Reset);
        }
    }

    private UiText MenuText() => menu?.Text ?? new UiText(UiLanguage.English);

    private void NotifyAdminResult(bool success) =>
        menu?.Notify(menu.Text[success ? "adminRequestAccepted" : "adminRequestUnconfirmed"], success);

#if ROOMTOOLS_MOUSE_DIAGNOSTICS
    internal void PollMouseDiagnostics() => menu?.PollMouseDiagnostics();
#endif

    // 按帧调度物理交互和输入，每半秒同步房间状态，再用最新状态刷新菜单。
    internal void Tick()
    {
        if (menu == null)
            return;

        var room = RoomControls.CurrentRoom;
        if (room != activeRoom)
        {
            activeRoom = room;
            EnemyControls.ResetFreezes();
            thirdPerson.Reset();
            outOfBody.Reset();
            playerActions.Reset();
            checkpoints.Reset();
            menu.OnRoomChanged(room);
            nextRoomCheck = 0;
        }

        float now = Time.unscaledTime;
        EnemyControls.RefreshFreezes(now);
        bool refreshRoom = now >= nextRoomCheck;
        if (refreshRoom)
        {
            nextRoomCheck = now + 0.5f;
            teamUpgrades.RefreshSession();
            teamUpgrades.RestoreRules();
            teamUpgrades.RefreshPlayerState();
            menu.RefreshAppearance();
            roomStateSync.Refresh(now);
            playerAbilities.RefreshRoom(now);
            playerBans.Refresh();
            roomAdmins.Refresh();
            shopDrawRules.RefreshRoom();
            RoomInventory.Instance?.Refresh();
            lateJoining?.RefreshAccess(now);
            lateJoining?.RefreshProgress(now);
            playerActions.PollAutomaticRevival();
            crouchHeal.Tick(now);
            checkpoints.EnsureFirstCheckpoint();
            menu.Refresh(room);
        }
        // 加载状态每帧刷新，避免面板状态慢半拍；其他房间检查仍按 0.5 秒节流。
        loadingStatus.Refresh(now, roomStateSync.Loading, loadingPerformanceLog.Value ? writeDiagnostic : null);

        if (lateJoining != null)
            lateJoining.Verbose = lateJoinLog.Value;
        LateJoinWorldState.Tick();
        manualExtraction.Refresh();

        var page = NativeMenu.GetCurrentPage();
        NativePlayerListLayout.Instance?.Refresh(page);
        loadingStatus.LogPanelState(loadingPanelLog.Value ? writeDiagnostic : null);
        // 先确认菜单或加载看板是否接管输入，再处理飞行、载具升降等对局快捷键。
        var (gameplay, acceptsGameplayInput) = menu.UpdateInput(page, refreshRoom);
        vehicleRules.LiftInput.Read(Application.isFocused && acceptsGameplayInput);
        vehicleRules.ApplyCameraHeight();
        playerAbilities.Refresh(acceptsGameplayInput);
        if (acceptsGameplayInput && ShortcutPressed(playerAbilities.FlightShortcut.Value))
            playerAbilities.ToggleFlight();
        if (acceptsGameplayInput && thirdPerson.Available && ShortcutPressed(thirdPerson.Shortcut.Value))
            thirdPerson.Toggle();
        if (acceptsGameplayInput && outOfBody.Available && ShortcutPressed(outOfBody.Shortcut.Value))
            outOfBody.Toggle();
        outOfBody.Refresh(acceptsGameplayInput);
        bool scanPressed = acceptsGameplayInput && labelSettings.Scan.Enabled.Value
            && ShortcutPressed(labelSettings.ScanShortcut.Value);
        enemyHealthSync.Refresh(menu.IsEnemyListVisible || gameplay &&
            (labelSettings.Always.Includes(LabelSettings.Kind.Enemy, LabelSettings.Detail.Health)
             || labelSettings.Scan.Includes(LabelSettings.Kind.Enemy, LabelSettings.Detail.Health)));
        menu.RefreshWorldLabels(gameplay, scanPressed);
        PlayerNameReveal.Tick(now, MapOverlayState.Active);
        menu.FinishFrame();
    }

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

    // 退出旧场景时清理关联的飞行、载具、复活和名单状态，下一帧重新检查房间。
    internal void ResetScene()
    {
        vehicleRules.Reset();
        EnemyControls.ResetProtection();
        EnemyControls.ResetFreezes();
        EnemyControls.ResetMenuKills();
        playerAbilities.StopFlight();
        thirdPerson.Release();
        outOfBody.Reset();
        playerActions.Reset();
        checkpoints.Reset();
        nextRoomCheck = 0;
        menu?.OnSceneChanged();
    }

    public void Dispose()
    {
        lifetime.Dispose();
        menu = null;
    }
}
