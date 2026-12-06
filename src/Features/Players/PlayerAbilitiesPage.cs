using System;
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
    internal PlayerAbilitiesPage(UiText text, ReviveRules reviveRules, CrouchHealRules crouchHeal)
    {
        this.text = text;
        style.flexGrow = 1;
        style.minHeight = 0;
        var scroll = MakeScrollView(page: true);
        Add(scroll);

        scroll.Add(MakeReviveControls(text, reviveRules));
        scroll.Add(MakeCrouchHealControls(text, crouchHeal));
    }

    // 蹲伏回血是房主侧规则，客机只显示房主同步后的只读值。
    private static VisualElement MakeCrouchHealControls(UiText text, CrouchHealRules rules)
    {
        var card = new SectionCard(text["crouchHeal"]);
        card.style.flexShrink = 0;
        var controls = card.Body;
        var toggle = AddCompactSwitch(controls, text["crouchHealEnable"], rules.Enabled.Value, value =>
        {
            if (CrouchHealRules.CanConfigure())
                rules.Enabled.Value = value;
        });
        var (rateControl, rateValue) = AddSliderRow(controls, text["crouchHealRate"], rules.PercentPerSecond.Value, 1, 100,
            value => text.Format("crouchHealRateValue", value), value =>
            {
                if (CrouchHealRules.CanConfigure() && rules.Enabled.Value)
                    rules.PercentPerSecond.Value = value;
            });
        rateControl.tooltip = text["crouchHealHint"];
        var notice = MakeLabel(string.Empty, SmallText, Muted);
        notice.style.whiteSpace = WhiteSpace.Normal;
        controls.Add(notice);
        controls.RegisterCallback<AttachToPanelEvent>(_ => Refresh());
        controls.schedule.Execute(Refresh).Every(500);

        void Refresh()
        {
            bool allowed = CrouchHealRules.CanConfigure();
            bool? enabled = RoomStateSync.Read(rules.Enabled);
            bool active = enabled ?? rules.Enabled.Value;
            SetSwitchValue(toggle, enabled);
            SetControlEnabled(toggle, allowed);
            SetControlEnabled(rateControl, allowed && active);
            SetSliderReadout(rateControl, rateValue, RoomStateSync.Read(rules.PercentPerSecond),
                value => text.Format("crouchHealRateValue", value));
            notice.text = !allowed ? text["midRunHostOnly"] : text["crouchHealHint"];
            notice.style.display = notice.text.Length == 0 ? DisplayStyle.None : DisplayStyle.Flex;
        }
        return card;
    }

    // 界面显示房主同步值，修改设置时使用复活规则的权限判断。
    private static VisualElement MakeReviveControls(UiText text, ReviveRules rules)
    {
        var card = new SectionCard(text["autoRevive"]);
        card.style.flexShrink = 0;
        var controls = card.Body;
        var toggle = AddCompactSwitch(controls, text["autoReviveEnable"], rules.AutoRevive.Value, value =>
        {
            if (ReviveRules.CanConfigure())
                rules.AutoRevive.Value = value;
        });
        var triggers = MakeActionRow();
        triggers.style.marginLeft = 8;
        triggers.style.marginBottom = 8;
        controls.Add(triggers);
        var countdownCheck = AddCompactSwitch(triggers, text["reviveCountdown"], rules.UsesCountdown,
            value => SetTriggers(value, rules.UsesDiscovery));
        var discoveryCheck = AddCompactSwitch(triggers, text["reviveDiscovered"], rules.UsesDiscovery,
            value => SetTriggers(rules.UsesCountdown, value));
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
            AddLocation(RevivalLocation.Truck, "reviveAtTruck"),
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
        return card;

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
            var (slider, label) = AddSliderRow(controls, text[caption], setting.Value, minimum, maximum,
                amount => $"{amount}{suffix}", value =>
            {
                if (rules.CanEditOptions() && (setting != rules.Delay || rules.UsesCountdown))
                    setting.Value = value;
            });
            slider.tooltip = text[caption];
            return (slider, label);
        }

        void Refresh()
        {
            bool allowed = ReviveRules.CanConfigure();
            bool editable = allowed && rules.Automatic;
            var displayedMode = RoomStateSync.Read(rules.TriggerMode);
            SetSwitchValue(toggle, RoomStateSync.Read(rules.AutoRevive));
            SetControlEnabled(toggle, allowed);
            SetSwitchValue(countdownCheck, displayedMode.HasValue ? displayedMode is ReviveRules.Mode.Countdown or ReviveRules.Mode.Either : (bool?)null);
            SetSwitchValue(discoveryCheck, displayedMode.HasValue ? displayedMode is ReviveRules.Mode.Discovered or ReviveRules.Mode.Either : (bool?)null);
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

}
