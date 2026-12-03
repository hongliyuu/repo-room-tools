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

internal sealed class TeamUpgrades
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
    private static readonly FieldInfo? ToggleDisabled = AccessTools.Field(typeof(ItemToggle), "disabled");
    private static readonly FieldInfo? TogglePlayer = AccessTools.Field(typeof(ItemToggle), "playerTogglePhotonID");
    private readonly Rule[] rules = Array.ConvertAll(Attributes, _ => new Rule());
    private readonly Dictionary<(string Id, int Index), (int Baseline, int Level)> temporary = new();
    private readonly Dictionary<ItemToggle, int> lockedItems = new();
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
    internal static bool HasRequiredFields => Health != null && HealthSet != null && ToggleDisabled != null && TogglePlayer != null;
    internal static bool InRun => RunManager.instance && RunManager.instance.levelCurrent
        && (SemiFunc.RunIsLevel() || SemiFunc.RunIsShop() || SemiFunc.RunIsLobby());
    private static bool HasAuthority => GameManager.instance
        && (GameManager.Multiplayer() ? RoomControls.HostRoom != null : SemiFunc.IsMasterClientOrSingleplayer());

    internal bool CanEdit => Instance == this && HasAuthority && InRun && RoundControls.CanEdit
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
            lockedItems.Clear();
        }
        else if (stats != currentStats)
        {
            ResetTeamLevels();
        }
        stats = currentStats;
    }

    internal void ResetTeamLevels()
    {
        restoredScene = null;
        temporary.Clear();
        foreach (var rule in rules)
            rule.TeamLevel = null;
        RefreshLocks();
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
            RefreshItemLocks();
        }
        catch (Exception error)
        {
            logger.LogError($"Could not restore saved upgrade rules: {error}");
        }
    }

    internal Rule GetRule(int index) => rules[index];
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
        RefreshItemLocks();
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

    private void SetTeamLevel(int index, int level, string? purchaser = null, int? previousHealth = null)
    {
        var attribute = Attributes[index];
        var levels = attribute.Levels(StatsManager.instance);
        var applied = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (avatar, id) in Players())
        {
            if (!applied.Add(id) || HasTemporary(index, id))
                continue;
            var previous = levels.GetValueOrDefault(id);
            if (previous != level)
                SetPlayerLevel(attribute, avatar, id, previous, level, id == purchaser ? previousHealth : null);
            else if (id == purchaser)
                PunManager.instance.UpdateStat(attribute.Stat, id, level);
        }

        // Keep participants already represented in the save aligned even if they disconnected.
        foreach (string id in levels.Keys.Union(StatsManager.instance.playerNames.Keys).ToArray())
        {
            if (HasTemporary(index, id))
                continue;
            if (!applied.Contains(id) || level == 0)
                levels[id] = level;
        }
        rules[index].TeamLevel = level;
    }

    private void SetPlayerLevel(Attribute attribute, PlayerAvatar avatar, string id, int previous, int level,
        int? previousHealth)
    {
        var manager = PunManager.instance;
        bool initializing = multiplayer && LateJoining.Instance?.IsJoining(avatar) == true;
        int delta = level - previous;
        if (attribute.IsHealth && !initializing && avatar.playerHealth
            && HealthSet?.GetValue(avatar.playerHealth) is true && Health?.GetValue(avatar.playerHealth) is int hp)
        {
            int maxHealth = 100 + 20 * level;
            int health = Math.Min(previousHealth ?? hp, maxHealth);
            // The native negative health upgrade invokes Hurt on the owner.
            if (multiplayer)
                avatar.photonView.RPC(nameof(PlayerHealth.UpdateHealthRPC), RpcTarget.All, health, maxHealth, false, false);
            else
                avatar.playerHealth.UpdateHealthRPC(health, maxHealth, false, false, default);
        }
        else if (!initializing && !attribute.IsHealth)
        {
            if (multiplayer)
                manager.GetComponent<PhotonView>().RPC(nameof(PunManager.TesterUpgradeCommandRPC), RpcTarget.All,
                    id, attribute.Name, delta);
            else
                manager.TesterUpgradeCommandRPC(id, attribute.Name, delta, default);
        }

        // Publish the exact saved value as well as applying the vanilla live effect.
        manager.UpdateStat(attribute.Stat, id, level);
        attribute.Levels(StatsManager.instance)[id] = level;
    }

    private static IEnumerable<(PlayerAvatar Avatar, string Id)> Players()
    {
        if (!GameDirector.instance || !GameManager.instance)
            yield break;

        bool online = GameManager.Multiplayer();
        foreach (var avatar in SemiFunc.PlayerGetAll())
        {
            if (!avatar || (online && (!avatar.photonView || avatar.photonView.Owner is not { IsInactive: false })))
                continue;
            string id = SemiFunc.PlayerGetSteamID(avatar);
            if (!string.IsNullOrEmpty(id))
                yield return (avatar, id);
        }
    }

    // 原版发送玩家属性快照前，先把共享等级和适用上限写进游戏属性表。
    internal void PrepareNativeSnapshot()
    {
        if (!HasAuthority || !StatsManager.instance || !RequiresPlayerIdentity)
            return;
        RefreshSession();
        bool preparingScene = InRun && LevelGenerator.Instance && !LevelGenerator.Instance.Generated;
        var players = Players().ToArray();
        for (int i = 0; i < Attributes.Length; i++)
        {
            var rule = rules[i];
            if (!preparingScene && (!Shared || rule.TeamLevel.HasValue))
                continue;
            var levels = Attributes[i].Levels(StatsManager.instance);
            if (Shared)
            {
                int level = ClampLevel(rule.TeamLevel ?? levels.Values.DefaultIfEmpty().Max(), rule.Limit);
                rule.TeamLevel = level;
                foreach (var id in levels.Keys.Union(StatsManager.instance.playerNames.Keys).ToArray())
                    if (!HasTemporary(i, id))
                        levels[id] = level;
            }
            else if (rule.Limit > 0)
            {
                foreach (var id in levels.Keys.ToArray())
                    levels[id] = ClampLevel(levels[id], rule.Limit);
            }
            foreach (var (_, id) in players)
                PreparePlayer(i, id, broadcast: false);
        }
    }

    internal void PreparePlayer(PlayerAvatar avatar)
    {
        string id = SemiFunc.PlayerGetSteamID(avatar);
        if (HasAuthority && InRun && StatsManager.instance && !string.IsNullOrEmpty(id))
        {
            RefreshSession();
            for (int i = 0; i < Attributes.Length; i++)
                PreparePlayer(i, id, broadcast: false);
        }
    }

    internal void OnPlayerEntered(Player player)
    {
        if (PlayerBans.Instance?.IsBanned(player) == true)
            return;
        if (!HasAuthority || !InRun || !StatsManager.instance || !PunManager.instance || player.IsLocal
            || player.IsInactive || string.IsNullOrEmpty(player.UserId))
            return;
        if (!PunManager.instance.TryGetComponent<PhotonView>(out var view) || view.ViewID == 0)
            return;
        RefreshSession();
        for (int i = 0; i < Attributes.Length; i++)
            PreparePlayer(i, player.UserId, broadcast: true);
    }

    private static int HostLevel(int index)
    {
        var levels = Attributes[index].Levels(StatsManager.instance);
        var host = SemiFunc.PlayerAvatarLocal();
        string id = host ? SemiFunc.PlayerGetSteamID(host) : string.Empty;
        return string.IsNullOrEmpty(id) ? 0 : levels.GetValueOrDefault(id);
    }

    private void PreparePlayer(int index, string id, bool broadcast)
    {
        var rule = rules[index];
        var attribute = Attributes[index];
        var levels = attribute.Levels(StatsManager.instance);
        bool known = levels.TryGetValue(id, out int current);
        // 临时值优先于共享基准，不受该属性上限影响，但仍限制在游戏等级范围内。
        int level = temporary.TryGetValue((id, index), out var temp)
            ? Math.Min(temp.Level, attribute.Maximum)
            : ClampLevel(Shared ? HostLevel(index)
                : known ? current : rule.TeamLevel ?? current, rule.Limit);
        if (level == current && (!broadcast || !(rule.TeamLevel.HasValue || (known && rule.Limit > 0))))
            return;
        if (broadcast)
            PunManager.instance.UpdateStat(attribute.Stat, id, level);
        levels[id] = level;
    }

    private static int FindAttribute(ItemUpgrade item)
    {
        if (!item.isPlayerUpgrade)
            return -1;
        for (int i = 0; i < Attributes.Length; i++)
        {
            if (item.GetComponent(Attributes[i].ItemType))
                return i;
        }
        return -1;
    }

    internal (int Index, string Id, int Before, int? Health)? ReadPurchase(ItemUpgrade item, ItemToggle toggle)
    {
        if (!HasAuthority || !InRun || !StatsManager.instance || !PunManager.instance
            || !(Shared || rules.Any(rule => rule.Limit > 0)))
            return null;
        RefreshSession();
        int index = FindAttribute(item);
        if (index < 0 || (!Shared && rules[index].Limit == 0) || TogglePlayer?.GetValue(toggle) is not int actorViewId)
            return null;
        var buyer = SemiFunc.PlayerAvatarGetFromPhotonID(actorViewId);
        if (buyer == null || !buyer || (multiplayer && (!buyer.photonView || buyer.photonView.Owner is not { IsInactive: false })))
            return null;
        string id = SemiFunc.PlayerGetSteamID(buyer);
        if (string.IsNullOrEmpty(id))
            return null;
        var attribute = Attributes[index];
        int level = attribute.Levels(StatsManager.instance).GetValueOrDefault(id);
        int? hp = attribute.IsHealth && buyer.playerHealth ? Health?.GetValue(buyer.playerHealth) as int? : null;
        return (index, id, level, hp);
    }

    internal void FinishPurchase(int index, string id, int before, int? health)
    {
        var levels = Attributes[index].Levels(StatsManager.instance);
        if (levels.GetValueOrDefault(id) <= before)
            return;
        var rule = rules[index];
        try
        {
            if (Shared)
            {
                int previous = rule.TeamLevel ?? before;
                int target = NextSharedLevel(previous, rule.Limit);
                SetTeamLevel(index, target, id, target == previous ? health : null);
                RefreshItemLocks();
            }
            else if (rule.Limit > 0 && levels[id] > rule.Limit)
            {
                var avatar = SemiFunc.PlayerAvatarGetFromSteamID(id);
                if (avatar)
                    SetPlayerLevel(Attributes[index], avatar, id, levels[id], rule.Limit, health);
            }
        }
        catch (Exception error)
        {
            logger.LogError($"Could not share {Attributes[index].Name} after item use: {error}");
        }
    }

    internal static int NextSharedLevel(int current, int limit) =>
        (limit > 0 && current >= limit) || current == int.MaxValue ? current : current + 1;

    internal void TrackItem(ItemToggle toggle)
    {
        if (!HasAuthority || !InRun)
            return;
        RefreshSession();
        if (!Shared || !toggle.TryGetComponent<ItemUpgrade>(out var item))
            return;
        int index = FindAttribute(item);
        if (index >= 0)
            UpdateItemLock(index, toggle);
    }

    internal bool IsItemLocked(ItemToggle toggle, int viewId)
    {
        if (lockedItems.ContainsKey(toggle))
            return true;
        if (!HasAuthority || !StatsManager.instance || !rules.Any(rule => rule.Limit > 0)
            || !toggle.TryGetComponent<ItemUpgrade>(out var item))
            return false;
        int index = FindAttribute(item);
        if (index < 0 || rules[index].Limit == 0)
            return false;
        var avatar = SemiFunc.PlayerAvatarGetFromPhotonID(viewId);
        return avatar && Attributes[index].Levels(StatsManager.instance)
            .GetValueOrDefault(SemiFunc.PlayerGetSteamID(avatar)) >= rules[index].Limit;
    }

    private void RefreshItemLocks()
    {
        ForgetDestroyedItems();
        if (lockedItems.Count == 0 && (!Shared || !rules.Any(rule => rule.Limit > 0 && rule.TeamLevel >= rule.Limit)))
            return;
        foreach (var item in UnityEngine.Object.FindObjectsByType<ItemUpgrade>(FindObjectsSortMode.None))
        {
            int index = FindAttribute(item);
            if (index >= 0 && item.TryGetComponent<ItemToggle>(out var toggle))
                UpdateItemLock(index, toggle);
        }
    }

    private void UpdateItemLock(int index, ItemToggle toggle)
    {
        var rule = rules[index];
        bool locked = Shared && rule.Limit > 0 && rule.TeamLevel >= rule.Limit;
        if (locked == lockedItems.ContainsKey(toggle))
            return;
        if (locked && ToggleDisabled?.GetValue(toggle) is not false)
            return;
        if (!SetItemDisabled(toggle, locked))
            return;
        if (locked)
            lockedItems.Add(toggle, index);
        else
            lockedItems.Remove(toggle);
    }

    private bool SetItemDisabled(ItemToggle toggle, bool disabled)
    {
        if (!multiplayer)
        {
            toggle.ToggleDisable(disabled);
            return true;
        }
        if (!toggle.TryGetComponent<PhotonView>(out var view) || view.ViewID == 0)
            return false;
        // ItemToggle.Start may not have cached the view when a new item is found.
        view.RPC("ToggleDisableRPC", RpcTarget.All, disabled);
        return true;
    }

    internal void SyncItemLocks(Player player)
    {
        foreach (var toggle in lockedItems.Keys)
        {
            if (toggle && toggle.TryGetComponent<PhotonView>(out var view) && view.ViewID != 0)
                view.RPC("ToggleDisableRPC", player, true);
        }
    }

    // 中途加入者完成生成后补发有效的升级数据和升级道具占用状态。
    internal void SyncFinishingArrival(PlayerAvatar avatar, Player player)
    {
        if (!RequiresPlayerIdentity)
            return;
        string id = SemiFunc.PlayerGetSteamID(avatar);
        if (string.IsNullOrEmpty(id))
            return;
        PreparePlayer(avatar);
        var view = PunManager.instance.GetComponent<PhotonView>();
        for (int i = 0; i < Attributes.Length; i++)
        {
            // 共享升级开启时，即使某个属性没有单独编辑过，也要把 PreparePlayer 算出的队内等级补发给后来者。
            if (!Shared && !rules[i].TeamLevel.HasValue && rules[i].Limit == 0
                && !HasTemporary(i, id))
                continue;
            var attribute = Attributes[i];
            int level = attribute.Levels(StatsManager.instance).GetValueOrDefault(id);
            view.RPC(nameof(PunManager.UpdateStatRPC), player, attribute.Stat, id, level);
        }
        SyncItemLocks(player);
        logger.LogInfo($"Team upgrade sync: actor={player.ActorNumber}, shared={Shared}, attributes={Attributes.Length}.");
    }

    internal void ForgetDestroyedItems()
    {
        foreach (var item in lockedItems.Keys.Where(item => !item).ToArray())
            lockedItems.Remove(item);
    }

    private void RefreshLocks()
    {
        if (lockedItems.Count == 0 || !HasAuthority)
            return;
        ForgetDestroyedItems();
        foreach (var entry in lockedItems.ToArray())
            UpdateItemLock(entry.Value, entry.Key);
    }

    internal void Dispose()
    {
        if (HasAuthority && room == RoomControls.CurrentRoom)
        {
            foreach (var toggle in lockedItems.Keys)
            {
                if (toggle)
                    SetItemDisabled(toggle, false);
            }
        }
        lockedItems.Clear();
        temporary.Clear();
    }
}
