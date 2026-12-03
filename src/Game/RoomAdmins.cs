using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using BepInEx.Logging;
using ExitGames.Client.Photon;
using Photon.Pun;
using Photon.Realtime;
using RoomTools.Features.Players;
using UnityEngine;

namespace RoomTools.Game;

internal sealed class RoomAdmins : IDisposable
{
    internal enum Action { Heal, Revive, Kick, Kill, Knockdown, StandUp, MoveToPlayer, BringPlayer, MoveToTruck, BanRoom, BanPermanent, TeamHeal, TeamRevive, TeamToTruck }
    internal enum WorldAction { MoveToHost, GoToPlayer, Recharge, RestoreValue, DeleteEquipment, EnemyKill, EnemyFreeze, EnemyProtect, EnemyGoTo, EnemyFreezeOn, EnemyFreezeOff }
    internal enum RoundAction { OpenExtraction, CancelExtraction, FinishExtraction }

    private const byte EventCode = 171;
    private const string Protocol = "hongliyuu.roomtools.admin.1";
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

    internal string Send(PlayerSummary target, Action action)
    {
        if (!CanAct(target, action))
            return "playerActionUnavailable";
        if (pending != 0)
            return "adminRequestPending";
        int id = ++requestId;
        if (!SendTo(host, Request, id, target.ActorNumber, (int)action))
            return "playerActionUnavailable";
        pending = id;
        deadline = Time.unscaledTime + 5f;
        return "adminRequestSent";
    }

    internal string SendWorld(int viewId, WorldAction action)
    {
        if (!CanRequest || viewId <= 0)
            return "playerActionUnavailable";
        if (pending != 0)
            return "adminRequestPending";
        int id = ++requestId;
        if (!SendTo(host, WorldRequest, id, viewId, (int)action))
            return "playerActionUnavailable";
        pending = id;
        deadline = Time.unscaledTime + 5f;
        return "adminRequestSent";
    }

    internal string SendWorldBatch(int[] viewIds, WorldAction action)
    {
        if (!CanRequest || viewIds.Length == 0)
            return "playerActionUnavailable";
        if (pending != 0)
            return "adminRequestPending";
        int id = ++requestId;
        if (!SendTo(host, WorldBatchRequest, id, viewIds, (int)action))
            return "playerActionUnavailable";
        pending = id;
        deadline = Time.unscaledTime + 5f;
        return "adminRequestSent";
    }

    internal string SendSpawn(int kind, string name, string path, int quantity, int destination, int teammate)
    {
        if (!CanRequest)
            return "playerActionUnavailable";
        if (pending != 0)
            return "adminRequestPending";
        int id = ++requestId;
        if (!SendTo(host, SpawnRequest, id, kind, name, path, quantity, destination, teammate))
            return "playerActionUnavailable";
        pending = id;
        deadline = Time.unscaledTime + 5f;
        return "adminRequestSent";
    }

    internal string SendCapacity(int value)
    {
        if (!CanRequest || value <= 0)
            return "playerActionUnavailable";
        if (pending != 0)
            return "adminRequestPending";
        int id = ++requestId;
        if (!SendTo(host, CapacityRequest, id, value))
            return "playerActionUnavailable";
        pending = id;
        deadline = Time.unscaledTime + 5f;
        return "adminRequestSent";
    }

    internal string SendTemporary(string id, int index, int level)
    {
        if (!CanRequest || string.IsNullOrEmpty(id) || index < 0)
            return "playerActionUnavailable";
        if (pending != 0)
            return "adminRequestPending";
        int request = ++requestId;
        if (!SendTo(host, TemporaryRequest, request, id, index, level, 1))
            return "playerActionUnavailable";
        pending = request;
        deadline = Time.unscaledTime + 5f;
        return "adminRequestSent";
    }

    internal string SendTemporaryClear(string id, int index)
    {
        if (!CanRequest || index < -1)
            return "playerActionUnavailable";
        if (pending != 0)
            return "adminRequestPending";
        int request = ++requestId;
        if (!SendTo(host, TemporaryRequest, request, id ?? string.Empty, index, 0, 0))
            return "playerActionUnavailable";
        pending = request;
        deadline = Time.unscaledTime + 5f;
        return "adminRequestSent";
    }

    internal string SendRound(RoundAction action, int viewId)
    {
        if (!CanRequest || viewId <= 0)
            return "playerActionUnavailable";
        if (pending != 0)
            return "adminRequestPending";
        int request = ++requestId;
        if (!SendTo(host, RoundRequest, request, (int)action, viewId))
            return "playerActionUnavailable";
        pending = request;
        deadline = Time.unscaledTime + 5f;
        return "adminRequestSent";
    }

    internal string SendTransition(string action, string target)
    {
        if (!CanRequest || string.IsNullOrEmpty(action))
            return "playerActionUnavailable";
        if (pending != 0)
            return "adminRequestPending";
        int request = ++requestId;
        if (!SendTo(host, TransitionRequest, request, action, target ?? string.Empty))
            return "playerActionUnavailable";
        pending = request;
        deadline = Time.unscaledTime + 5f;
        return "adminRequestSent";
    }

    internal void SendBanList()
    {
        if (CanRequest)
            SendTo(host, BanListRequest);
    }

    internal string SendUnban(string account, bool permanent)
    {
        if (!CanRequest || string.IsNullOrEmpty(account))
            return "playerActionUnavailable";
        if (pending != 0)
            return "adminRequestPending";
        int request = ++requestId;
        if (!SendTo(host, UnbanRequest, request, account, permanent))
            return "playerActionUnavailable";
        pending = request;
        deadline = Time.unscaledTime + 5f;
        return "adminRequestSent";
    }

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
    }

    private bool IsGrantedPlayer(Player player) => !player.IsInactive && !player.IsMasterClient
        && PlayerBans.Account(player) is { } id && grants.ContainsKey(id)
        && PlayerBans.Instance?.IsBanned(player) != true;

    private static Player? ResolveTarget(PlayerSummary target) => PlayerRoster.CanKick(target)
        && RoomControls.HostRoom?.GetPlayer(target.ActorNumber, false) is { } player
        && PlayerBans.Account(player) is { } id && id == target.AccountId ? player : null;

    // 客机仅处理当前房主的消息，房主执行操作前重查发起人授权和目标权限。
    private void Receive(EventData data)
    {
        if (data.Code != EventCode || data.CustomData is not object[] message || message.Length < 2
            || message[0] is not string protocol || protocol != Protocol || message[1] is not byte kind)
            return;
        RefreshRoom();
        if (room?.GetPlayer(data.Sender, false) is not { IsInactive: false, IsLocal: false } sender)
            return;
        if (room != RoomControls.HostRoom)
        {
            if (data.Sender != host)
                return;
            if (kind == Roles && message.Length == 3 && message[2] is int[] actors && !roles.SequenceEqual(actors))
            {
                roles = actors;
                Revision++;
            }
            if (kind == Reply && message.Length == 4 && message[2] is int id && pending != 0
                && id == pending && message[3] is bool success)
            {
                pending = 0;
                reply(success);
            }
            if (kind == BanListReply && message.Length == 5 && message[2] is string[] accounts
                && message[3] is string[] names && message[4] is bool[] permanent)
                PlayerBans.Instance?.AdoptRemoteBans(accounts, names, permanent);
            return;
        }

        float now = Time.unscaledTime;
        if (kind == Query && message.Length == 2)
        {
            if (nextRequest.GetValueOrDefault(data.Sender) > now)
                return;
            nextRequest[data.Sender] = now + 0.3f;
            SendTo(data.Sender, Roles, roles);
            return;
        }
        if (kind == ConfigRequest && message.Length == 5 && message[2] is string section
            && message[3] is string key && message[4] is { } value)
        {
            if (IsGrantedPlayer(sender))
                ApplyConfig(data.Sender, section, key, value);
            return;
        }
        if (kind == TemporaryRequest && message.Length == 7 && message[2] is int temporaryRequest
            && message[3] is string temporaryId && message[4] is int temporaryIndex
            && message[5] is int temporaryLevel && message[6] is int temporaryApply)
        {
            if (!IsGrantedPlayer(sender))
            {
                SendTo(data.Sender, Reply, temporaryRequest, false);
                return;
            }
            bool changed;
            if (temporaryApply == 0)
                changed = temporaryIndex < 0
                    ? TeamUpgrades.Instance?.ClearAllTemporary() == true
                    : TeamUpgrades.Instance?.ClearTemporary(temporaryId, temporaryIndex) == true;
            else
            {
                var avatar = string.IsNullOrEmpty(temporaryId) ? null : SemiFunc.PlayerAvatarGetFromSteamID(temporaryId);
                changed = avatar && TeamUpgrades.Instance?.SetTemporary(avatar, temporaryIndex, temporaryLevel) == true;
            }
            SendTo(data.Sender, Reply, temporaryRequest, changed);
            return;
        }
        if (kind == TransitionRequest && message.Length == 5 && message[2] is int transitionRequest
            && message[3] is string transitionAction && message[4] is string transitionTarget)
        {
            if (!IsGrantedPlayer(sender) || RunManager.instance is not { } run || !run.levelCurrent)
            {
                SendTo(data.Sender, Reply, transitionRequest, false);
                return;
            }
            var origin = run.levelCurrent;
            var targetLevel = string.IsNullOrEmpty(transitionTarget) ? null
                : run.levels.FirstOrDefault(level => level && level.name == transitionTarget);
            bool applied = transitionAction switch
            {
                "returnShop" => RoundControls.TryGoToShop(origin),
                "roundRestart" => RoundControls.TryRestart(origin),
                "roundSkip" => RoundControls.TrySkip(origin),
                "roundReturnLobby" => RoundControls.TryReturnToLobby(origin),
                "changeMap" => targetLevel && RoundControls.TryChangeMap(origin, targetLevel),
                "shopReload" or "shopSwitch" => targetLevel && RoundControls.TryReloadShop(origin, targetLevel),
                _ => false
            };
            SendTo(data.Sender, Reply, transitionRequest, applied);
            return;
        }
        if (kind == RoundRequest && message.Length == 5 && message[2] is int roundRequest
            && message[3] is int roundAction && message[4] is int roundView)
        {
            if (!IsGrantedPlayer(sender) || roundView <= 0
                || roundAction < 0 || roundAction > (int)RoundAction.FinishExtraction)
            {
                SendTo(data.Sender, Reply, roundRequest, false);
                return;
            }
            var view = PhotonView.Find(roundView);
            var point = view ? view.GetComponent<ExtractionPoint>() : null;
            bool applied = point && ((RoundAction)roundAction) switch
            {
                RoundAction.OpenExtraction => RoundControls.TryOpenExtraction(point),
                RoundAction.CancelExtraction => RoundControls.TryCancelExtraction(point),
                RoundAction.FinishExtraction => RoundControls.TryFinishExtraction(point),
                _ => false
            };
            SendTo(data.Sender, Reply, roundRequest, applied);
            return;
        }
        if (kind == BanListRequest && message.Length == 2)
        {
            if (!IsGrantedPlayer(sender))
                return;
            var entries = PlayerBans.Instance?.ReadBans().ToArray() ?? Array.Empty<(string Account, string Name, bool Permanent)>();
            SendTo(data.Sender, BanListReply, entries.Select(entry => entry.Account).ToArray(),
                entries.Select(entry => entry.Name).ToArray(), entries.Select(entry => entry.Permanent).ToArray());
            return;
        }
        if (kind == UnbanRequest && message.Length == 5 && message[2] is int unbanRequest
            && message[3] is string unbanAccount && message[4] is bool unbanPermanent)
        {
            if (!IsGrantedPlayer(sender))
            {
                SendTo(data.Sender, Reply, unbanRequest, false);
                return;
            }
            string result = PlayerBans.Instance?.Unban(unbanAccount, unbanPermanent) ?? "playerActionUnavailable";
            SendTo(data.Sender, Reply, unbanRequest, result is "banRemoved" or "banOtherScopeRemains");
            return;
        }
        if (kind == CapacityRequest && message.Length == 4 && message[2] is int capacityRequest
            && message[3] is int capacity)
        {
            if (!IsGrantedPlayer(sender))
            {
                SendTo(data.Sender, Reply, capacityRequest, false);
                return;
            }
            bool applied = RoomControls.CurrentRoom is { } current && RoomControls.CanSetCapacity(current)
                && RoomControls.SetCapacity(current, capacity);
            SendTo(data.Sender, Reply, capacityRequest, applied);
            return;
        }
        if (kind == SpawnRequest && message.Length == 9 && message[2] is int spawnRequest
            && message[3] is int spawnKind && message[4] is string spawnName && message[5] is string spawnPath
            && message[6] is int spawnQuantity && message[7] is int spawnDestination
            && message[8] is int spawnTeammate)
        {
            if (nextRequest.GetValueOrDefault(data.Sender) > now)
                return;
            nextRequest[data.Sender] = now + 0.3f;
            if (!IsGrantedPlayer(sender))
            {
                SendTo(data.Sender, Reply, spawnRequest, false);
                return;
            }
            SendTo(data.Sender, Reply, spawnRequest, executeSpawn(sender, spawnKind, spawnName, spawnPath,
                spawnQuantity, spawnDestination, spawnTeammate, logger));
            return;
        }
        if (kind == WorldBatchRequest && message.Length == 5 && message[2] is int batchRequest
            && message[3] is int[] batchViews && message[4] is int batchAction
            && batchAction >= 0 && batchAction <= (int)WorldAction.EnemyFreezeOff)
        {
            if (!IsGrantedPlayer(sender))
            {
                SendTo(data.Sender, Reply, batchRequest, false);
                return;
            }
            int changed = 0;
            foreach (int batchView in batchViews)
                if (batchView > 0 && executeWorld(sender, batchView, (WorldAction)batchAction))
                    changed++;
            SendTo(data.Sender, Reply, batchRequest, changed > 0);
            return;
        }
        if (kind == WorldRequest && message.Length == 5 && message[2] is int worldRequest
            && message[3] is int viewId && message[4] is int worldAction
            && worldAction >= 0 && worldAction <= (int)WorldAction.EnemyFreezeOff)
        {
            if (nextRequest.GetValueOrDefault(data.Sender) > now)
                return;
            nextRequest[data.Sender] = now + 0.3f;
            if (!IsGrantedPlayer(sender) || viewId <= 0)
            {
                SendTo(data.Sender, Reply, worldRequest, false);
                return;
            }
            SendTo(data.Sender, Reply, worldRequest, executeWorld(sender, viewId, (WorldAction)worldAction));
            return;
        }
        if (kind != Request || message.Length != 5 || message[2] is not int request
            || message[3] is not int target || message[4] is not int action || action < 0 || action > (int)Action.TeamToTruck)
            return;
        if (nextRequest.GetValueOrDefault(data.Sender) > now)
            return;
        nextRequest[data.Sender] = now + 0.3f;
        if (!IsGrantedPlayer(sender) || room.GetPlayer(target, false) is not { IsInactive: false } recipient
            || !AllowsTarget((Action)action, sender == recipient, recipient.IsMasterClient || IsGrantedPlayer(recipient)
                || IsAdmin(recipient.ActorNumber)))
        {
            SendTo(data.Sender, Reply, request, false);
            return;
        }
        SendTo(data.Sender, Reply, request, execute(sender, target, (Action)action));
    }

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
