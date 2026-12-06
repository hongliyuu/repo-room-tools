using System;
using System.Collections.Generic;
using BepInEx.Logging;
using Photon.Realtime;
using RoomTools.Game;
using UnityEngine;

namespace RoomTools.Features.Players;

internal sealed class PlayerActions
{
    private readonly ReviveRules reviveRules;
    private readonly RoomActivity activity;
    private readonly ManualLogSource logger;
    private readonly Func<Room?> observedRoom;
    private readonly Action invalidateRoster;
    private readonly List<PlayerSummary> roster = new();

    internal PlayerActions(ReviveRules reviveRules, RoomActivity activity, ManualLogSource logger,
        Func<Room?> observedRoom, Action invalidateRoster)
    {
        this.reviveRules = reviveRules;
        this.activity = activity;
        this.logger = logger;
        this.observedRoom = observedRoom;
        this.invalidateRoster = invalidateRoster;
    }

    internal void Reset()
    {
        reviveRules.Reset();
        roster.Clear();
    }

    // 推进当前房间的自动复活。团灭处理也会调用这里，返回值决定是否暂留本关。
    internal bool PollAutomaticRevival()
    {
        if (!reviveRules.Automatic || !RoundControls.CanReviveInLevel || RoomControls.CurrentRoom != observedRoom())
        {
            reviveRules.Reset();
            return false;
        }

        PlayerRoster.ReadInto(roster);
        return reviveRules.Tick(roster, Time.unscaledTime, player => RevivePlayer(player, automatic: true));
    }

    // 手动复活、自动复活和管理员请求共用同一入口，并记录触发方式和结果。
    internal ReviveResult RevivePlayer(PlayerSummary player, bool automatic = false, string? operatorName = null)
    {
        if (RoomControls.CurrentRoom != observedRoom())
            return ReviveResult.PlayerUnavailable;

        invalidateRoster();
        try
        {
            var result = PlayerRoster.TryRevive(player, reviveRules.HealthPercent, reviveRules.Location);
            logger.LogInfo($"Revive actor={player.ActorNumber}, avatar={player.AvatarId}, automatic={automatic}, location={reviveRules.Location}, healthPercent={reviveRules.HealthPercent}, result={result}.");
            activity.Add(automatic ? "activityAutoRevive" : "activityRevive", player.Name, player.AccountId,
                result.ToString(), operatorName: operatorName);
            return result;
        }
        catch (System.Exception error)
        {
            logger.LogError($"Revive actor={player.ActorNumber}, avatar={player.AvatarId} failed: {error}");
            activity.Add(automatic ? "activityAutoRevive" : "activityRevive", player.Name, player.AccountId,
                "activityFailed", operatorName: operatorName);
            return ReviveResult.Unconfirmed;
        }
    }

    internal bool Heal(PlayerSummary player, string? operatorName = null) =>
        ApplyPlayerAction(player, "activityHeal", PlayerRoster.TryHeal, operatorName);

    internal bool Kill(PlayerSummary player, string? operatorName = null) =>
        ApplyPlayerAction(player, "activityKill", PlayerRoster.TryKillPlayer, operatorName);

    internal bool Knockdown(PlayerSummary player, string? operatorName = null) =>
        ApplyPlayerAction(player, "activityKnockdown", PlayerRoster.TryKnockdown, operatorName);

    internal bool StandUp(PlayerSummary player, string? operatorName = null) =>
        ApplyPlayerAction(player, "activityStandUp", PlayerRoster.TryStandUp, operatorName);

    internal bool Kick(PlayerSummary player, string? operatorName = null) =>
        ApplyPlayerAction(player, "activityKick", PlayerRoster.TryKick, operatorName);

    private bool ApplyPlayerAction(PlayerSummary player, string caption, Func<PlayerSummary, bool> apply,
        string? operatorName = null)
    {
        if (RoomControls.CurrentRoom != observedRoom())
            return false;

        invalidateRoster();
        try
        {
            bool dispatched = apply(player);
            logger.LogInfo($"Player action={caption}, actor={player.ActorNumber}, dispatched={dispatched}.");
            activity.Add(caption, player.Name, player.AccountId,
                dispatched ? "activitySent" : "activityFailed", operatorName: operatorName);
            return dispatched;
        }
        catch (System.Exception error)
        {
            logger.LogError($"Player action={caption}, actor={player.ActorNumber} failed: {error}");
            activity.Add(caption, player.Name, player.AccountId, "activityFailed",
                operatorName: operatorName);
            return false;
        }
    }

    internal string MovePlayer(PlayerSummary player, PlayerRoster.Move action) => MovePlayer(player, action, null);

    // 全队回卡车共享一份落点分配状态，避免多人使用同一个位置。
    internal (int Sent, int Eligible) ReturnTeamToTruck()
    {
        var truck = TruckSafetySpawnPoint.instance;
        // 商店里也有卡车落点；原来只允许正式关卡，导致商店页按钮不可用。
        if (!truck || RoomControls.CurrentRoom != observedRoom() || !RoundControls.CanEdit
            || !(PlayerRoster.IsActiveRound() || SemiFunc.RunIsShop()))
            return (0, 0);

        PlayerRoster.ReadInto(roster);
        var eligible = roster.FindAll(PlayerRoster.CanReturnToTruck);
        if (eligible.Count == 0)
            return (0, 0);

        var landing = new PlayerRoster.TeamTruckLanding(truck.transform.position);
        int sent = 0;
        foreach (var player in eligible)
            if (MovePlayer(player, PlayerRoster.Move.ToTruck, landing) == "playerMoveSent")
                sent++;
        return (sent, eligible.Count);
    }

    private string MovePlayer(PlayerSummary player, PlayerRoster.Move action, PlayerRoster.TeamTruckLanding? teamLanding)
    {
        if (RoomControls.CurrentRoom != observedRoom())
            return "playerActionUnavailable";
        string result;
        try
        {
            result = PlayerRoster.MovePlayer(player, action, teamLanding);
        }
        catch (System.Exception error)
        {
            logger.LogError($"Player move={action}, actor={player.ActorNumber} failed: {error}");
            result = "playerActionUnavailable";
        }
        string caption = action switch
        {
            PlayerRoster.Move.ToPlayer => "playerMoveTo",
            PlayerRoster.Move.BringPlayer => "playerMoveHere",
            _ => "playerMoveTruck",
        };
        activity.Add(caption, player.Name, player.AccountId, result);
        invalidateRoster();
        return result;
    }

    internal bool ApplyAdminAction(Player sender, int actor, RoomAdmins.Action action)
    {
        PlayerRoster.ReadInto(roster);
        int index = roster.FindIndex(player => player.ActorNumber == actor);
        if (index < 0)
            return false;
        var target = roster[index];
        string operatorName = string.IsNullOrWhiteSpace(sender.NickName) ? $"#{sender.ActorNumber}" : sender.NickName;
        return action switch
        {
            RoomAdmins.Action.Heal => Heal(target, operatorName),
            RoomAdmins.Action.Revive => RevivePlayer(target, automatic: false, operatorName) == ReviveResult.Revived,
            RoomAdmins.Action.Kick => Kick(target, operatorName),
            RoomAdmins.Action.Kill => Kill(target, operatorName),
            RoomAdmins.Action.Knockdown => Knockdown(target, operatorName),
            RoomAdmins.Action.StandUp => StandUp(target, operatorName),
            RoomAdmins.Action.MoveToPlayer => MovePlayer(target, PlayerRoster.Move.ToPlayer) == "playerMoveSent",
            RoomAdmins.Action.BringPlayer => MovePlayer(target, PlayerRoster.Move.BringPlayer) == "playerMoveSent",
            RoomAdmins.Action.MoveToTruck => MovePlayer(target, PlayerRoster.Move.ToTruck) == "playerMoveSent",
            RoomAdmins.Action.BanRoom => Ban(target, permanent: false),
            RoomAdmins.Action.BanPermanent => Ban(target, permanent: true),
            RoomAdmins.Action.TeamHeal => TeamHeal(),
            RoomAdmins.Action.TeamRevive => TeamRevive(),
            RoomAdmins.Action.TeamToTruck => ReturnTeamToTruck().Sent > 0,
            _ => false
        };
    }

    private bool Ban(PlayerSummary target, bool permanent)
    {
        string result = PlayerBans.Instance?.Ban(target, permanent) ?? "playerActionUnavailable";
        return result is "banApplied" or "banWaitingForKick";
    }

    private bool TeamHeal()
    {
        PlayerRoster.ReadInto(roster);
        bool healed = false;
        foreach (var player in roster)
            if (player.NeedsHealing)
                healed |= Heal(player);
        return healed;
    }

    private bool TeamRevive()
    {
        PlayerRoster.ReadInto(roster);
        bool revived = false;
        foreach (var player in roster)
            if (player.CanRevive)
                revived |= RevivePlayer(player, automatic: false) == ReviveResult.Revived;
        return revived;
    }

    internal (bool Changed, int Items, int Skipped)? CopyPlayerOutfit(PlayerSummary player)
    {
        if (RoomControls.CurrentRoom != observedRoom())
            return null;

        try
        {
            var result = PlayerOutfit.TryCopy(player);
            logger.LogInfo(result is { } outfit
                ? $"Copy outfit actor={player.ActorNumber}, changed={outfit.Changed}, equipped={outfit.Items}, skipped={outfit.Skipped}."
                : $"Copy outfit actor={player.ActorNumber}: could not confirm local outfit.");
            return result;
        }
        catch (System.Exception error)
        {
            logger.LogError($"Copy outfit actor={player.ActorNumber} failed: {error}");
            return null;
        }
    }
}
