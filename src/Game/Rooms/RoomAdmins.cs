using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using BepInEx.Logging;
using ExitGames.Client.Photon;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;

namespace RoomTools.Game;

internal sealed partial class RoomAdmins : IDisposable
{
    internal enum Action { Heal, Revive, Kick, Kill, Knockdown, StandUp, MoveToPlayer, BringPlayer, MoveToTruck, BanRoom, BanPermanent, TeamHeal, TeamRevive, TeamToTruck }
    internal enum WorldAction { MoveToHost, GoToPlayer, Recharge, RestoreValue, DeleteEquipment, EnemyKill, EnemyFreeze, EnemyProtect, EnemyGoTo, EnemyFreezeOn, EnemyFreezeOff }
    internal enum RoundAction { OpenExtraction, CancelExtraction, FinishExtraction }

    private const byte EventCode = 171;
    private const string Protocol = "hongliyuu.roomtools.admin.1";
    private const int MaximumWorldBatchTargets = 256;
    private const byte Query = 0, Roles = 1, Request = 2, Reply = 3, WorldRequest = 4, ConfigRequest = 5, SpawnRequest = 6,
        CapacityRequest = 7, TemporaryRequest = 8, WorldBatchRequest = 9, RoundRequest = 10, TransitionRequest = 11,
        BanListRequest = 12, BanListReply = 13, UnbanRequest = 14;
    internal static RoomAdmins? Instance { get; private set; }
    private readonly ConfigFile config;
    private readonly Dictionary<string, ConfigEntryBase> configEntries = new(StringComparer.Ordinal);
    private readonly ConfigEntry<string> saved;
    private readonly ManualLogSource logger;
    private readonly RoomActivity activity;
    private readonly Func<Player, int, Action, bool> execute;
    private readonly Func<Player, int, WorldAction, bool> executeWorld;
    private readonly Func<Player, int, string, string, int, int, int, ManualLogSource, bool> executeSpawn;
    private readonly System.Action<bool> reply;
    private readonly Dictionary<string, string> grants = new(StringComparer.Ordinal);
    private readonly HashSet<int> inheritedRoles = new();
    private readonly Dictionary<int, float> nextRequest = new();
    private readonly Dictionary<int, float> nextBanListRequest = new();
    private readonly LoadBalancingClient client;
    private Room? room;
    private int host;
    private int[] roles = Array.Empty<int>();
    private float nextSync;
    private int requestId = BitConverter.ToInt32(Guid.NewGuid().ToByteArray(), 0) & 0x3fffffff;
    private int pending;
    private float deadline;

    internal RoomAdmins(ConfigFile config, ManualLogSource logger, RoomActivity activity,
        Func<Player, int, Action, bool> execute, Func<Player, int, WorldAction, bool> executeWorld,
        Func<Player, int, string, string, int, int, int, ManualLogSource, bool> executeSpawn,
        System.Action<bool> reply)
    {
        this.logger = logger;
        this.activity = activity;
        this.execute = execute;
        this.executeWorld = executeWorld;
        this.executeSpawn = executeSpawn;
        this.reply = reply;
        this.config = config;
        CacheConfigEntries();
        saved = config.Bind("Moderation", "Administrators", string.Empty, "Accounts authorized as administrators in rooms you host.");
        foreach (string entry in saved.Value.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = entry.Split(':');
            if (parts.Length != 2)
                continue;
            try
            {
                string id = Decode(parts[0]);
                if (!string.IsNullOrWhiteSpace(id))
                    grants[id] = Decode(parts[1]);
            }
            catch (FormatException)
            {
                logger.LogWarning("Could not read an administrator entry.");
            }
        }
        client = PhotonNetwork.NetworkingClient;
        client.EventReceived += Receive;
        config.SettingChanged += OnSettingChanged;
        Instance = this;
    }

    internal int Revision { get; private set; }
    internal bool CanEditSaved => RoomControls.CurrentRoom == null || RoomControls.HostRoom != null;
    internal IEnumerable<KeyValuePair<string, string>> Saved => grants;
    internal bool IsAdmin(int actor) => actor > 0 && Array.IndexOf(roles, actor) >= 0;
    internal bool CanGrant(PlayerSummary target) => ResolveTarget(target) != null
        && PlayerAbilities.RoomToolsInstalled(target) == true;
    internal bool HasGrant(PlayerSummary target) => target.AccountId is { } id && grants.ContainsKey(id);

    // 房主交接时把旧房主当前房间内的管理员角色带入本局，但不写入新房主的管理员名单。
    internal void AdoptRoles()
    {
        foreach (int actor in roles)
            inheritedRoles.Add(actor);
        Revision++;
    }
    internal bool CanRequest => room != null && room == RoomControls.CurrentRoom && host == room.MasterClientId
        && room != RoomControls.HostRoom && PhotonNetwork.LocalPlayer is { } local && IsAdmin(local.ActorNumber);
    internal static bool CanAdminRequest => Instance?.CanRequest == true;

    internal string Toggle(PlayerSummary target)
    {
        if (!CanGrant(target) || ResolveTarget(target) is not { } player || PlayerBans.Account(player) is not { } id)
            return "playerActionUnavailable";
        return Set(id, player.NickName ?? string.Empty, !grants.ContainsKey(id));
    }

    internal string Revoke(string id) => CanEditSaved && grants.TryGetValue(id, out string name)
        ? Set(id, name, false) : "playerActionUnavailable";

    private string Set(string id, string name, bool allow)
    {
        string previous = saved.Value;
        if (allow)
            grants[id] = name;
        else
            grants.Remove(id);
        try
        {
            saved.Value = string.Join(";", grants.Select(pair => Encode(pair.Key) + ":" + Encode(pair.Value)));
        }
        catch (Exception error)
        {
            if (allow)
                grants.Remove(id);
            else
                grants[id] = name;
            try { saved.Value = previous; }
            catch (Exception restoreError) { logger.LogWarning($"Could not restore administrator configuration: {restoreError}"); }
            logger.LogWarning($"Could not save administrator configuration: {error}");
            return "adminSaveFailed";
        }
        Revision++;
        activity.Add(allow ? "adminGrant" : "adminRevoke", name, id, "activitySuccess");
        Refresh();
        return allow ? "adminGranted" : "adminRevoked";
    }

    internal bool CanAct(PlayerSummary target, Action action) => CanRequest && target.ActorNumber > 0
        && AllowsTarget(action, target.ActorNumber == PhotonNetwork.LocalPlayer.ActorNumber,
            target.IsHost || IsAdmin(target.ActorNumber));

    private static bool AllowsTarget(Action action, bool self, bool protectedPlayer) => action switch
    {
        Action.Heal or Action.TeamHeal or Action.TeamRevive or Action.TeamToTruck => true,
        Action.Revive => !self,
        Action.Kick or Action.Kill or Action.Knockdown or Action.StandUp
            or Action.MoveToPlayer or Action.BringPlayer or Action.MoveToTruck
            or Action.BanRoom or Action.BanPermanent => !self && !protectedPlayer,
        _ => false
    };


    internal void Refresh()
    {
        RefreshRoom();
        if (room == null)
            return;
        if (pending != 0 && Time.unscaledTime >= deadline)
        {
            pending = 0;
            reply(false);
        }
        if (room == RoomControls.HostRoom)
        {
            foreach (int actor in nextRequest.Keys.Where(actor => room.GetPlayer(actor, false) == null).ToArray())
                nextRequest.Remove(actor);
            foreach (int actor in nextBanListRequest.Keys.Where(actor => room.GetPlayer(actor, false) == null).ToArray())
                nextBanListRequest.Remove(actor);
            var current = room.Players.Values.Where(player => IsGrantedPlayer(player) || inheritedRoles.Contains(player.ActorNumber))
                .Select(player => player.ActorNumber).OrderBy(id => id).ToArray();
            if (!current.SequenceEqual(roles))
            {
                roles = current;
                Revision++;
                PhotonNetwork.RaiseEvent(EventCode, new object[] { Protocol, Roles, roles },
                    new RaiseEventOptions { Receivers = ReceiverGroup.Others }, SendOptions.SendReliable);
            }
        }
        else if (Time.unscaledTime >= nextSync)
        {
            nextSync = Time.unscaledTime + 10f;
            SendTo(host, Query);
        }
    }

    public void Dispose()
    {
        client.EventReceived -= Receive;
        if (Instance == this)
            Instance = null;
    }

    private void RefreshRoom()
    {
        var current = RoomControls.CurrentRoom;
        int master = current?.MasterClientId ?? 0;
        if (room == current && host == master)
            return;
        if (room != current)
            inheritedRoles.Clear();
        else if (current != null && master > 0 && PhotonNetwork.LocalPlayer is { } local
            && local.ActorNumber == master && master != host)
        {
            // 本地成为新房主时保留从旧房主收到的管理员角色，Refresh 会把这些角色并入当前名单。
            foreach (int actor in roles)
                inheritedRoles.Add(actor);
        }
        room = current;
        host = master;
        roles = Array.Empty<int>();
        Revision++;
        pending = 0;
        nextSync = 0;
        nextRequest.Clear();
        nextBanListRequest.Clear();
    }

    private bool IsGrantedPlayer(Player player) => !player.IsInactive && !player.IsMasterClient
        && PlayerBans.Account(player) is { } id && grants.ContainsKey(id)
        && PlayerBans.Instance?.IsBanned(player) != true;

    private static Player? ResolveTarget(PlayerSummary target) => PlayerRoster.CanKick(target)
        && RoomControls.HostRoom?.GetPlayer(target.ActorNumber, false) is { } player
        && PlayerBans.Account(player) is { } id && id == target.AccountId ? player : null;


    private static bool SendTo(int actor, byte kind, params object[] payload)
    {
        if (actor <= 0)
            return false;
        var data = new object[payload.Length + 2];
        data[0] = Protocol;
        data[1] = kind;
        Array.Copy(payload, 0, data, 2, payload.Length);
        return PhotonNetwork.RaiseEvent(EventCode, data, new RaiseEventOptions { TargetActors = new[] { actor } },
            SendOptions.SendReliable);
    }

    private static bool IsSharedType(Type type) =>
        type == typeof(bool) || type == typeof(int) || type == typeof(float) || type.IsEnum;

    private void CacheConfigEntries()
    {
        configEntries.Clear();
        foreach (var entry in config)
            if (RoomStateSync.IsSharedSection(entry.Key.Section) && IsSharedType(entry.Value.SettingType))
                configEntries[ConfigKey(entry.Key)] = entry.Value;
    }

    private static string ConfigKey(ConfigDefinition definition) => definition.Section + "/" + definition.Key;

    // 管理员本地改共享配置时只把变化发给房主，房主落盘并通过 RoomStateSync 广播。
    private void OnSettingChanged(object sender, SettingChangedEventArgs args)
    {
        if (!CanRequest || args.ChangedSetting is not { } entry
            || !RoomStateSync.IsSharedSection(entry.Definition.Section) || !IsSharedType(entry.SettingType))
            return;
        object value = entry.SettingType.IsEnum ? entry.BoxedValue.ToString()! : entry.BoxedValue;
        SendTo(host, ConfigRequest, entry.Definition.Section, entry.Definition.Key, value);
    }

    private bool ApplyConfig(int sender, string section, string key, object value)
    {
        CacheConfigEntries();
        if (!configEntries.TryGetValue(section + "/" + key, out var entry))
            return false;
        var type = entry.SettingType;
        if (type.IsEnum && value is string name && name.Length <= 64 && Enum.TryParse(type, name, out var parsed))
            value = parsed;
        if (value.GetType() != type || (type.IsEnum && !Enum.IsDefined(type, value))
            || (value is float real && !float.IsFinite(real))
            || entry.Description.AcceptableValues?.IsValid(value) == false)
            return false;
        entry.BoxedValue = value;
        activity.Add("adminConfig", null, null, "activitySuccess", operatorName: null);
        return true;
    }

    private static string Encode(string value) => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(value));
    private static string Decode(string value) => System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(value));
}
