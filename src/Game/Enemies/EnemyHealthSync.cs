using System;
using System.Collections.Generic;
using ExitGames.Client.Photon;
using HarmonyLib;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;

namespace RoomTools.Game;

internal sealed class EnemyHealthSync : IDisposable
{
    private const byte EventCode = 173;
    private const string Protocol = "hongliyuu.roomtools.enemyHealth.1";
    private const float UpdateInterval = 0.5f;
    private const int MaximumEnemies = 256;
    private static readonly System.Reflection.FieldInfo? Spawned = AccessTools.Field(typeof(EnemyParent), "Spawned");
    private static readonly System.Reflection.FieldInfo? CurrentHealth = AccessTools.Field(typeof(EnemyHealth), "healthCurrent");

    private readonly LoadBalancingClient client = PhotonNetwork.NetworkingClient;
    private readonly Dictionary<int, (int Current, int Max)> health = new();
    private readonly Dictionary<int, float> nextReply = new();
    private Room? room;
    private LevelGenerator? level;
    private int host;
    private int request;
    private int sequence = Guid.NewGuid().GetHashCode();
    private float nextQuery;
    private float expires;
    private float nextSnapshot;
    private int[] snapshot = Array.Empty<int>();

    internal EnemyHealthSync() => client.EventReceived += Receive;

    internal static bool IsSpawned(EnemyParent enemy) => enemy && Spawned?.GetValue(enemy) is true;

    internal (int Current, int Max)? Read(EnemyHealth enemy)
    {
        if (GameManager.instance && SemiFunc.IsMasterClientOrSingleplayer())
            return ReadLocal(enemy);
        if (Time.unscaledTime < expires && health.TryGetValue(ViewId(enemy), out var values))
            return values;
        return null;
    }

    internal void Refresh(bool showHealth)
    {
        TrackLevel();
        float now = Time.unscaledTime;
        if (!showHealth || room == null || room == RoomControls.HostRoom || !level || host <= 0 || now < nextQuery)
            return;
        request = unchecked(++sequence);
        if (request == 0)
            request = ++sequence;
        Send(host, request, level.PhotonView.ViewID);
        nextQuery = now + 1.5f;
    }

    private void Receive(EventData data)
    {
        if (data.Code != EventCode || data.CustomData is not object[] { Length: 3 or 4 } message
            || message[0] is not string protocol || protocol != Protocol
            || message[1] is not int id || id == 0 || message[2] is not int view)
            return;
        TrackLevel();
        if (room == null || !level || level.PhotonView.ViewID != view
            || room.GetPlayer(data.Sender, false) is not { IsInactive: false, IsLocal: false })
            return;

        float now = Time.unscaledTime;
        if (room == RoomControls.HostRoom)
        {
            if (message.Length != 3 || nextReply.GetValueOrDefault(data.Sender) > now)
                return;
            nextReply[data.Sender] = now + UpdateInterval;
            if (now >= nextSnapshot)
            {
                snapshot = ReadSnapshot();
                nextSnapshot = now + UpdateInterval;
            }
            Send(data.Sender, id, view, snapshot);
            return;
        }

        if (data.Sender != host || id != request || message.Length != 4 || message[3] is not int[] values
            || values.Length % 3 != 0 || values.Length > MaximumEnemies * 3)
            return;
        health.Clear();
        for (int i = 0; i < values.Length; i += 3)
        {
            int viewId = values[i];
            int current = values[i + 1];
            int maximum = values[i + 2];
            if (viewId > 0 && maximum > 0 && current >= 0 && current <= maximum)
                health[viewId] = (current, maximum);
        }
        request = 0;
        expires = now + 2f;
        nextQuery = now + UpdateInterval;
    }

    private void TrackLevel()
    {
        var currentRoom = RoomControls.CurrentRoom;
        int currentHost = currentRoom?.MasterClientId ?? 0;
        var currentLevel = LevelGenerator.Instance;
        if (!currentLevel || !currentLevel.Generated || !currentLevel.PhotonView || currentLevel.PhotonView.ViewID <= 0)
            currentLevel = null;
        if (room == currentRoom && host == currentHost && ReferenceEquals(level, currentLevel))
            return;
        room = currentRoom;
        host = currentHost;
        level = currentLevel;
        request = 0;
        nextQuery = expires = nextSnapshot = 0;
        health.Clear();
        nextReply.Clear();
    }

    private static int[] ReadSnapshot()
    {
        if (!EnemyDirector.instance)
            return Array.Empty<int>();
        var values = new List<int>();
        foreach (var parent in EnemyDirector.instance.enemiesSpawned)
        {
            if (!IsSpawned(parent) || parent.GetComponentInChildren<Enemy>() is not { } enemy || !enemy
                || !enemy.TryGetComponent<EnemyHealth>(out var health)
                || ReadLocal(health) is not { } valuesForEnemy)
                continue;
            int id = ViewId(health);
            if (id <= 0)
                continue;
            values.Add(id);
            values.Add(valuesForEnemy.Current);
            values.Add(valuesForEnemy.Max);
            if (values.Count == MaximumEnemies * 3)
                break;
        }
        return values.ToArray();
    }

    private static (int Current, int Max)? ReadLocal(EnemyHealth enemy) =>
        enemy && enemy.health > 0 && CurrentHealth?.GetValue(enemy) is int value
            ? (Mathf.Clamp(value, 0, enemy.health), enemy.health) : null;

    private static int ViewId(EnemyHealth enemy) =>
        enemy && enemy.TryGetComponent<PhotonView>(out var view) ? view.ViewID : 0;

    private static void Send(int actor, int id, int view, int[]? values = null) =>
        PhotonNetwork.RaiseEvent(EventCode,
            values == null ? new object[] { Protocol, id, view } : new object[] { Protocol, id, view, values },
            new RaiseEventOptions { TargetActors = new[] { actor } }, SendOptions.SendUnreliable);

    public void Dispose() => client.EventReceived -= Receive;
}
