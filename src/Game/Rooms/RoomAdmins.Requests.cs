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

internal sealed partial class RoomAdmins
{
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
}