using System;
using System.Globalization;
using System.Linq;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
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
    internal const string CarryFriendId = "zichen.carryfriend";

    internal TeammateCarryPage(UiText text)
    {
        style.flexGrow = 1;
        style.minHeight = 0;
        Add(MakePageTitle(text["carryTitle"]));
        var scroll = MakeScrollView(page: true);
        Add(scroll);

        if (!Chainloader.PluginInfos.TryGetValue(CarryFriendId, out var plugin) || !plugin.Instance)
        {
            AddHint(Section("carryTitle"), "carryFriendMissing");
            return;
        }

        var config = plugin.Instance.Config;
        if (Entry(config, "B.Global", "Mod Enabled") is not ConfigEntry<bool> enabled
            || Entry(config, "C.Timers", "Interact Hold Duration (s)") is not ConfigEntry<float> hold
            || Entry(config, "D.Rules", "Max Carry Count") is not ConfigEntry<int> capacity
            || Entry(config, "D.Rules", "Carry Height") is not ConfigEntry<float> height
            || Entry(config, "D.Rules", "Carry Position") is not { SettingType.IsEnum: true } pose)
        {
            AddHint(Section("carryTitle"), "carryFriendConfigUnavailable");
            return;
        }

        var general = Section("carryLocalSettings");
        bool carryInitialized = Harmony.HasAnyPatches(CarryFriendId);
        var toggle = MakeCheckbox(text["carryEnable"], value =>
        {
            if (value || RoomControls.CurrentRoom == null)
                enabled.Value = value;
        });
        general.Add(toggle);
        var enableHint = AddHint(general, "carryEnableHint");

        var rules = Section("carryRules");
        var refreshHold = AddSlider(rules, "carryHold", 1, 50,
            () => RoomStateSync.Read(hold) is float value ? RoundTenths(value, 1, 50) : null,
            value => hold.Value = value / 10f, value => Unit("carrySeconds", value / 10m));
        var refreshCapacity = AddSlider(rules, "carryCapacity", 1, 20, () => RoomStateSync.Read(capacity), value => capacity.Value = value,
            value => value == 20 ? text["carryUnlimited"] : text.Format("carryPeople", value));
        var poseNames = Enum.GetNames(pose.SettingType);
        var posePicker = MakeDropdown(poseNames.Select(PoseCaption).ToList(), 0, 150);
        MakeControlRow(rules, text["carryPose"]).Add(posePicker);
        posePicker.RegisterValueChangedCallback(_ =>
        {
            if (CanEditRules() && posePicker.index >= 0)
                pose.BoxedValue = Enum.Parse(pose.SettingType, poseNames[posePicker.index]);
        });
        var refreshHeight = AddSlider(rules, "carryHeight", 1, 200,
            () => RoomStateSync.Read(height) is float value ? RoundTenths(value, 1, 200) : null,
            value => height.Value = value / 10f, value => Unit("carryMeters", value / 10m));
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

        bool CanEditRules() => !RoomStateSync.IsGuest;

        void Refresh()
        {
            bool canEditRules = CanEditRules();
            SetCheckboxValue(toggle, enabled.Value);
            bool canToggle = !enabled.Value || RoomControls.CurrentRoom == null;
            SetControlEnabled(toggle, canToggle);
            enableHint.text = text[enabled.Value && !carryInitialized ? "carryRestartRequired"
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
            var row = MakeControlRow(section, text[key], first: section.childCount == 1);
            var controls = MakeActionRow();
            controls.style.width = 225;
            controls.style.maxWidth = Length.Percent(100);
            controls.style.flexWrap = Wrap.NoWrap;
            row.Add(controls);
            var slider = MakeNumberControl(string.Empty, read() ?? minimum, minimum, maximum, value =>
            {
                if (CanEditRules() && value != read())
                    write(value);
            });
            slider.labelElement.style.display = DisplayStyle.None;
            slider.style.flexGrow = 1;
            slider.style.marginTop = 0;
            controls.Add(slider);
            var valueLabel = MakeLabel(format(slider.value), BodyText, Ink);
            valueLabel.style.width = 72;
            valueLabel.style.flexShrink = 0;
            valueLabel.style.unityTextAlign = TextAnchor.MiddleRight;
            controls.Add(valueLabel);
            slider.RegisterValueChangedCallback(evt => valueLabel.text = format(evt.newValue));
            return () => SetSliderReadout(slider, valueLabel, read(), format);
        }
    }

    private static int RoundTenths(float value, int minimum, int maximum) =>
        Mathf.RoundToInt(Mathf.Clamp(value * 10f, minimum, maximum));

    private static ConfigEntryBase? Entry(ConfigFile config, string section, string key)
    {
        var definition = new ConfigDefinition(section, key);
        return config.ContainsKey(definition) ? config[definition] : null;
    }
}
