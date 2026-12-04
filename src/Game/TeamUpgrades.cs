using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;

namespace RoomTools.Game;

internal sealed partial class TeamUpgrades
{
    internal sealed class Attribute
    {
        internal readonly string Name;
        internal readonly Type ItemType;
        internal readonly Func<StatsManager, Dictionary<string, int>> Levels;
        internal readonly int Maximum;

        internal Attribute(string name, Type itemType, Func<StatsManager, Dictionary<string, int>> levels, int maximum = 100)
        {
            Name = name;
            ItemType = itemType;
            Levels = levels;
            Maximum = maximum;
        }

        internal string Stat => "playerUpgrade" + Name;
        internal bool IsHealth => Name == "Health";
    }

    internal static readonly Attribute[] Attributes =
    {
        new("Health", typeof(ItemUpgradePlayerHealth), stats => stats.playerUpgradeHealth),
        new("Stamina", typeof(ItemUpgradePlayerEnergy), stats => stats.playerUpgradeStamina),
        new("Strength", typeof(ItemUpgradePlayerGrabStrength), stats => stats.playerUpgradeStrength),
        new("Speed", typeof(ItemUpgradePlayerSprintSpeed), stats => stats.playerUpgradeSpeed),
        new("Range", typeof(ItemUpgradePlayerGrabRange), stats => stats.playerUpgradeRange),
        new("ExtraJump", typeof(ItemUpgradePlayerExtraJump), stats => stats.playerUpgradeExtraJump),
        new("Throw", typeof(ItemUpgradePlayerGrabThrow), stats => stats.playerUpgradeThrow),
        new("Launch", typeof(ItemUpgradePlayerTumbleLaunch), stats => stats.playerUpgradeLaunch),
        new("CrouchRest", typeof(ItemUpgradePlayerCrouchRest), stats => stats.playerUpgradeCrouchRest),
        new("TumbleClimb", typeof(ItemUpgradePlayerTumbleClimb), stats => stats.playerUpgradeTumbleClimb),
        new("TumbleWings", typeof(ItemUpgradePlayerTumbleWings), stats => stats.playerUpgradeTumbleWings),
        new("DeathHeadBattery", typeof(ItemUpgradeDeathHeadBattery), stats => stats.playerUpgradeDeathHeadBattery),
        new("MapPlayerCount", typeof(ItemUpgradeMapPlayerCount), stats => stats.playerUpgradeMapPlayerCount, 1)
    };

    private static readonly FieldInfo? Health = AccessTools.Field(typeof(PlayerHealth), "health");
    private static readonly FieldInfo? HealthSet = AccessTools.Field(typeof(PlayerHealth), "healthSet");
    private static readonly FieldInfo? TogglePlayer = AccessTools.Field(typeof(ItemToggle), "playerTogglePhotonID");
    private readonly Rule[] rules = Array.ConvertAll(Attributes, _ => new Rule());
    private readonly Dictionary<(string Id, int Index), (int Baseline, int Level)> temporary = new();
    private readonly ManualLogSource logger;
    private readonly ConfigEntry<bool> shareUpgrades;
    private readonly ConfigEntry<int>[] savedLimits;
    private Room? room;
    private bool multiplayer;
    private StatsManager? stats;
    private LevelGenerator? restoredScene;

    internal sealed class Rule
    {
        internal int Limit;
        internal int? TeamLevel;
    }

    internal bool Shared => shareUpgrades.Value;
    internal static TeamUpgrades? Instance { get; set; }
    internal TeamUpgrades(ConfigFile config, ManualLogSource logger)
    {
        this.logger = logger;
        shareUpgrades = config.Bind("TeamUpgrades", "Shared", false, "Share player upgrades with the whole team.");
        savedLimits = Array.ConvertAll(Attributes, attribute => config.Bind("TeamUpgrades", attribute.Name + "Limit", 0,
            new ConfigDescription("Personal level cap. Zero is unlimited.",
                new AcceptableValueRange<int>(0, attribute.Maximum))));
        for (int i = 0; i < rules.Length; i++)
            rules[i].Limit = savedLimits[i].Value;
    }
    internal static bool HasRequiredFields => Health != null && HealthSet != null && TogglePlayer != null;
    internal static bool InRun => RunManager.instance && RunManager.instance.levelCurrent
        && (SemiFunc.RunIsLevel() || SemiFunc.RunIsShop() || SemiFunc.RunIsLobby());
    private static bool HasAuthority => GameManager.instance
        && (GameManager.Multiplayer() ? RoomControls.HostRoom != null : SemiFunc.IsMasterClientOrSingleplayer());

    internal bool CanEdit => Instance == this && (HasAuthority || RoomAdmins.CanAdminRequest) && InRun
        && (RoundControls.CanEdit || RoomAdmins.CanAdminRequest)
        && LevelGenerator.Instance && LevelGenerator.Instance.Generated && StatsManager.instance && PunManager.instance
        && (!GameManager.Multiplayer() || PunManager.instance.TryGetComponent<PhotonView>(out var view) && view.ViewID != 0);

    internal void RefreshSession()
    {
        var currentRoom = RoomControls.CurrentRoom;
        bool currentMultiplayer = GameManager.instance && GameManager.Multiplayer();
        var currentStats = StatsManager.instance;
        if (room != currentRoom || multiplayer != currentMultiplayer)
        {
            room = currentRoom;
            multiplayer = currentMultiplayer;
            foreach (var rule in rules)
                rule.TeamLevel = null;
            temporary.Clear();
            restoredScene = null;
        }
        else if (stats != currentStats)
        {
            ResetTeamLevels();
        }
        for (int i = 0; i < rules.Length; i++)
            rules[i].Limit = savedLimits[i].Value;
        stats = currentStats;
    }

    internal void ResetTeamLevels()
    {
        restoredScene = null;
        temporary.Clear();
        foreach (var rule in rules)
            rule.TeamLevel = null;
    }

    internal void RestoreRules()
    {
        var scene = LevelGenerator.Instance;
        if (restoredScene == scene || !CanEdit || !Players().Any())
            return;

        restoredScene = scene;
        try
        {
            for (int i = 0; i < rules.Length; i++)
            {
                var rule = rules[i];
                if (Shared && !rule.TeamLevel.HasValue)
                    SetTeamLevel(i, ClampLevel(Read(i).High, rule.Limit));
                else if (rule.Limit > 0)
                    ApplyIndividualCap(i);
            }
        }
        catch (Exception error)
        {
            logger.LogError($"Could not restore saved upgrade rules: {error}");
        }
    }

    internal Rule GetRule(int index) => rules[index];

    // 房主交接时只接管共享开关和上限；当前队伍等级仍由 StatsManager 中的实际值恢复。
    internal void AdoptHostRules(int[] values)
    {
        if (values.Length != Attributes.Length + 1 || values[0] is not (0 or 1))
            return;
        for (int i = 0; i < Attributes.Length; i++)
        {
            int limit = values[i + 1];
            if (limit < 0 || limit > Attributes[i].Maximum)
                return;
        }
        shareUpgrades.Value = values[0] == 1;
        for (int i = 0; i < Attributes.Length; i++)
        {
            int limit = values[i + 1];
            savedLimits[i].Value = limit;
            rules[i].Limit = limit;
        }
        ResetTeamLevels();
    }

    internal int ReadPlayerLevel(int index, string id) => StatsManager.instance
        ? Attributes[index].Levels(StatsManager.instance).GetValueOrDefault(id) : 0;
    internal int? TemporaryLevel(int index, string id) =>
        temporary.TryGetValue((id, index), out var entry) ? entry.Level : null;
    internal IEnumerable<(string Id, int Index, int Level)> TemporaryEntries =>
        temporary.Select(entry => (entry.Key.Id, entry.Key.Index, entry.Value.Level));

    // 临时值只在本局内存中保存；清除时恢复到设置临时值前的基准。
    internal bool SetTemporary(PlayerAvatar avatar, int index, int level)
    {
        if (!CanEdit || !avatar || (uint)index >= (uint)Attributes.Length)
            return false;
        string id = SemiFunc.PlayerGetSteamID(avatar);
        if (string.IsNullOrEmpty(id))
            return false;
        var attribute = Attributes[index];
        var levels = attribute.Levels(StatsManager.instance);
        int current = levels.GetValueOrDefault(id);
        if (level < 0 || level > attribute.Maximum)
            return false;
        int baseline = temporary.TryGetValue((id, index), out var previous) ? previous.Baseline : current;
        temporary[(id, index)] = (baseline, level);
        SetPlayerLevel(attribute, avatar, id, current, level, null);
        logger.LogInfo($"Temporary upgrade set: player={id}, attribute={attribute.Name}, level={level}.");
        return true;
    }

    internal bool ClearTemporary(string id, int index)
    {
        if (!CanEdit || string.IsNullOrEmpty(id) || (uint)index >= (uint)Attributes.Length
            || !temporary.Remove((id, index), out var entry))
            return false;
        var attribute = Attributes[index];
        var avatar = SemiFunc.PlayerAvatarGetFromSteamID(id);
        if (avatar && avatar)
        {
            int current = attribute.Levels(StatsManager.instance).GetValueOrDefault(id);
            SetPlayerLevel(attribute, avatar, id, current, Math.Min(entry.Baseline, attribute.Maximum), null);
        }
        logger.LogInfo($"Temporary upgrade cleared: player={id}, attribute={attribute.Name}.");
        return true;
    }

    internal bool ClearAllTemporary()
    {
        if (!CanEdit || temporary.Count == 0)
            return false;
        foreach (var entry in temporary.Keys.ToArray())
            ClearTemporary(entry.Id, entry.Index);
        return true;
    }

    internal bool HasTemporary(int index, string id) => temporary.ContainsKey((id, index));
    internal bool RequiresPlayerIdentity => Shared || temporary.Count > 0
        || rules.Any(rule => rule.Limit > 0 || rule.TeamLevel.HasValue);

    internal (int Low, int High, int Players) Read(int index)
    {
        if (!InRun || !StatsManager.instance)
            return default;

        var levels = Attributes[index].Levels(StatsManager.instance);
        int low = int.MaxValue;
        int high = 0;
        int count = 0;
        foreach (var player in Players())
        {
            int level = levels.GetValueOrDefault(player.Id);
            low = Math.Min(low, level);
            high = Math.Max(high, level);
            count++;
        }
        return count == 0 ? default : (low, high, count);
    }

    // 先校验整批等级和上限，再更新队伍等级或压低超过上限的个人等级。
    internal bool Apply(bool shared, (int? Level, int? Limit)[] edits)
    {
        RefreshSession();
        if (!CanEdit || edits.Length != Attributes.Length || !Players().Any())
            return false;

        for (int i = 0; i < edits.Length; i++)
        {
            int maximum = Attributes[i].Maximum;
            if ((edits[i].Level is int level && (level < 0 || level > maximum))
                || (edits[i].Limit is int limit && (limit < 0 || limit > maximum)))
                return false;
        }

        bool enabling = shared && !Shared;
        for (int i = 0; i < edits.Length; i++)
        {
            var (level, limit) = edits[i];
            var rule = rules[i];
            if (limit is int newLimit)
                rule.Limit = newLimit;
            if (level is int target)
                SetTeamLevel(i, ClampLevel(target, rule.Limit));
            else if (shared && !rule.TeamLevel.HasValue)
                // 共享时以房主当前等级为基准，不取全队最高值。
                SetTeamLevel(i, ClampLevel(HostLevel(i), rule.Limit));
            else if (enabling || (shared && limit.HasValue))
                SetTeamLevel(i, ClampLevel(enabling ? HostLevel(i) : rule.TeamLevel ?? HostLevel(i), rule.Limit));
            else if (limit.HasValue)
                ApplyIndividualCap(i);
        }
        shareUpgrades.Value = shared;
        for (int i = 0; i < edits.Length; i++)
            if (edits[i].Limit.HasValue)
                savedLimits[i].Value = rules[i].Limit;
        logger.LogInfo($"Team upgrade settings applied: shared={shared}, edited={edits.Count(edit => edit.Level.HasValue || edit.Limit.HasValue)}.");
        return true;
    }

    private void ApplyIndividualCap(int index)
    {
        var rule = rules[index];
        if (rule.TeamLevel is int baseline)
            rule.TeamLevel = ClampLevel(baseline, rule.Limit);
        if (rule.Limit == 0)
            return;

        var attribute = Attributes[index];
        var levels = attribute.Levels(StatsManager.instance);
        foreach (var (avatar, id) in Players())
        {
            int previous = levels.GetValueOrDefault(id);
            if (previous > rule.Limit)
                SetPlayerLevel(attribute, avatar, id, previous, rule.Limit, null);
        }
        foreach (var id in levels.Keys.ToArray())
            levels[id] = ClampLevel(levels[id], rule.Limit);
    }

    internal static int ClampLevel(int level, int limit) => limit > 0 ? Math.Min(level, limit) : level;

    internal void Dispose()
    {
        temporary.Clear();
    }
}
