using System;
using System.Collections.Generic;
using System.Linq;
using RoomTools.Features.Rounds;
using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI;
using UnityEngine.UIElements;
using static RoomTools.UI.UiStyle;

namespace RoomTools.Features.Players;

internal sealed class PlayerAbilitiesPage : VisualElement
{
    private readonly UiText text;
    private readonly Func<PlayerSummary, ReviveResult> revive;
    private readonly Func<PlayerSummary, bool> heal;
    private readonly Func<(int Sent, int Eligible)> returnTeam;
    private readonly Action<string, bool> notify;
    private readonly List<PlayerSummary> roster = new();
    private readonly Button healTeam;
    private readonly Button reviveTeam;
    private readonly Button returnToTruck;
    private readonly InlineConfirmation confirmation;

    internal PlayerAbilitiesPage(UiText text, ReviveRules reviveRules, Func<PlayerSummary, ReviveResult> revive,
        Func<PlayerSummary, bool> heal, Func<(int Sent, int Eligible)> returnTeam, Action<string, bool> notify)
    {
        this.text = text;
        this.revive = revive;
        this.heal = heal;
        this.returnTeam = returnTeam;
        this.notify = notify;
        confirmation = new InlineConfirmation(text["cancel"]);
        style.flexGrow = 1;
        style.minHeight = 0;
        var scroll = MakeScrollView();
        Add(scroll);

        var rescue = MakeCard();
        rescue.style.flexShrink = 0;
        LimitWidth(rescue, 592);
        rescue.Add(MakeHeading(text["playerTeamRescue"]));
        scroll.Add(rescue);
        var actions = MakeActionRow();
        rescue.Add(actions);
        healTeam = MakeButton(text["healTeam"], () => RescueTeam(false), Surface, Accent);
        reviveTeam = MakeButton(text["reviveTeam"], () => RescueTeam(true), Surface, Accent);
        returnToTruck = MakeButton(text["teamReturnTruck"], AskReturnToTruck, Surface, Accent);
        healTeam.style.marginRight = reviveTeam.style.marginRight = 6;
        healTeam.style.marginBottom = reviveTeam.style.marginBottom = returnToTruck.style.marginBottom = 4;
        actions.Add(healTeam);
        actions.Add(reviveTeam);
        actions.Add(returnToTruck);
        scroll.Add(reviveRules.MakeControls(text));

        RegisterCallback<AttachToPanelEvent>(_ => Refresh());
        RegisterCallback<DetachFromPanelEvent>(_ => ResetConfirmation());
    }

    internal void Refresh()
    {
        PlayerRoster.ReadInto(roster);
        bool host = GameManager.instance && SemiFunc.IsMasterClientOrSingleplayer();
        SetControlEnabled(healTeam, host && PlayerRoster.IsActiveRound() && roster.Any(player => player.NeedsHealing));
        SetControlEnabled(reviveTeam, RoundControls.CanReviveInLevel && roster.Any(player => player.CanRevive));
        bool canReturn = host && roster.Any(PlayerRoster.CanReturnToTruck);
        SetControlEnabled(returnToTruck, canReturn);
        if (!canReturn)
            ResetConfirmation();
    }

    internal void ResetConfirmation() => confirmation.Reset();

    private void AskReturnToTruck()
    {
        if (confirmation.TryConfirm(returnToTruck))
            return;
        confirmation.Arm(returnToTruck, text["teamReturnTruckConfirm"], () =>
        {
            var (sent, eligible) = returnTeam();
            notify(eligible == 0 ? text["playerActionUnavailable"] : text.Format("teamReturnTruckResult", sent, eligible),
                sent == eligible && eligible > 0);
            Refresh();
        });
    }

    private void RescueTeam(bool reviveDead)
    {
        ResetConfirmation();
        PlayerRoster.ReadInto(roster);
        int attempted = 0;
        int accepted = 0;
        foreach (var player in roster)
        {
            if (reviveDead ? !player.CanRevive : !player.NeedsHealing)
                continue;
            attempted++;
            if (reviveDead ? revive(player) == ReviveResult.Revived : heal(player))
                accepted++;
        }
        notify(text.Format(reviveDead ? "teamReviveResult" : "teamHealResult", accepted, attempted), accepted > 0);
        Refresh();
    }
}
