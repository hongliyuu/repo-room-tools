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

internal sealed partial class RoomAdmins
{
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
            if (kind == Roles && message.Length == 3 && message[2] is int[] actors
                && ValidRoles(room, actors) && !roles.SequenceEqual(actors))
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
            if (!IsGrantedPlayer(sender) || nextBanListRequest.GetValueOrDefault(data.Sender) > now)
                return;
            nextBanListRequest[data.Sender] = now + 0.5f;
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
        if (kind == WorldBatchRequest && message.Length == 5 && message[2] is int batchRequest)
        {
            if (message[3] is not int[] batchViews || message[4] is not int batchAction
                || batchAction < 0 || batchAction > (int)WorldAction.EnemyFreezeOff
                || batchViews.Length is 0 or > MaximumWorldBatchTargets)
            {
                SendTo(data.Sender, Reply, batchRequest, false);
                return;
            }
            if (nextRequest.GetValueOrDefault(data.Sender) > now)
            {
                SendTo(data.Sender, Reply, batchRequest, false);
                return;
            }
            nextRequest[data.Sender] = now + 0.3f;
            if (!ValidWorldBatch(batchViews))
            {
                SendTo(data.Sender, Reply, batchRequest, false);
                return;
            }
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

    private static bool ValidWorldBatch(int[] viewIds) => viewIds.Length is > 0 and <= MaximumWorldBatchTargets
        && viewIds.All(viewId => viewId > 0) && viewIds.Distinct().Count() == viewIds.Length;

    private static bool ValidRoles(Room room, int[] actors)
    {
        if (actors.Length > room.Players.Count)
            return false;
        var unique = new HashSet<int>();
        foreach (int actor in actors)
            if (actor <= 0 || !room.Players.ContainsKey(actor) || !unique.Add(actor))
                return false;
        return true;
    }
}
