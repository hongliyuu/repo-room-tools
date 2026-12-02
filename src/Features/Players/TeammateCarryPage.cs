using System;
using System.Globalization;
using System.Linq;
using RoomTools.Game;
using RoomTools.Localization;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Fields.SliderFields;
using static RoomTools.UI.Controls.Fields.DropdownFields;
using static RoomTools.UI.Controls.Fields.ToggleFields;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Players;

internal sealed class TeammateCarryPage : VisualElement
{
    internal TeammateCarryPage(UiText text)
    {
        style.flexGrow = 1;
        style.minHeight = 0;
        Add(MakePageTitle(text["carryTitle"]));
        var scroll = MakeScrollView(page: true);
        Add(scroll);

        var carry = CarryFriendSettings.Read(out bool installed);
        if (carry == null)
        {
            AddHint(Section("carryTitle"), installed ? "carryFriendConfigUnavailable" : "carryFriendMissing");
            return;
        }

        var general = Section("carryLocalSettings");
        bool carryInitialized = CarryFriendSettings.IsInitialized;
        var toggle = AddCompactSwitch(general, text["carryEnable"], carry.Enabled.Value, carry.SetEnabled);
        var enableHint = AddHint(general, "carryEnableHint");

        var rules = Section("carryRules");
        var refreshHold = AddSlider(rules, "carryHold", 1, 50,
            () => RoomStateSync.Read(carry.Hold) is float value ? RoundTenths(value, 1, 50) : null,
            value => carry.Hold.Value = value / 10f, value => Unit("carrySeconds", value / 10m));
        var refreshCapacity = AddSlider(rules, "carryCapacity", 1, 20, () => RoomStateSync.Read(carry.Capacity),
            value => carry.Capacity.Value = value,
            value => value == 20 ? text["carryUnlimited"] : text.Format("carryPeople", value));
        var pose = carry.Pose;
        var poseNames = Enum.GetNames(pose.SettingType);
        var posePicker = MakeDropdown(poseNames.Select(PoseCaption).ToList(), 0, 150);
        MakeControlRow(rules, text["carryPose"]).Add(posePicker);
        posePicker.RegisterValueChangedCallback(_ =>
        {
            if (CarryFriendSettings.CanEditRules && posePicker.index >= 0)
                pose.BoxedValue = Enum.Parse(pose.SettingType, poseNames[posePicker.index]);
        });
        var refreshHeight = AddSlider(rules, "carryHeight", 1, 200,
            () => RoomStateSync.Read(carry.Height) is float value ? RoundTenths(value, 1, 200) : null,
            value => carry.Height.Value = value / 10f, value => Unit("carryMeters", value / 10m));
        var ruleHint = AddHint(rules, "midRunHostOnly");

        var shortcuts = Section("settingsShortcuts");
        MakeControlRow(shortcuts, text["carrySingle"], first: true).Add(MakeLabel("E", BodyText, Ink));
        MakeControlRow(shortcuts, text["carryGroup"]).Add(MakeLabel("X", BodyText, Ink));
        MakeControlRow(shortcuts, text["carryMount"]).Add(MakeLabel("R", BodyText, Ink));
        var jump = MakeControlRow(shortcuts, text["carryJump"]);
        jump.Add(MakeLabel(text["carryJumpKey"], BodyText, Ink));
        AddHint(shortcuts, "carryFriendScope");

        RegisterCallback<AttachToPanelEvent>(_ => Refresh());
        schedule.Execute(Refresh).Every(500);
        Refresh();

        void Refresh()
        {
            bool canEditRules = CarryFriendSettings.CanEditRules;
            SetSwitchValue(toggle, carry.Enabled.Value);
            bool canToggle = carry.CanToggle;
            SetControlEnabled(toggle, canToggle);
            enableHint.text = text[carry.Enabled.Value && !carryInitialized ? "carryRestartRequired"
                : !canToggle ? "carryDisableInMenu" : "carryEnableHint"];
            rules.SetEnabled(canEditRules);
            var currentPose = RoomStateSync.Read(pose);
            posePicker.SetValueWithoutNotify(currentPose != null ? PoseCaption(currentPose.ToString()) : "—");
            refreshHold();
            refreshCapacity();
            refreshHeight();
            ruleHint.style.display = canEditRules ? DisplayStyle.None : DisplayStyle.Flex;
            ruleHint.text = text[currentPose == null ? "roomSettingsPending" : "midRunHostOnly"];
        }

        string PoseCaption(string name) => name switch
        {
            "背上" => text["carryBack"],
            "头顶上" => text["carryHead"],
            "环绕飞行" => text["carryOrbit"],
            "垂直背起" => text["carryLine"],
            "火车队列" => text["carryTrain"],
            "身前怀抱" => text["carryFront"],
            _ => name,
        };

        string Unit(string key, decimal value) => text.Format(key, value.ToString("0.#", CultureInfo.CurrentCulture));

        VisualElement Section(string key)
        {
            var card = MakeCard();
            card.style.flexShrink = 0;
            card.style.marginBottom = 12;
            card.Add(MakeHeading(text[key]));
            scroll.Add(card);
            return card;
        }

        Label AddHint(VisualElement section, string key)
        {
            var label = MakeLabel(text[key], SmallText, Muted);
            label.style.whiteSpace = WhiteSpace.Normal;
            label.style.marginTop = 4;
            section.Add(label);
            return label;
        }

        Action AddSlider(VisualElement section, string key, int minimum, int maximum, Func<int?> read, Action<int> write,
            Func<int, string> format)
        {
            var (slider, valueLabel) = AddSliderRow(section, text[key], read() ?? minimum, minimum, maximum, format, value =>
            {
                if (CarryFriendSettings.CanEditRules && value != read())
                    write(value);
            }, first: section.childCount == 1);
            return () => SetSliderReadout(slider, valueLabel, read(), format);
        }
    }

    private static int RoundTenths(float value, int minimum, int maximum) =>
        Mathf.RoundToInt(Mathf.Clamp(value * 10f, minimum, maximum));
}
