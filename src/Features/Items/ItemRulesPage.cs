using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI.Controls;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Fields.SliderFields;
using static RoomTools.UI.Controls.Fields.ToggleFields;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Items;

internal sealed class ItemRulesPage : VisualElement
{
    private readonly UiText text;
    private readonly ScrollView scroll;
    private readonly List<Action> refresh = new();

    private ItemRulesPage(UiText text)
    {
        this.text = text;
        style.flexGrow = 1;
        style.minHeight = 0;
        scroll = MakeScrollView(page: true);
        Add(scroll);
        RegisterCallback<AttachToPanelEvent>(_ => Refresh());
    }

    internal static ItemRulesPage Protection(UiText text, SceneItemProtection protection, EnemyOrbRules orbs)
    {
        var page = new ItemRulesPage(text);
        var damage = page.AddGroup("sceneItemProtection");
        page.AddOption(damage, "sceneItemsValuables", protection.Valuables, ProtectionReason);
        page.AddOption(damage, "sceneItemsOrbs", protection.Orbs, ProtectionReason);
        page.AddOption(damage, "sceneItemsCosmetics", protection.CosmeticBoxes, ProtectionReason);
        var orbGroup = page.AddGroup("sceneItemsOrbs");
        page.AddOption(orbGroup, "orbMerge", orbs.Merge, () => orbs.BlockReason(orbs.Merge));
        page.AddOption(orbGroup, "orbDropCap", orbs.RemoveDropCap, () => orbs.BlockReason(orbs.RemoveDropCap));
        return page;

        string? ProtectionReason() => protection.ConfigurationBlockReason;
    }

    internal static ItemRulesPage Power(UiText text, BatteryRules battery, ChargingStationRules station)
    {
        var page = new ItemRulesPage(text);
        var equipment = page.AddGroup("itemUnlimitedBattery");
        page.AddOption(equipment, "itemBatteryTools", battery.Tools, BatteryReason);
        page.AddOption(equipment, "itemBatteryWeapons", battery.Weapons, BatteryReason);
        page.AddOption(equipment, "itemBatteryDrones", battery.Drones, BatteryReason);

        var charging = page.AddGroup("itemChargingStation");
        page.AddOption(charging, "itemFreeCharging", station.FreeCharging, StationReason);
        page.AddOption(charging, "itemStationHealing", station.StationHealing, StationReason);
        var rateGroup = MakeActionRow();
        rateGroup.style.flexWrap = Wrap.NoWrap;
        rateGroup.style.flexShrink = 0;
        rateGroup.style.maxWidth = Length.Percent(100);
        var rateCaption = MakeLabel(text["itemStationHealingRate"], BodyText, Ink);
        rateCaption.style.marginRight = 8;
        rateCaption.style.flexShrink = 0;
        rateGroup.Add(rateCaption);
        charging.Add(rateGroup);
        var (rate, readout) = AddSliderWithReadout(rateGroup, station.HealingPercentPerSecond.Value,
            ChargingStationRules.MinimumHealingPercent, ChargingStationRules.MaximumHealingPercent, FormatRate,
            value =>
            {
                if (station.CanConfigure && station.StationHealing.Value && station.HealingPercentPerSecond.Value != value)
                    station.HealingPercentPerSecond.Value = value;
            }, width: 190);
        page.refresh.Add(() =>
        {
            SetSliderReadout(rate, readout, RoomStateSync.Read(station.HealingPercentPerSecond), FormatRate);
            SetControlEnabled(rate, station.CanConfigure && station.StationHealing.Value);
        });
        return page;

        string FormatRate(int value) => text.Format("itemStationHealingValue", value);
        string? BatteryReason() => RuleBlockReason(battery.Available, battery.CanConfigure);
        string? StationReason() => RuleBlockReason(station.Available, station.CanConfigure);
    }

    private VisualElement AddGroup(string key)
    {
        var card = new SectionCard(text[key]);
        card.style.flexShrink = 0;
        var options = MakeActionRow();
        card.AddContent(options);
        scroll.Add(card);
        return options;
    }

    // 开关回填房主的实际值，写入时重新检查编辑权限。
    private void AddOption(VisualElement group, string key, ConfigEntry<bool> setting, Func<string?> blocked)
    {
        var toggle = AddCompactSwitch(group, text[key], setting.Value, enabled =>
        {
            if (blocked() == null)
                setting.Value = enabled;
            Refresh();
        });
        refresh.Add(() =>
        {
            bool? value = RoomStateSync.Read(setting);
            string? reason = blocked();
            SetSwitchValue(toggle, value);
            SetControlEnabled(toggle, reason == null && value.HasValue);
            toggle.tooltip = text[reason == "midRunHostOnly" && !value.HasValue ? "roomSettingsPending" : reason ?? key];
        });
    }

    internal void Refresh()
    {
        foreach (var update in refresh)
            update();
    }

    private static string? RuleBlockReason(bool available, bool canConfigure) => !available ? "itemRuleUnavailable"
        : canConfigure ? null : "midRunHostOnly";
}
