using System;
using System.Collections.Generic;
using System.Linq;
using RoomTools.Features.Rounds;
using RoomTools.Game;
using RoomTools.Localization;
using UnityEngine.UIElements;
using static RoomTools.UI.UiStyle;

namespace RoomTools.Features.Players;

internal sealed class PlayerAbilitiesPage : VisualElement
{
    private readonly UiText text;
    private readonly Func<PlayerSummary, ReviveResult> revive;
    private readonly Func<PlayerSummary, bool> heal;
    private readonly Action<string, bool> notify;
    private readonly List<PlayerSummary> roster = new();
    private readonly Button healTeam;
    private readonly Button reviveTeam;

    internal PlayerAbilitiesPage(UiText text, ReviveRules reviveRules, Func<PlayerSummary, ReviveResult> revive,
        Func<PlayerSummary, bool> heal, Action<string, bool> notify)
    {
        this.text = text;
        this.revive = revive;
        this.heal = heal;
        this.notify = notify;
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
        healTeam.style.marginRight = 6;
        reviveTeam = MakeButton(text["reviveTeam"], () => RescueTeam(true), Surface, Accent);
        actions.Add(healTeam);
        actions.Add(reviveTeam);
        scroll.Add(reviveRules.MakeControls(text));

        RegisterCallback<AttachToPanelEvent>(_ => Refresh());
    }

    internal void Refresh()
    {
        PlayerRoster.ReadInto(roster);
        bool host = GameManager.instance && SemiFunc.IsMasterClientOrSingleplayer();
        SetControlEnabled(healTeam, host && PlayerRoster.IsActiveRound() && roster.Any(player => player.NeedsHealing));
        SetControlEnabled(reviveTeam, RoundControls.CanReviveInLevel && roster.Any(player => player.CanRevive));
    }

    private void RescueTeam(bool reviveDead)
    {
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
