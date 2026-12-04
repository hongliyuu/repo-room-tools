using System.Collections.Generic;
using BepInEx.Configuration;
using ExitGames.Client.Photon;
using Photon.Pun;
using Photon.Realtime;
using RoomTools.Features.Players;
using UnityEngine;

namespace RoomTools.Game;

internal sealed class PlayerAbilitySync
{
    private const byte EventCode = 177;
    private const string Protocol = "hongliyuu.roomtools.playerAbilities.2";
    private const float ValidFor = 6f;
    private readonly ConfigEntry<bool> stamina;
    private readonly ConfigEntry<bool> invincible;
    private readonly ConfigEntry<bool> noStagger;
    private readonly Dictionary<int, Peer> peers = new();
    private LoadBalancingClient? client;
    private Room? room;
    private int host;
    private float nextPoll;
    private float expires;
    private (bool? Stamina, bool? Invincible) assigned;

    internal PlayerAbilitySync(ConfigEntry<bool> stamina, ConfigEntry<bool> invincible, ConfigEntry<bool> noStagger)
    {
        this.stamina = stamina;
        this.invincible = invincible;
        this.noStagger = noStagger;
    }

    private bool HasAssignment => room != null && room == RoomControls.CurrentRoom
        && room != RoomControls.HostRoom && host == room.MasterClientId && Time.unscaledTime < expires;
    internal bool? Stamina => HasAssignment ? assigned.Stamina : null;
    internal bool? Invincible => HasAssignment ? assigned.Invincible : null;

    internal void Install()
    {
        client = PhotonNetwork.NetworkingClient;
        client.EventReceived += Receive;
    }

    internal void Dispose()
    {
        if (client != null)
            client.EventReceived -= Receive;
        peers.Clear();
        room = null;
        client = null;
    }

    // 客机定期登记支持情况和本机偏好。房主失联后，客机恢复本机偏好。
    internal void Refresh(float now)
    {
        TrackRoom();
        if (room == null || client == null || now < nextPoll)
            return;
        nextPoll = now + 1.5f;
        if (room != RoomControls.HostRoom && host > 0)
            Send(host, new object[] { Protocol, stamina.Value, invincible.Value, noStagger.Value });
    }

    internal (bool Stamina, bool Invincible)? Read(PlayerSummary selected) =>
        FindPeer(selected) is { } peer ? (peer.Stamina ?? peer.LocalStamina, peer.Invincible ?? peer.LocalInvincible) : null;

    // 宿主用客人上报的无僵直偏好判断其是否应免疫控制；只在本房间有效。
    internal bool NoStaggerFor(PlayerAvatar avatar)
    {
        if (!avatar || !avatar.photonView || avatar.photonView.Owner == null
            || room == null || room != RoomControls.CurrentRoom || host != room.MasterClientId)
            return false;
        if (!peers.TryGetValue(avatar.photonView.Owner.ActorNumber, out var peer)
            || Time.unscaledTime >= peer.Expires)
            return false;
        return peer.LocalNoStagger;
    }

    internal bool HasPeer(int actor) =>
        actor > 0 && peers.TryGetValue(actor, out var peer) && Time.unscaledTime < peer.Expires
        && peer.Player is { IsInactive: false };

    // 覆盖值仅属于当前房间中的这名玩家。发送失败时保留原状态。
    internal bool Set(PlayerSummary selected, bool isStamina, bool enabled)
    {
        if (FindPeer(selected) is not { } peer)
            return false;
        bool? newStamina = isStamina ? enabled : peer.Stamina;
        bool? newInvincible = isStamina ? peer.Invincible : enabled;
        if (!SendAssignment(selected.ActorNumber, newStamina, newInvincible))
            return false;
        peer.Stamina = newStamina;
        peer.Invincible = newInvincible;
        return true;
    }

    private Peer? FindPeer(PlayerSummary selected)
    {
        var current = RoomControls.HostRoom;
        if (current == null || current != room || current.MasterClientId != host
            || !peers.TryGetValue(selected.ActorNumber, out var peer) || Time.unscaledTime >= peer.Expires
            || peer.Player.IsInactive || !ReferenceEquals(current.GetPlayer(selected.ActorNumber, false), peer.Player)
            || (selected.AccountId != null && selected.AccountId != PlayerBans.Account(peer.Player)))
            return null;
        return peer;
    }

    // 只接收当前房主发给自己的覆盖值。房主从消息来源记录客机身份。
    private void Receive(EventData data)
    {
        if (data.Code != EventCode || data.CustomData is not object[] message || message.Length != 4
            || message[0] is not string protocol || protocol != Protocol)
            return;
        TrackRoom();
        if (room?.GetPlayer(data.Sender, false) is not { IsLocal: false, IsInactive: false } sender)
            return;
        float now = Time.unscaledTime;
        if (room == RoomControls.HostRoom)
        {
            if (message[1] is not bool localStamina || message[2] is not bool localInvincible
                || message[3] is not bool localNoStagger)
                return;
            if (!peers.TryGetValue(data.Sender, out var peer) || !ReferenceEquals(peer.Player, sender))
                peers[data.Sender] = peer = new Peer(sender);
            else if (now < peer.NextReply)
                return;
            peer.LocalStamina = localStamina;
            peer.LocalInvincible = localInvincible;
            peer.LocalNoStagger = localNoStagger;
            peer.NextReply = now + 0.5f;
            peer.Expires = now + ValidFor;
            SendAssignment(data.Sender, peer.Stamina, peer.Invincible);
        }
        else if (data.Sender == host && message[1] is byte staminaValue && staminaValue <= 2
            && message[2] is byte invincibleValue && invincibleValue <= 2
            && message[3] is byte noStaggerValue && noStaggerValue <= 2)
        {
            assigned = (Decode(staminaValue), Decode(invincibleValue));
            expires = now + ValidFor;
        }
    }

    private void TrackRoom()
    {
        var current = RoomControls.CurrentRoom;
        int currentHost = current?.MasterClientId ?? 0;
        if (current == room && currentHost == host)
            return;
        room = current;
        host = currentHost;
        peers.Clear();
        expires = 0;
        nextPoll = 0;
    }

    private static bool SendAssignment(int actor, bool? stamina, bool? invincible) =>
        Send(actor, new object[] { Protocol, Encode(stamina), Encode(invincible), (byte)0 });

    private static byte Encode(bool? value) => value switch { true => 2, false => 1, null => 0 };
    private static bool? Decode(byte value) => value == 0 ? null : value == 2;

    private static bool Send(int actor, object[] message) => PhotonNetwork.RaiseEvent(EventCode, message,
        new RaiseEventOptions { TargetActors = new[] { actor } }, SendOptions.SendReliable);

    private sealed class Peer
    {
        internal readonly Player Player;
        internal bool LocalStamina;
        internal bool LocalInvincible;
        internal bool LocalNoStagger;
        internal bool? Stamina;
        internal bool? Invincible;
        internal float Expires;
        internal float NextReply;

        internal Peer(Player player) => Player = player;
    }
}
