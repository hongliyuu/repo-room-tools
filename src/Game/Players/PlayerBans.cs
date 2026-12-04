using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using Photon.Realtime;
using RoomTools.Features.Players;
using UnityEngine;

namespace RoomTools.Game;

internal sealed class PlayerBans
{
    private const string SessionKey = "hongliyuu.roomtools.bans.session";
    private readonly ConfigEntry<string> savedBans;
    private readonly ManualLogSource logger;
    private readonly RoomActivity activity;
    private readonly Dictionary<string, string> permanent = new(StringComparer.Ordinal);
    private readonly Dictionary<Player, float> nextKick = new();
    private Dictionary<string, string> session = new(StringComparer.Ordinal);
    private Room? room;

    internal static PlayerBans? Instance { get; set; }
    internal int Revision { get; private set; }

    internal PlayerBans(ConfigFile config, ManualLogSource logger, RoomActivity activity)
    {
        this.logger = logger;
        this.activity = activity;
        savedBans = config.Bind("Moderation", "PermanentBans", string.Empty, "Local permanent player bans.");
        foreach (string line in savedBans.Value.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = line.Split(':');
            if (fields.Length != 2)
                continue;
            try
            {
                string account = Decode(fields[0]);
                if (!string.IsNullOrWhiteSpace(account))
                    permanent[account] = Decode(fields[1]);
            }
            catch (FormatException)
            {
                logger.LogWarning("Could not read a permanent ban entry.");
            }
        }
        RefreshRoom();
    }

    internal static void Install(Harmony harmony)
    {
        harmony.Patch(AccessTools.Method(typeof(NetworkManager), nameof(NetworkManager.OnPlayerEnteredRoom)),
            postfix: new HarmonyMethod(typeof(PlayerBans), nameof(PlayerEntered)));
        harmony.Patch(AccessTools.Method(typeof(NetworkManager), nameof(NetworkManager.OnPlayerLeftRoom)),
            postfix: new HarmonyMethod(typeof(PlayerBans), nameof(PlayerLeft)));
    }

    internal static string? Account(Player player)
    {
        if (!GameManager.instance || GameManager.instance.localTest)
            return null;
        if (!string.IsNullOrWhiteSpace(player.UserId))
            return player.UserId;

        // Photon 这一局没有填 UserId 时，退回玩家头像上的 SteamID；
        // 封禁、永久封禁和管理员授权都依赖同一个稳定身份。
        var avatar = SemiFunc.PlayerGetAll().FirstOrDefault(candidate =>
            candidate && candidate.photonView && candidate.photonView.Owner?.ActorNumber == player.ActorNumber);
        string? steamId = avatar ? SemiFunc.PlayerGetSteamID(avatar) : null;
        return string.IsNullOrWhiteSpace(steamId) ? null : steamId;
    }

    internal bool IsBanned(Player player)
    {
        RefreshRoom();
        return room != null && room == RoomControls.HostRoom && !player.IsLocal && Account(player) is { } account
            && (session.ContainsKey(account) || permanent.ContainsKey(account));
    }

    internal IEnumerable<(string Account, string Name, bool Permanent)> ReadBans()
    {
        RefreshRoom();
        if (RoomAdmins.CanAdminRequest && hasRemote)
            return remoteSession.Select(entry => (entry.Key, entry.Value, false))
                .Concat(remotePermanent.Select(entry => (entry.Key, entry.Value, true)));
        return session.Select(entry => (entry.Key, entry.Value, false))
            .Concat(permanent.Select(entry => (entry.Key, entry.Value, true)));
    }

    private bool hasRemote;
    private readonly Dictionary<string, string> remoteSession = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> remotePermanent = new(StringComparer.Ordinal);

    internal void AdoptRemoteBans(string[] accounts, string[] names, bool[] permanent)
    {
        if (accounts.Length != names.Length || accounts.Length != permanent.Length)
            return;
        remoteSession.Clear();
        remotePermanent.Clear();
        for (int i = 0; i < accounts.Length; i++)
        {
            if (string.IsNullOrEmpty(accounts[i]))
                continue;
            (permanent[i] ? remotePermanent : remoteSession)[accounts[i]] = names[i] ?? string.Empty;
        }
        hasRemote = true;
        Revision++;
    }

    internal bool CanBan(PlayerSummary selected) => ResolveTarget(selected) != null;

    internal bool CanUnban(bool isPermanent) =>
        RoomControls.HostRoom != null || (isPermanent && RoomControls.CurrentRoom == null)
        || (RoomAdmins.CanAdminRequest && hasRemote);

    internal string Ban(PlayerSummary selected, bool isPermanent)
    {
        RefreshRoom();
        if (ResolveTarget(selected) is not { } player || Account(player) is not { } account)
            return "playerActionUnavailable";

        var bans = isPermanent ? permanent : session;
        if (!bans.ContainsKey(account))
        {
            bans.Add(account, player.NickName ?? string.Empty);
            if (isPermanent && !SavePermanent())
            {
                bans.Remove(account);
                activity.Add("activityBanPermanent", player.NickName, account, "activityFailed");
                return "banSaveFailed";
            }
            Revision++;
            activity.Add(isPermanent ? "activityBanPermanent" : "activityBanRoom", player.NickName, account, "activitySuccess");
        }
        return RequestKick(player) ? "banApplied" : "banWaitingForKick";
    }

    internal string Unban(string account, bool isPermanent)
    {
        RefreshRoom();
        var bans = isPermanent ? permanent : session;
        if (!CanUnban(isPermanent) || !bans.TryGetValue(account, out var name))
            return "playerActionUnavailable";

        bans.Remove(account);
        string action = isPermanent ? "activityUnbanPermanent" : "activityUnbanRoom";
        if (isPermanent && !SavePermanent())
        {
            bans.Add(account, name);
            activity.Add(action, name, account, "activityFailed");
            return "banSaveFailed";
        }
        Revision++;
        bool remaining = permanent.ContainsKey(account) || session.ContainsKey(account);
        activity.Add(action, name, account, remaining ? "banOtherScopeRemains" : "activitySuccess");
        return remaining ? "banOtherScopeRemains" : "banRemoved";
    }

    internal void Refresh()
    {
        RefreshRoom();
        if (room == null || room != RoomControls.HostRoom)
            return;
        foreach (var player in room.Players.Values)
            if (!player.IsInactive && IsBanned(player)
                && (!nextKick.TryGetValue(player, out float retry) || Time.unscaledTime >= retry))
                RequestKick(player);
    }

    private void RefreshRoom()
    {
        var current = RoomControls.CurrentRoom;
        if (current == room)
            return;
        room = current;
        nextKick.Clear();
        // Keep the room's bans when Script Engine reloads RoomTools in place.
        session = current != null && AppDomain.CurrentDomain.GetData(SessionKey)
            is ValueTuple<Room, Dictionary<string, string>> state && state.Item1 == current
            ? state.Item2 : new Dictionary<string, string>(StringComparer.Ordinal);
        AppDomain.CurrentDomain.SetData(SessionKey, current == null ? null : (current, session));
        Revision++;
    }

    private static Player? ResolveTarget(PlayerSummary selected) =>
        PlayerRoster.CanKick(selected) && RoomControls.HostRoom?.GetPlayer(selected.ActorNumber, false) is { } player
        && Account(player) is { } account && account == selected.AccountId ? player : null;

    private bool RequestKick(Player player)
    {
        bool first = !nextKick.ContainsKey(player);
        nextKick[player] = Time.unscaledTime + 2f;
        try
        {
            if (!NetworkManager.instance)
                return false;
            NetworkManager.instance.KickPlayer(player);
            if (first)
                activity.Add("activityBanKick", player.NickName, Account(player), "activitySent");
            return true;
        }
        catch (Exception error)
        {
            logger.LogWarning($"Could not dispatch a ban kick: {error}");
            if (first)
                activity.Add("activityBanKick", player.NickName, Account(player), "activityFailed");
            return false;
        }
    }

    private bool SavePermanent()
    {
        string previous = savedBans.Value;
        try
        {
            savedBans.Value = string.Join(";", permanent.Select(entry => Encode(entry.Key) + ":" + Encode(entry.Value)));
            return true;
        }
        catch (Exception error)
        {
            try
            {
                savedBans.Value = previous;
            }
            catch (Exception restoreError)
            {
                logger.LogWarning($"Could not restore the permanent ban configuration: {restoreError}");
            }
            logger.LogWarning($"Could not save permanent bans: {error}");
            return false;
        }
    }

    private static string Encode(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
    private static string Decode(string value) => Encoding.UTF8.GetString(Convert.FromBase64String(value));

    private static void PlayerEntered(Player __0)
    {
        if (Instance is not { } bans || RoomControls.HostRoom == null)
            return;
        bans.activity.Add("activityJoin", __0.NickName, Account(__0));
        if (bans.IsBanned(__0))
            bans.RequestKick(__0);
    }

    private static void PlayerLeft(Player __0)
    {
        if (!__0.IsInactive)
            PlayerMute.Forget(__0);
        if (Instance is not { } bans)
            return;
        bans.nextKick.Remove(__0);
        if (RoomControls.HostRoom != null)
            bans.activity.Add("activityLeave", __0.NickName, Account(__0));
    }
}
