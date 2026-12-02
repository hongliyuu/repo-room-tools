using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI.Controls;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Buttons;
using static RoomTools.UI.Controls.Fields.SliderFields;
using static RoomTools.UI.Controls.Fields.ToggleFields;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Players;

internal sealed class PlayerAbilitiesPage : VisualElement
{
    private readonly UiText text;
    private readonly PlayerActions playerActions;
    private readonly Action<string, bool> notify;
    private readonly List<PlayerSummary> roster = new();
    private readonly Button healTeam;
    private readonly Button reviveTeam;
    private readonly Button returnToTruck;
    private readonly InlineConfirmation confirmation;

    internal PlayerAbilitiesPage(UiText text, ReviveRules reviveRules, PlayerActions playerActions, Action<string, bool> notify)
    {
        this.text = text;
        this.playerActions = playerActions;
        this.notify = notify;
        confirmation = new InlineConfirmation(text["cancel"]);
        style.flexGrow = 1;
        style.minHeight = 0;
        var scroll = MakeScrollView(page: true);
        Add(scroll);

        var rescue = MakeCard();
        rescue.style.flexShrink = 0;
        rescue.Add(MakeHeading(text["playerTeamRescue"]));
        scroll.Add(rescue);
        var actions = MakeActionRow();
        rescue.Add(actions);
        healTeam = MakeButton(text["healTeam"], () => RescueTeam(false));
        reviveTeam = MakeButton(text["reviveTeam"], () => RescueTeam(true));
        returnToTruck = MakeButton(text["teamReturnTruck"], AskReturnToTruck);
        healTeam.style.marginRight = reviveTeam.style.marginRight = 6;
        healTeam.style.marginBottom = reviveTeam.style.marginBottom = returnToTruck.style.marginBottom = 4;
        actions.Add(healTeam);
        actions.Add(reviveTeam);
        actions.Add(returnToTruck);
        scroll.Add(MakeReviveControls(text, reviveRules));

        RegisterCallback<AttachToPanelEvent>(_ => Refresh());
        RegisterCallback<DetachFromPanelEvent>(_ => ResetConfirmation());
    }

    // 界面显示房主同步值，修改设置时使用复活规则的权限判断。
    private static VisualElement MakeReviveControls(UiText text, ReviveRules rules)
    {
        var controls = MakeCard();
        controls.style.flexShrink = 0;
        controls.Add(MakeHeading(text["autoRevive"]));
        var toggle = MakeCheckbox(text["autoReviveEnable"], value =>
        {
            if (ReviveRules.CanConfigure())
                rules.AutoRevive.Value = value;
        });
        controls.Add(toggle);
        var triggers = MakeActionRow();
        triggers.style.marginLeft = 8;
        triggers.style.marginBottom = 8;
        controls.Add(triggers);
        var countdownCheck = MakeCheckbox(text["reviveCountdown"], value => SetTriggers(value, rules.UsesDiscovery));
        countdownCheck.style.marginRight = 16;
        triggers.Add(countdownCheck);
        var discoveryCheck = MakeCheckbox(text["reviveDiscovered"], value => SetTriggers(rules.UsesCountdown, value));
        triggers.Add(discoveryCheck);
        var (delayControl, delayValue) = AddSlider("reviveDelay", rules.Delay, 0, 60, text["reviveSecondSuffix"]);
        var locations = MakeControlRow(controls, text["reviveLocation"]);
        locations.style.flexDirection = FlexDirection.Column;
        locations.style.alignItems = Align.FlexStart;
        var options = MakeActionRow();
        options.style.marginTop = 5;
        locations.Add(options);
        var locationButtons = new[]
        {
            AddLocation(RevivalLocation.DeathHead, "reviveAtHead"),
            AddLocation(RevivalLocation.LevelSpawn, "reviveAtSpawn"),
            AddLocation(RevivalLocation.Teammate, "reviveAtTeammate"),
            AddLocation(RevivalLocation.ExtractionPoint, "reviveAtExtraction"),
        };
        var (healthControl, healthValue) = AddSlider("reviveHealth", rules.RevivalHealth, 1, 100, "%");
        var notice = MakeLabel(string.Empty, SmallText, Muted);
        notice.style.whiteSpace = WhiteSpace.Normal;
        controls.Add(notice);
        foreach (var (position, button) in locationButtons)
            button.clicked += () =>
            {
                if (rules.CanEditOptions())
                    rules.RevivalPosition.Value = position;
                Refresh();
            };
        countdownCheck.RegisterValueChangedCallback(_ => Refresh());
        discoveryCheck.RegisterValueChangedCallback(_ => Refresh());
        toggle.RegisterValueChangedCallback(_ => Refresh());
        controls.RegisterCallback<AttachToPanelEvent>(_ => Refresh());
        controls.schedule.Execute(Refresh).Every(500);
        return controls;

        (RevivalLocation, Button) AddLocation(RevivalLocation position, string caption)
        {
            var button = MakeButton(text[caption], null, Surface, Ink);
            button.style.marginRight = 6;
            button.style.marginBottom = 4;
            button.tooltip = text["reviveLocationHint"];
            options.Add(button);
            return (position, button);
        }

        void SetTriggers(bool countdown, bool discovery)
        {
            if (!rules.CanEditOptions())
                return;
            rules.TriggerMode.Value = (countdown, discovery) switch
            {
                (true, true) => ReviveRules.Mode.Either,
                (true, false) => ReviveRules.Mode.Countdown,
                (false, true) => ReviveRules.Mode.Discovered,
                _ => ReviveRules.Mode.None,
            };
        }

        (SliderInt, Label) AddSlider(string caption, ConfigEntry<int> setting, int minimum, int maximum, string suffix)
        {
            var row = MakeControlRow(controls, text[caption]);
            var group = MakeActionRow();
            group.style.flexWrap = Wrap.NoWrap;
            group.style.width = 200;
            group.style.maxWidth = Length.Percent(100);
            group.style.marginLeft = StyleKeyword.Auto;
            row.Add(group);
            var slider = MakeNumberControl(string.Empty, setting.Value, minimum, maximum, value =>
            {
                if (rules.CanEditOptions() && (setting != rules.Delay || rules.UsesCountdown))
                    setting.Value = value;
            });
            slider.tooltip = text[caption];
            slider.style.flexGrow = 1;
            slider.style.minWidth = 32;
            slider.style.marginTop = 0;
            slider.labelElement.style.display = DisplayStyle.None;
            group.Add(slider);
            var label = MakeLabel($"{slider.value}{suffix}", BodyText, Ink);
            label.style.minWidth = 40;
            label.style.marginLeft = 8;
            label.style.unityTextAlign = UnityEngine.TextAnchor.MiddleRight;
            group.Add(label);
            slider.RegisterValueChangedCallback(evt => label.text = $"{evt.newValue}{suffix}");
            return (slider, label);
        }

        void Refresh()
        {
            bool allowed = ReviveRules.CanConfigure();
            bool editable = allowed && rules.Automatic;
            var displayedMode = RoomStateSync.Read(rules.TriggerMode);
            SetCheckboxValue(toggle, RoomStateSync.Read(rules.AutoRevive));
            SetControlEnabled(toggle, allowed);
            SetCheckboxValue(countdownCheck, displayedMode.HasValue ? displayedMode is ReviveRules.Mode.Countdown or ReviveRules.Mode.Either : (bool?)null);
            SetCheckboxValue(discoveryCheck, displayedMode.HasValue ? displayedMode is ReviveRules.Mode.Discovered or ReviveRules.Mode.Either : (bool?)null);
            SetControlEnabled(countdownCheck, editable);
            SetControlEnabled(discoveryCheck, editable);
            SetControlEnabled(delayControl, editable && rules.UsesCountdown);
            SetSliderReadout(delayControl, delayValue, RoomStateSync.Read(rules.Delay), amount => $"{amount}{text["reviveSecondSuffix"]}");
            SetSliderReadout(healthControl, healthValue, RoomStateSync.Read(rules.RevivalHealth), amount => $"{amount}%");
            var displayedLocation = RoomStateSync.Read(rules.RevivalPosition);
            foreach (var (position, button) in locationButtons)
            {
                SetButtonSelected(button, position == displayedLocation, Surface, AccentBackground);
                SetControlEnabled(button, editable);
            }
            SetControlEnabled(healthControl, editable);
            notice.text = !allowed ? text[RoomStateSync.HasHostSettings ? "midRunHostOnly" : "roomSettingsPending"]
                : editable && rules.Trigger == ReviveRules.Mode.None ? text["reviveNoTrigger"]
                : editable && rules.UsesDiscovery ? text["reviveDiscoveryHint"] : string.Empty;
            notice.style.display = notice.text.Length == 0 ? DisplayStyle.None : DisplayStyle.Flex;
        }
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
            var (sent, eligible) = playerActions.ReturnTeamToTruck();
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
            if (reviveDead ? playerActions.RevivePlayer(player) == ReviveResult.Revived : playerActions.Heal(player))
                accepted++;
        }
        notify(text.Format(reviveDead ? "teamReviveResult" : "teamHealResult", accepted, attempted), accepted > 0);
        Refresh();
    }
}
