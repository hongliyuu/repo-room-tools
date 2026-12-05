using System;
using System.Collections.Generic;
using System.Linq;
using Photon.Pun;
using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI.Controls;
using RoomTools.UI.Controls.Fields;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Buttons;
using static RoomTools.UI.Controls.Fields.SliderFields;
using static RoomTools.UI.Controls.Fields.ToggleFields;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Players;

internal sealed partial class PlayersPage : VisualElement
{
    private void RefreshActions()
    {
        RefreshTeamActions();
        bool canManage = GameManager.instance && SemiFunc.IsMasterClientOrSingleplayer();
        bool canRescue = RoundControls.CanEdit;
        bool canKick = selection is { } player && (PlayerRoster.CanKick(player) || admins.CanAct(player, RoomAdmins.Action.Kick));
        bool canCopy = selection is { } source && PlayerOutfit.CanSelect(source);
        selectedName.text = selection is { } selected ? DisplayName(selected) : text["playerActions"];
        selectedName.tooltip = selectedName.text;
        selectedStatus.text = selection is { } target
            ? $"{Status(target)}  ·  {text.Format("playerHealthReadout", HealthText(target))}  ·  {text.Format("playerPingReadout", PingText(target))}"
            : text["selectPlayer"];
        RefreshScope(canManage);
        rescue.text = selection?.Life == PlayerLife.Dead ? text["revive"] : text["healPlayer"];
        SetControlEnabled(rescue, selection is { } rescueTarget
            && (rescueTarget.NeedsHealing && canRescue || rescueTarget.CanRevive)
            && (canManage || admins.CanAct(rescueTarget, RescueAction(rescueTarget))));
        foreach (var (action, button) in moveButtons)
            SetControlEnabled(button, selection is { } targetPlayer
                && ((canManage && PlayerRoster.CanMove(targetPlayer, action))
                    || admins.CanAct(targetPlayer, AdminMove(action))));
        SetControlEnabled(kill, selection is { } killTarget
            && ((canManage && PlayerRoster.CanKillPlayer(killTarget)) || admins.CanAct(killTarget, RoomAdmins.Action.Kill)));
        bool down = selection is { } downTarget && PlayerRoster.IsDown(downTarget);
        knockdown.text = text[down ? "playerStandUp" : "playerKnockdown"];
        var knockdownAction = down ? RoomAdmins.Action.StandUp : RoomAdmins.Action.Knockdown;
        SetControlEnabled(knockdown, selection is { } controlTarget
            && ((canManage && (down ? PlayerRoster.CanStandUp(controlTarget) : PlayerRoster.CanKnockdown(controlTarget)))
                || admins.CanAct(controlTarget, knockdownAction)));
        SetControlEnabled(kick, canKick);
        SetControlEnabled(transfer, canManage && selection is { } transferTarget
            && PlayerRoster.CanTransferHost(transferTarget));
        transfer.tooltip = selection is { } transferHint
            && PlayerAbilities.RoomToolsInstalled(transferHint) != true
            ? text["roomTransferHostNeedsMod"] : text["roomTransferHostHint"];
        bool canBan = selection is { } banTarget && (bans.CanBan(banTarget)
            || admins.CanAct(banTarget, RoomAdmins.Action.BanRoom));
        SetControlEnabled(banRoom, canBan);
        SetControlEnabled(banPermanent, canBan);
        banRoom.tooltip = banPermanent.tooltip = canManage && canKick && !canBan ? text["banIdentityUnavailable"] : string.Empty;
        admin.text = selection is { } candidate && canManage && admins.HasGrant(candidate) ? text["adminRevoke"] : text["adminGrant"];
        SetControlEnabled(admin, selection is { } grant && admins.CanGrant(grant));
        admin.tooltip = selection is { } grantHint && PlayerAbilities.RoomToolsInstalled(grantHint) != true
            ? text["adminNeedsMod"] : text["adminScope"];
        SetControlEnabled(copyOutfit, canCopy);
        SetControlEnabled(mute, selection is { } speaker && PlayerMute.CanToggle(speaker));
        mute.text = selection is { } muted && PlayerMute.IsMuted(muted) ? text["playerUnmute"] : text["playerMute"];
        int? gain = selection is { } voicePlayer ? PlayerMute.ReadVolume(voicePlayer) : null;
        volume.SetValueWithoutNotify(gain ?? PlayerMute.DefaultVolume);
        volumeValue.text = gain is int percent ? $"{percent}%" : "—";
        SetControlEnabled(volume, gain.HasValue);
        if (!canKick)
            ConfirmationOverlay.Dismiss(kick);
        if (!canBan)
        {
            ConfirmationOverlay.Dismiss(banRoom);
            ConfirmationOverlay.Dismiss(banPermanent);
        }
    }

    // 详情标题下统一显示当前操作范围和权限来源，不改变按钮的实际判定。
    private void RefreshScope(bool canManage)
    {
        if (selection is not { } target)
        {
            scopeBadge.SetState(text["playerScopeNone"], SidebarBackground, Muted);
            actionHint.SetMessage(text["selectPlayer"]);
            return;
        }

        bool local = PlayerAbilities.IsLocal(target);
        bool adminRequest = !local && admins.CanRequest;
        string scope = local ? "playerScopeLocal" : adminRequest ? "playerScopeAdmin" :
            canManage ? "playerScopeHost" : "playerScopeHostOnly";
        string hint = local ? "playerScopeLocalHint" : adminRequest ? "playerScopeAdminHint" :
            canManage ? "playerScopeHostHint" : "playerScopeHostOnlyHint";
        var colors = local || canManage
            ? (Background: PositiveBackground, Foreground: Positive)
            : adminRequest ? (Background: AccentBackground, Foreground: Accent)
            : (Background: WarningBackground, Foreground: Warning);
        scopeBadge.SetState(text[scope], colors.Background, colors.Foreground);
        actionHint.SetMessage(text[hint]);
    }

    // 顶部队伍操作始终可见，按钮状态按当前名单和房主/管理员权限实时回填。
    private void RefreshTeamActions()
    {
        bool host = GameManager.instance && SemiFunc.IsMasterClientOrSingleplayer();
        bool canAct = host || admins.CanRequest;
        bool canHeal = canAct && (PlayerRoster.IsActiveRound() || SemiFunc.RunIsShop())
            && roster.Any(player => player.NeedsHealing);
        bool canRevive = canAct && RoundControls.CanReviveInLevel
            && roster.Any(player => player.CanRevive);
        bool canReturn = canAct && roster.Any(PlayerRoster.CanReturnToTruck);
        SetControlEnabled(healTeam, canHeal);
        SetControlEnabled(reviveTeam, canRevive);
        SetControlEnabled(returnToTruck, canReturn);
        if (!canReturn)
            ConfirmationOverlay.Dismiss(returnToTruck);
    }

    private void AskReturnToTruck()
    {
        ConfirmationOverlay.Show(returnToTruck, text["teamReturnTruckConfirm"], () =>
        {
            if (admins.CanRequest)
            {
                SendTeam(RoomAdmins.Action.TeamToTruck);
                return;
            }
            var (sent, eligible) = playerActions.ReturnTeamToTruck();
            notify(eligible == 0 ? text["playerActionUnavailable"]
                : text.Format("teamReturnTruckResult", sent, eligible), sent == eligible && eligible > 0);
            RefreshActions();
        });
    }

    private void RescueTeam(bool reviveDead)
    {
        ConfirmationOverlay.Dismiss(returnToTruck);
        if (admins.CanRequest)
        {
            SendTeam(reviveDead ? RoomAdmins.Action.TeamRevive : RoomAdmins.Action.TeamHeal);
            return;
        }

        int attempted = 0;
        int accepted = 0;
        foreach (var player in roster)
        {
            if (reviveDead ? !player.CanRevive : !player.NeedsHealing)
                continue;
            attempted++;
            if (reviveDead ? playerActions.RevivePlayer(player) == ReviveResult.Revived : playerActions.Heal(player))
                accepted++;
        }
        notify(text.Format(reviveDead ? "teamReviveResult" : "teamHealResult", accepted, attempted), accepted > 0);
        RefreshActions();
    }

    private void SendTeam(RoomAdmins.Action action)
    {
        var self = roster.FirstOrDefault(player => player.ActorNumber == PhotonNetwork.LocalPlayer.ActorNumber);
        if (self.ActorNumber == 0)
        {
            notify(text["playerActionUnavailable"], false);
            return;
        }
        notify(text[admins.Send(self, action)], true);
        RefreshActions();
    }

    private void AskKill()
    {
        if (selection is not { } player)
            return;
        bool host = GameManager.instance && SemiFunc.IsMasterClientOrSingleplayer();
        if (host ? !PlayerRoster.CanKillPlayer(player) : !admins.CanAct(player, RoomAdmins.Action.Kill))
            return;
        ConfirmationOverlay.Show(kill, text["playerConfirmKill"],
            () => KillSelected(player), text.Format("playerKillPrompt", DisplayName(player)));
    }

    private void KillSelected(PlayerSummary player)
    {
        if (admins.CanRequest)
        {
            NotifyResult(admins.Send(player, RoomAdmins.Action.Kill), "adminRequestSent");
            return;
        }
        NotifyResult(playerActions.Kill(player) ? "playerKilled" : "playerActionUnavailable", "playerKilled");
    }

    private void ToggleKnockdown()
    {
        if (selection is not { } player)
            return;
        bool down = PlayerRoster.IsDown(player);
        var action = down ? RoomAdmins.Action.StandUp : RoomAdmins.Action.Knockdown;
        if (admins.CanRequest)
        {
            NotifyResult(admins.Send(player, action), "adminRequestSent");
            RefreshActions();
            return;
        }
        bool changed = down ? playerActions.StandUp(player) : playerActions.Knockdown(player);
        NotifyResult(changed ? down ? "playerStoodUp" : "playerKnockedDown" : "playerActionUnavailable",
            down ? "playerStoodUp" : "playerKnockedDown");
        RefreshActions();
    }

    private void RescueSelected()
    {
        if (selection is not { } player)
            return;
        if (admins.CanRequest)
        {
            NotifyResult(admins.Send(player, RescueAction(player)), "adminRequestSent");
            return;
        }
        if (player.CanRevive)
            NotifyResult(playerActions.RevivePlayer(player).ToString(), nameof(ReviveResult.Revived));
        else
            NotifyResult(playerActions.Heal(player) ? "healSent" : "playerActionUnavailable", "healSent");
    }

    private static RoomAdmins.Action RescueAction(PlayerSummary player) =>
        player.CanRevive ? RoomAdmins.Action.Revive : RoomAdmins.Action.Heal;

    private static RoomAdmins.Action AdminMove(PlayerRoster.Move move) => move switch
    {
        PlayerRoster.Move.ToPlayer => RoomAdmins.Action.MoveToPlayer,
        PlayerRoster.Move.BringPlayer => RoomAdmins.Action.BringPlayer,
        _ => RoomAdmins.Action.MoveToTruck
    };

    private void CopyOutfit()
    {
        if (selection is not { } player)
            return;

        var outcome = playerActions.CopyPlayerOutfit(player);
        string message = outcome switch
        {
            null => text["copyOutfitUnavailable"],
            { Changed: false, Skipped: 0 } => text["outfitAlreadyMatches"],
            { Changed: false } result => text.Format("outfitUnchangedPartial", result.Skipped),
            { Skipped: 0 } => text["outfitCopied"],
            { } result => text.Format("outfitCopiedPartial", result.Skipped),
        };
        notify(message, outcome != null);
    }

    private void AskTransferHost()
    {
        if (selection is not { } player || !PlayerRoster.CanTransferHost(player))
            return;
        ConfirmationOverlay.Show(transfer, text["roomTransferHostConfirm"],
            () =>
            {
                bool transferred = PlayerRoster.TryTransferHost(player);
                notify(text[transferred ? "roomTransferHostDone" : "playerActionUnavailable"], transferred);
                RefreshActions();
            }, text.Format("roomTransferHostPrompt", DisplayName(player)), caution: true);
    }

    private void AskKick()
    {
        if (selection is not { } player || (!PlayerRoster.CanKick(player) && !admins.CanAct(player, RoomAdmins.Action.Kick)))
            return;
        ConfirmationOverlay.Show(kick, text["confirmKick"], () => Kick(player),
            text.Format("kickPrompt", $"{DisplayName(player)} · #{player.ActorNumber}"));
    }

    private void HideKickConfirmation() => ConfirmationOverlay.Dismiss(this);

    private void AskBan(bool permanent)
    {
        var button = permanent ? banPermanent : banRoom;
        if (selection is not { } player)
            return;
        bool allowed = (GameManager.instance && SemiFunc.IsMasterClientOrSingleplayer() && bans.CanBan(player))
            || admins.CanAct(player, permanent ? RoomAdmins.Action.BanPermanent : RoomAdmins.Action.BanRoom);
        if (!allowed)
            return;

        ConfirmationOverlay.Show(button, text["banConfirm"], () =>
        {
            if (admins.CanRequest)
                NotifyResult(admins.Send(player, permanent ? RoomAdmins.Action.BanPermanent : RoomAdmins.Action.BanRoom),
                    "adminRequestSent");
            else
                NotifyResult(bans.Ban(player, permanent), "banApplied");
        }, text.Format(permanent ? "banConfirmPermanent" : "banConfirmRoom", DisplayName(player)));
    }

    private void ToggleMute()
    {
        if (selection is not { } player || PlayerMute.Toggle(player) is not bool enabled)
            return;
        activity.Add(enabled ? "playerMute" : "playerUnmute", player.Name, player.AccountId, "activitySuccess");
        notify(text[enabled ? "playerMuted" : "playerUnmuted"], true);
        RefreshActions();
    }

    private void ToggleAdmin()
    {
        if (selection is not { } player || !admins.CanGrant(player))
            return;
        HideKickConfirmation();
        string result = admins.Toggle(player);
        notify(text[result], result is "adminGranted" or "adminRevoked");
        RefreshActions();
    }

    // 确认后操作发起时选中的玩家，房主管理和协管请求各走原有校验。
    private void Kick(PlayerSummary player)
    {
        if (admins.CanRequest)
            NotifyResult(admins.Send(player, RoomAdmins.Action.Kick), "adminRequestSent");
        else
            NotifyResult(playerActions.Kick(player) ? "kickSent" : "playerActionUnavailable", "kickSent");
    }

    private void NotifyResult(string result, string success) => notify(text[result], result == success);

}
