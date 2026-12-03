using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using ExitGames.Client.Photon;
using Photon.Pun;
using Photon.Realtime;
using RoomTools.Features.Players;
using UnityEngine;

namespace RoomTools.Game;

internal sealed class RoomStateSync : IDisposable
{
    private const byte EventCode = 176;
    private const string Protocol = "hongliyuu.roomtools.roomState.1";
    private const string DoorProtocol = "hongliyuu.roomtools.lateJoinPoses.1";
    private static readonly HashSet<string> SharedSections = new(StringComparer.Ordinal)
    {
        "LateJoining", "Revival", "Round", "Shop", "ShopDraw", "Enemies",
        "Items", "ChargingStation", "Vehicles", "CartShrink", "TeamUpgrades",
    };
    private static readonly HashSet<string> MigrationSections = new(StringComparer.Ordinal)
    {
        "LateJoining", "Revival", "Round",
    };
    internal static bool IsSharedSection(string section) => SharedSections.Contains(section);
    internal static RoomStateSync? Instance { get; private set; }
    private readonly LoadBalancingClient client = PhotonNetwork.NetworkingClient;
    private readonly TeamUpgrades upgrades;
    private readonly LateJoining lateJoining;
    private readonly RoomAdmins admins;
    private readonly LoadingStatus loading;
    private readonly Dictionary<string, ConfigEntryBase> settings = new(StringComparer.Ordinal);
    private readonly Dictionary<int, float> nextReply = new();
    private Room? room;
    private int host;
    private LevelGenerator? level;
    private int view;
    private int sequence = Guid.NewGuid().GetHashCode();
    private int request;
    private float nextRequest;
    private float retryAfter;
    private float rulesExpire;
    private float progressExpires;
    private int[]? upgradeRules;
    private Dictionary<string, object>? hostSettings;
    private Dictionary<string, object>? lastHostSettings;
    private int[]? lastUpgradeRules;
    private int lastHostActor;
    private bool carryRulesRegistered;
    private Dictionary<int, (LoadingStatus.Stage Phase, int Seconds)>? progress;

    internal RoomStateSync(TeamUpgrades upgrades, LoadingStatus loading, ConfigFile config, RoomAdmins admins,
        LateJoining lateJoining)
    {
        this.upgrades = upgrades;
        this.lateJoining = lateJoining;
        this.admins = admins;
        this.loading = loading;
        foreach (var entry in config)
            if (SharedSections.Contains(entry.Key.Section) && IsSharedValueType(entry.Value.SettingType))
                settings.Add(Key(entry.Key), entry.Value);
        Instance = this;
        client.EventReceived += Receive;
    }

    private bool InObservedRoom => room != null && room == RoomControls.CurrentRoom && host == room.MasterClientId;

    internal int[]? UpgradeRules => InObservedRoom && Time.unscaledTime < rulesExpire ? upgradeRules : null;

    internal static bool IsGuest => RoomControls.CurrentRoom != null && RoomControls.HostRoom == null;
    internal static bool HasHostSettings => Instance is { InObservedRoom: true, hostSettings: not null } sync
        && Time.unscaledTime < sync.rulesExpire;

    internal static T? Read<T>(ConfigEntry<T> entry) where T : struct =>
        Read((ConfigEntryBase)entry) is T value ? value : null;

    // 房主和单机读取本机设置，客机只读取仍在有效期内的房主设置。
    internal static object? Read(ConfigEntryBase entry)
    {
        if (!IsGuest)
            return entry.BoxedValue;
        return HasHostSettings && Instance!.hostSettings!.TryGetValue(Key(entry.Definition), out var value) ? value : null;
    }

    private static string Key(ConfigDefinition definition) => definition.Section + "/" + definition.Key;

    private static bool IsSharedValueType(Type type) =>
        type == typeof(bool) || type == typeof(int) || type == typeof(float) || type.IsEnum;

    internal IReadOnlyDictionary<int, (LoadingStatus.Stage Phase, int Seconds)>? Loading =>
        InObservedRoom && level && ReferenceEquals(level, LoadingStatus.ActiveGenerator()) && Time.unscaledTime < progressExpires
            ? progress : null;

    // 客机定期向当前房主请求设置和加载进度，超时后重新发出请求。
    internal void Refresh(float now)
    {
        TrackContext();
        if (room == null || room == RoomControls.HostRoom || host <= 0 || now < nextRequest
            || (request != 0 && now < retryAfter))
            return;

        int id = unchecked(++sequence);
        if (id == 0)
            id = ++sequence;
        if (Send(host, new object[] { Protocol, id, view, true }))
        {
            request = id;
            retryAfter = now + 2f;
        }
        nextRequest = now + (view == 0 ? 2f : 0.45f);
    }

    // 房主按请求返回设置与进度，客机只接收匹配房主、请求编号和关卡的响应。
    private void Receive(EventData data)
    {
        if (data.Code != EventCode || data.CustomData is not object[] message)
            return;

        if (message.Length == 2 && message[0] is string introProtocol && introProtocol == Protocol
            && message[1] is int introView)
        {
            LateJoinIntro.Receive(data.Sender, introView);
            return;
        }

        if (message.Length == 2 && message[0] is string doorProtocol && doorProtocol == DoorProtocol
            && message[1] is object[] poses)
        {
            if (data.Sender == PhotonNetwork.CurrentRoom?.MasterClientId)
                LateJoinWorldState.ReceivePoses(poses);
            return;
        }

        if (message.Length == 3 && message[0] is string readyProtocol && readyProtocol == Protocol
            && message[1] is int readyView && message[2] is true)
        {
            LateJoining.Instance?.ConfirmGameplay(data.Sender, readyView);
            return;
        }

        if (message.Length is not (4 or 6) || message[0] is not string protocol || protocol != Protocol
            || message[1] is not int id || id == 0 || message[2] is not int requestedView || requestedView < 0)
            return;

        TrackContext();
        if (room == null || room.GetPlayer(data.Sender, false) is not { IsInactive: false, IsLocal: false })
            return;

        float now = Time.unscaledTime;
        if (room == RoomControls.HostRoom)
        {
            if (message.Length != 4 || message[3] is not true
                || nextReply.GetValueOrDefault(data.Sender) > now)
                return;
            nextReply[data.Sender] = now + 0.35f;
            var rules = TeamUpgrades.Instance == upgrades ? new int[TeamUpgrades.Attributes.Length + 1] : Array.Empty<int>();
            if (rules.Length > 0)
            {
                rules[0] = upgrades.Shared ? 1 : 0;
                for (int i = 1; i < rules.Length; i++)
                    rules[i] = upgrades.GetRule(i - 1).Limit;
            }
            var rows = requestedView != 0 && requestedView == view && level
                ? loading.ReadHostProgress(level) : Array.Empty<int>();
            Send(data.Sender, new object[] { Protocol, id, requestedView, rules, rows, ReadSettings() });
            return;
        }

        if (data.Sender != host || id != request || requestedView != view || message.Length != 6
            || message[3] is not int[] receivedRules || message[4] is not int[] receivedRows || message[5] is not Hashtable values)
            return;

        request = 0;
        hostSettings = ValidateSettings(values);
        upgradeRules = ValidRules(receivedRules) ? receivedRules : null;
        lastHostSettings = hostSettings;
        lastUpgradeRules = upgradeRules;
        lastHostActor = host;
        rulesExpire = now + 4.5f;
        progress = view != 0 ? ReadProgress(room, receivedRows) : null;
        progressExpires = now + 2.5f;
    }

    // 只把当前关卡的入场确认发给指定后来者，旧版客机会忽略这条消息。
    internal static bool SendLateJoinIntro(Player player, int viewId) =>
        Send(player.ActorNumber, new object[] { Protocol, viewId });

    internal static bool SendLateJoinPoses(Player player, object[] poses) =>
        Send(player.ActorNumber, new object[] { DoorProtocol, poses });

    internal static bool SendLateJoinReady(int host, int viewId) =>
        Send(host, new object[] { Protocol, viewId, true });

    private Hashtable ReadSettings()
    {
        RegisterCarryRules();
        var values = new Hashtable();
        foreach (var (key, entry) in settings)
            values[key] = entry.SettingType.IsEnum ? entry.BoxedValue.ToString() : entry.BoxedValue;
        return values;
    }

    private Dictionary<string, object> ValidateSettings(Hashtable values)
    {
        RegisterCarryRules();
        var valid = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var (key, entry) in settings)
        {
            if (!values.TryGetValue(key, out var received) || received == null)
                continue;
            var type = entry.SettingType;
            if (type.IsEnum && received is string name && name.Length <= 64
                && Enum.TryParse(type, name, out var parsed))
                received = parsed;
            if (received.GetType() == type && (!type.IsEnum || Enum.IsDefined(type, received))
                && (received is not float real || float.IsFinite(real))
                && entry.Description.AcceptableValues?.IsValid(received) != false)
                valid.Add(key, received);
        }
        return valid;
    }

    // 背负总开关是本机偏好，只登记双方兼容的四项房间参数。
    private void RegisterCarryRules()
    {
        if (carryRulesRegistered || CarryFriendSettings.Read(out _) is not { } carry)
            return;
        foreach (var entry in carry.SharedRules)
            settings.Add(Key(entry.Definition), entry);
        carryRulesRegistered = true;
    }

    private static bool ValidRules(int[] values)
    {
        if (values.Length != TeamUpgrades.Attributes.Length + 1 || values[0] is not (0 or 1))
            return false;
        for (int i = 1; i < values.Length; i++)
            if (values[i] < 0 || values[i] > TeamUpgrades.Attributes[i - 1].Maximum)
                return false;
        return true;
    }

    private static Dictionary<int, (LoadingStatus.Stage Phase, int Seconds)>? ReadProgress(Room room, int[] values)
    {
        if (values.Length == 0 || values.Length % 3 != 0 || values.Length / 3 > room.PlayerCount)
            return null;
        var rows = new Dictionary<int, (LoadingStatus.Stage, int)>(values.Length / 3);
        for (int i = 0; i < values.Length; i += 3)
        {
            int actor = values[i];
            int phase = values[i + 1];
            int seconds = values[i + 2];
            bool validPhase = phase is >= 0 and <= (int)LoadingStatus.Stage.Ready or (int)LoadingStatus.Stage.Intro;
            if (room.GetPlayer(actor, false) == null || !validPhase || seconds < 0
                || !rows.TryAdd(actor, ((LoadingStatus.Stage)phase, seconds)))
                return null;
        }
        return rows;
    }

    // 换房或房主交接后清空设置缓存。换关后重新请求与关卡绑定的加载进度。
    private void TrackContext()
    {
        var current = RoomControls.CurrentRoom;
        int currentHost = current?.MasterClientId ?? 0;
        if (room != current || host != currentHost)
        {
            bool sameRoom = room != null && room == current;
            bool localMaster = PhotonNetwork.InRoom && PhotonNetwork.LocalPlayer is { } local
                && local.ActorNumber == currentHost;
            if (sameRoom && localMaster && host != currentHost && lastHostActor == host
                && lastHostSettings != null)
                AdoptHostState();

            if (!sameRoom)
            {
                lastHostSettings = null;
                lastUpgradeRules = null;
                lastHostActor = 0;
            }

            room = current;
            host = currentHost;
            upgradeRules = null;
            hostSettings = null;
            progress = null;
            nextReply.Clear();
            request = 0;
            nextRequest = 0;
        }

        var currentLevel = LoadingStatus.ActiveGenerator();
        int currentView = currentLevel && currentLevel.PhotonView ? Math.Max(0, currentLevel.PhotonView.ViewID) : 0;
        if (!ReferenceEquals(level, currentLevel) || view != currentView)
        {
            level = currentLevel;
            view = currentView;
            progress = null;
            request = 0;
            nextRequest = 0;
        }
    }

    // 旧房主离开后，新房主只接管会影响本局继续运行的关键配置；其余配置保留新房主自己的值。
    private void AdoptHostState()
    {
        if (lastHostSettings != null)
        {
            foreach (var (key, entry) in settings)
            {
                if (!MigrationSections.Contains(entry.Definition.Section)
                    || !lastHostSettings.TryGetValue(key, out var value) || value == null)
                    continue;
                try
                {
                    entry.BoxedValue = value;
                }
                catch (Exception)
                {
                    // 旧房主的配置值类型或范围与当前版本不兼容时跳过，保留本地值。
                }
            }
        }
        if (lastUpgradeRules != null)
            upgrades.AdoptHostRules(lastUpgradeRules);
        admins.AdoptRoles();
        lateJoining.OnHostTakeover();
    }

    private static bool Send(int actor, object[] message) => PhotonNetwork.RaiseEvent(EventCode, message,
        new RaiseEventOptions { TargetActors = new[] { actor } }, SendOptions.SendReliable);

    public void Dispose()
    {
        client.EventReceived -= Receive;
        if (Instance == this)
            Instance = null;
    }
}
