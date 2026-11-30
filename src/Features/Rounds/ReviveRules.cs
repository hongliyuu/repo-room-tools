using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using RoomTools.Features.Players;
using RoomTools.Game;
using RoomTools.Localization;
using UnityEngine.UIElements;
using static RoomTools.UI.UiStyle;

namespace RoomTools.Features.Rounds;

internal sealed class ReviveRules
{
    private enum Mode
    {
        Countdown,
        Discovered,
        Either,
        None,
    }

    private readonly ConfigEntry<bool> autoRevive;
    private readonly ConfigEntry<Mode> mode;
    private readonly ConfigEntry<int> delay;
    private readonly ConfigEntry<RevivalLocation> location;
    private readonly ConfigEntry<int> healthPercent;
    private readonly Dictionary<int, float> deaths = new();

    internal ReviveRules(ConfigFile config)
    {
        autoRevive = config.Bind("Revival", "Automatic", false, "Revive dead players during an active level.");
        mode = config.Bind("Revival", "Mode", Mode.Countdown, "Automatic revival trigger.");
        delay = config.Bind("Revival", "Delay", 5, new ConfigDescription("Seconds after the death head is ready.",
            new AcceptableValueRange<int>(0, 60)));
        location = config.Bind("Revival", "Location", RevivalLocation.DeathHead, "Revival location.");
        healthPercent = config.Bind("Revival", "HealthPercent", 1,
            new ConfigDescription("Percentage of maximum health after manual or automatic revival.",
                new AcceptableValueRange<int>(1, 100)));
        autoRevive.SettingChanged += (_, _) => Reset();
    }

    internal int HealthPercent => healthPercent.Value;
    internal bool Automatic => autoRevive.Value;
    internal RevivalLocation Location => Enum.IsDefined(typeof(RevivalLocation), location.Value)
        ? location.Value : RevivalLocation.DeathHead;
    private Mode Trigger => Enum.IsDefined(typeof(Mode), mode.Value) ? mode.Value : Mode.Countdown;
    private bool UsesCountdown => Trigger is Mode.Countdown or Mode.Either;
    private bool UsesDiscovery => Trigger is Mode.Discovered or Mode.Either;

    internal VisualElement MakeControls(UiText text)
    {
        var controls = MakeCard();
        LimitWidth(controls, 680);
        var toggle = MakeCheckbox(text["autoRevive"], value =>
        {
            if (CanConfigure())
                autoRevive.Value = value;
        });
        controls.Add(toggle);
        var triggers = MakeActionRow();
        triggers.style.marginLeft = 8;
        triggers.style.marginBottom = 8;
        controls.Add(triggers);
        var countdownCheck = MakeCheckbox(text["reviveCountdown"], value => SetTriggers(value, UsesDiscovery));
        countdownCheck.style.marginRight = 16;
        triggers.Add(countdownCheck);
        var discoveryCheck = MakeCheckbox(text["reviveDiscovered"], value => SetTriggers(UsesCountdown, value));
        triggers.Add(discoveryCheck);
        var delayControl = AddSlider("reviveDelay", delay, 0, 60, text["reviveSecondSuffix"]);
        var locationControl = MakeDropdown(new List<string> { text["reviveAtHead"], text["reviveAtSpawn"],
            text["reviveAtTeammate"], text["reviveAtExtraction"] }, (int)Location, 200);
        MakeControlRow(controls, text["reviveLocation"]).Add(locationControl);
        locationControl.tooltip = text["reviveLocationHint"];
        var healthControl = AddSlider("reviveHealth", healthPercent, 1, 100, "%");
        var notice = MakeLabel(string.Empty, SmallText, Muted);
        notice.style.whiteSpace = WhiteSpace.Normal;
        controls.Add(notice);
        countdownCheck.RegisterValueChangedCallback(_ => Refresh());
        discoveryCheck.RegisterValueChangedCallback(_ => Refresh());
        locationControl.RegisterValueChangedCallback(_ =>
        {
            if (CanEditOptions() && locationControl.index >= 0)
                location.Value = (RevivalLocation)locationControl.index;
            Refresh();
        });
        toggle.RegisterValueChangedCallback(_ => Refresh());
        controls.RegisterCallback<AttachToPanelEvent>(_ => Refresh());
        controls.schedule.Execute(Refresh).Every(500);
        return controls;

        void SetTriggers(bool countdown, bool discovery)
        {
            if (!CanEditOptions())
                return;
            mode.Value = (countdown, discovery) switch
            {
                (true, true) => Mode.Either,
                (true, false) => Mode.Countdown,
                (false, true) => Mode.Discovered,
                _ => Mode.None,
            };
        }

        SliderInt AddSlider(string caption, ConfigEntry<int> setting, int minimum, int maximum, string suffix)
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
                if (CanEditOptions() && (setting != delay || UsesCountdown))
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
            return slider;
        }

        void Refresh()
        {
            bool allowed = CanConfigure();
            bool editable = allowed && Automatic;
            SetCheckboxValue(toggle, Automatic);
            SetControlEnabled(toggle, allowed);
            SetCheckboxValue(countdownCheck, UsesCountdown);
            SetCheckboxValue(discoveryCheck, UsesDiscovery);
            SetControlEnabled(countdownCheck, editable);
            SetControlEnabled(discoveryCheck, editable);
            SetControlEnabled(delayControl, editable && UsesCountdown);
            SetControlEnabled(locationControl, editable);
            SetControlEnabled(healthControl, editable);
            notice.text = !allowed ? text["midRunHostOnly"]
                : editable && Trigger == Mode.None ? text["reviveNoTrigger"]
                : editable && UsesDiscovery ? text["reviveDiscoveryHint"] : string.Empty;
            notice.style.display = notice.text.Length == 0 ? DisplayStyle.None : DisplayStyle.Flex;
        }
    }

    private static bool CanConfigure() => RoomControls.CurrentRoom == null || RoomControls.HostRoom != null;
    private bool CanEditOptions() => CanConfigure() && Automatic;

    internal bool Tick(IReadOnlyList<PlayerSummary> players, float now, Func<PlayerSummary, ReviveResult> revive)
    {
        bool keepLevel = false;
        bool hasCountdown = UsesCountdown;
        bool hasDiscovery = UsesDiscovery;
        foreach (var player in players)
        {
            if (!player.CanRevive)
            {
                deaths.Remove(player.AvatarId);
                keepLevel |= hasCountdown && player.DeathHeadAppearing;
                continue;
            }

            if (!deaths.TryGetValue(player.AvatarId, out float started))
                deaths[player.AvatarId] = started = now;
            if (float.IsPositiveInfinity(started))
                continue;

            bool discovered = hasDiscovery && player.DeathHeadSeen;
            bool countdownFinished = hasCountdown && now - started >= delay.Value;
            if (discovered || countdownFinished)
            {
                deaths[player.AvatarId] = float.PositiveInfinity;
                keepLevel |= revive(player) == ReviveResult.Revived;
            }
            else
                keepLevel |= hasCountdown;
        }
        if (deaths.Count > 0)
            foreach (int id in deaths.Keys.Where(id => !players.Any(player => player.AvatarId == id)).ToArray())
                deaths.Remove(id);
        return keepLevel;
    }

    internal void Reset() => deaths.Clear();
}
