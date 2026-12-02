using System;
using BepInEx.Configuration;
using RoomTools.Game;
using RoomTools.Localization;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Fields.SliderFields;
using static RoomTools.UI.Controls.Fields.ToggleFields;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Items;

internal static class ItemUtilityPages
{
    internal static ScrollView Battery(UiText text, ItemUtilityRules rules)
    {
        var page = MakeScrollView(page: true);
        var card = MakeCard();
        card.style.flexShrink = 0;
        page.Add(card);
        card.Add(MakeHeading(text["itemUnlimitedBattery"]));
        var categories = MakeActionRow();
        categories.style.flexShrink = 0;
        card.Add(categories);
        AddOption(categories, text["itemBatteryTools"], rules.Tools, rules);
        AddOption(categories, text["itemBatteryWeapons"], rules.Weapons, rules);
        AddOption(categories, text["itemBatteryDrones"], rules.Drones, rules);
        AddChargingSettings(page, text, rules);
        return page;
    }

    internal static ScrollView Vehicles(UiText text, ItemUtilityRules rules)
    {
        var page = MakeScrollView(page: true);
        var driving = MakeCard();
        driving.style.flexShrink = 0;
        page.Add(driving);
        AddOption(driving, text["itemVehicleUnlimitedBattery"], rules.Vehicles, rules);
        AddOption(driving, text["vehicleLift"], rules.DrivingLift, rules);
        AddHint(driving, text["vehicleLiftHint"]);

        var cargo = MakeCard();
        cargo.style.flexShrink = 0;
        page.Add(cargo);
        cargo.Add(MakeHeading(text["itemCargo"]));
        var rangeRow = MakeControlRow(cargo, text["itemCargoRange"], first: true);
        var rangeControls = MakeActionRow();
        rangeControls.style.flexGrow = 1;
        rangeControls.style.maxWidth = 262;
        rangeControls.style.minWidth = 145;
        rangeControls.style.flexWrap = Wrap.NoWrap;
        rangeRow.Add(rangeControls);
        var range = MakeNumberControl(string.Empty, rules.CargoRangeMultiplier.Value, 1,
            ItemUtilityRules.MaximumCargoRangeMultiplier, multiplier =>
            {
                if (rules.CanConfigure)
                    rules.CargoRangeMultiplier.Value = multiplier;
            });
        range.style.flexGrow = 1;
        range.style.marginTop = 0;
        range.labelElement.style.display = DisplayStyle.None;
        rangeControls.Add(range);
        var rangeValue = MakeLabel($"×{range.value}", BodyText, Ink);
        rangeValue.style.minWidth = 38;
        rangeValue.style.marginLeft = 8;
        rangeControls.Add(rangeValue);
        range.RegisterValueChangedCallback(change => rangeValue.text = $"×{change.newValue}");
        Watch(range, () =>
        {
            SetSliderReadout(range, rangeValue, RoomStateSync.Read(rules.CargoRangeMultiplier), amount => $"×{amount}");
            SetControlEnabled(range, rules.CanConfigure);
        });
        AddHint(cargo, text["itemCargoRangeHint"]);
        AddOption(cargo, text["itemCargoValueUnlimited"], rules.UseOriginalCargoValueLimit, rules, inverted: true);
        AddHint(cargo, text["itemCargoValueHint"]);
        AddOption(cargo, text["itemCargoOversize"], rules.LimitSize, rules, inverted: true);
        AddHint(cargo, text["itemCargoSizeHint"]);

        var hover = MakeCard();
        hover.style.flexShrink = 0;
        page.Add(hover);
        hover.Add(MakeHeading(text["itemVehicleHover"]));
        var categories = MakeActionRow();
        categories.style.flexShrink = 0;
        hover.Add(categories);
        AddOption(categories, text["itemHandCarts"], rules.HoverCarts, rules);
        AddOption(categories, text["itemDriveableVehicles"], rules.HoverVehicles, rules);
        AddHint(hover, text["itemVehicleHoverHint"]);
        return page;
    }

    internal static ScrollView Cart(UiText text, CartCargoScaling scaling)
    {
        var page = MakeScrollView(page: true);
        var general = AddCard();
        var shrink = AddToggle(general, text["itemCartShrinkCargo"], scaling.Enabled, () => scaling.Available);
        AddToggle(general, text["itemCartCrushEnemies"], scaling.CrushEnemies, () => CartCargoScaling.CanCrush);
        var hint = MakeLabel(string.Empty, SmallText, Muted);
        hint.style.whiteSpace = WhiteSpace.Normal;
        general.Add(hint);
        Watch(hint, () => hint.text = text[scaling.Available ? "itemCartShrinkCargoHint" : "itemCartShrinkCargoRequiresScalerCore"]);

        var teammates = AddCard();
        var playerToggle = AddToggle(teammates, text["itemCartPlayerScaling"], scaling.Teammates.Enabled, CanSetScale);
        AddSettingSlider(teammates, "itemCartPlayerShrink", scaling.Teammates.Percent,
            CartCargoScaling.MinimumPercent, CartCargoScaling.MaximumPercent);
        AddSettingSlider(teammates, "itemCartPlayerGrow", scaling.TeammateGrowthPercent,
            CartCargoScaling.MinimumGrowthPercent, CartCargoScaling.MaximumGrowthPercent);
        AddSettingSlider(teammates, "itemCartPlayerCrouch", scaling.TeammateCrouchSeconds,
            1, CartCargoScaling.MaximumCrouchSeconds, seconds: true);
        AddToggle(teammates, text["itemCartRestoreOnDamage"], scaling.TeammateRestoreOnDamage, CanSetPlayerScale);
        AddHint(teammates, text["itemCartTeammateHint"]);

        var valuables = AddCard();
        valuables.Add(MakeHeading(text["sceneItemsValuables"]));
        AddScaleRows(valuables, scaling.ValuableSizes);
        var special = AddCard();
        special.Add(MakeHeading(text["itemCartSpecialCargo"]));
        AddScaleRows(special, scaling.SpecialCargo);
        return page;

        VisualElement AddCard()
        {
            var card = MakeCard();
            card.style.flexShrink = 0;
            page.Add(card);
            return card;
        }

        void AddScaleRows(VisualElement card,
            (string Caption, ConfigEntry<bool> Enabled, ConfigEntry<int> Percent)[] rules)
        {
            for (int index = 0; index < rules.Length; index++)
                AddScaleRow(card, rules[index], first: index == 0);
        }

        void AddScaleRow(VisualElement card, (string Caption, ConfigEntry<bool> Enabled, ConfigEntry<int> Percent) rule,
            bool first)
        {
            var row = MakeControlRow(card, string.Empty, first);
            row[0].RemoveFromHierarchy();
            row.style.flexWrap = Wrap.NoWrap;
            var category = AddToggle(row, text[rule.Caption], rule.Enabled, CanSetScale);
            category.style.flexShrink = 1;
            category.style.minWidth = 0;
            if (category.Q<Label>() is { } caption)
                Truncate(caption);
            category.tooltip = text[rule.Caption];
            AddSlider(row, rule.Percent, CartCargoScaling.MinimumPercent, CartCargoScaling.MaximumPercent,
                () => CanSetScale() && rule.Enabled.Value, category);
        }

        void AddSettingSlider(VisualElement card, string caption, ConfigEntry<int> setting, int minimum, int maximum,
            bool seconds = false)
        {
            var row = MakeControlRow(card, text[caption]);
            AddSlider(row, setting, minimum, maximum, CanSetPlayerScale, playerToggle, seconds, text[caption]);
        }

        void AddSlider(VisualElement row, ConfigEntry<int> setting, int minimum, int maximum,
            Func<bool> available, Toggle category, bool seconds = false, string? tooltip = null)
        {
            var controls = MakeActionRow();
            controls.style.flexWrap = Wrap.NoWrap;
            controls.style.width = 168;
            controls.style.maxWidth = Length.Percent(100);
            controls.style.flexShrink = 1;
            controls.style.minWidth = 94;
            row.Add(controls);
            var slider = MakeNumberControl(string.Empty, setting.Value, minimum, maximum, value =>
                {
                    if (CartCargoScaling.CanConfigure && available())
                        setting.Value = value;
                });
            slider.style.flexGrow = 1;
            slider.style.marginTop = 0;
            slider.labelElement.style.display = DisplayStyle.None;
            slider.tooltip = tooltip ?? text["itemCartScalePercent"];
            controls.Add(slider);
            var value = MakeLabel(FormatValue(slider.value), BodyText, Ink);
            value.style.width = 48;
            value.style.unityTextAlign = UnityEngine.TextAnchor.MiddleRight;
            controls.Add(value);
            slider.RegisterValueChangedCallback(change => value.text = FormatValue(change.newValue));

            string FormatValue(int amount) => seconds ? text.Format("labelsSeconds", amount) : $"{amount}%";
            void RefreshSlider()
            {
                SetSliderReadout(slider, value, RoomStateSync.Read(setting), FormatValue);
                SetControlEnabled(slider, CartCargoScaling.CanConfigure && available());
            }
            shrink.RegisterValueChangedCallback(_ => RefreshSlider());
            category.RegisterValueChangedCallback(_ => RefreshSlider());
            Watch(slider, RefreshSlider);
        }

        bool CanSetScale() => scaling.Available && scaling.Enabled.Value;
        bool CanSetPlayerScale() => CanSetScale() && scaling.Teammates.Enabled.Value;

        Toggle AddToggle(VisualElement parent, string caption, ConfigEntry<bool> setting, Func<bool> available)
        {
            var toggle = MakeCheckbox(caption, value =>
            {
                if (CartCargoScaling.CanConfigure && available())
                    setting.Value = value;
            });
            toggle.style.flexShrink = 0;
            parent.Add(toggle);
            Watch(toggle, () =>
            {
                SetCheckboxValue(toggle, RoomStateSync.Read(setting));
                SetControlEnabled(toggle, CartCargoScaling.CanConfigure && available());
            });
            return toggle;
        }
    }

    private static void AddChargingSettings(ScrollView page, UiText text, ItemUtilityRules rules)
    {
        var card = MakeCard();
        card.style.flexShrink = 0;
        page.Add(card);
        card.Add(MakeHeading(text["itemFreeCharging"]));
        AddOption(card, text["itemFreeChargingToggle"], rules.FreeCharging, rules);
        AddHint(card, text["itemFreeChargingHint"]);

        var healing = MakeCard();
        healing.style.flexShrink = 0;
        page.Add(healing);
        healing.Add(MakeHeading(text["itemStationHealing"]));
        var enabled = AddOption(healing, text["itemStationHealingToggle"], rules.StationHealing, rules);
        var row = MakeControlRow(healing, text["itemStationHealingRate"]);
        var controls = MakeActionRow();
        controls.style.flexGrow = 1;
        controls.style.maxWidth = 262;
        controls.style.minWidth = 150;
        controls.style.flexWrap = Wrap.NoWrap;
        row.Add(controls);
        var rate = MakeNumberControl(string.Empty, rules.HealingPerSecond.Value,
            ItemUtilityRules.MinimumHealingPerSecond, ItemUtilityRules.MaximumHealingPerSecond, amount =>
            {
                if (rules.CanConfigure && rules.StationHealing.Value)
                    rules.HealingPerSecond.Value = amount;
            });
        rate.style.flexGrow = 1;
        rate.style.marginTop = 0;
        rate.labelElement.style.display = DisplayStyle.None;
        controls.Add(rate);
        var value = MakeLabel(text.Format("itemStationHealingValue", rate.value), BodyText, Ink);
        value.style.minWidth = 70;
        value.style.marginLeft = 8;
        controls.Add(value);
        rate.RegisterValueChangedCallback(change => value.text = text.Format("itemStationHealingValue", change.newValue));
        AddHint(healing, text["itemStationHealingHint"]);
        enabled.RegisterValueChangedCallback(_ => RefreshHealing());
        Watch(healing, RefreshHealing);

        void RefreshHealing()
        {
            SetSliderReadout(rate, value, RoomStateSync.Read(rules.HealingPerSecond),
                amount => text.Format("itemStationHealingValue", amount));
            SetControlEnabled(rate, rules.CanConfigure && rules.StationHealing.Value);
        }
    }

    private static void AddHint(VisualElement parent, string message)
    {
        var hint = MakeLabel(message, SmallText, Muted);
        hint.style.flexShrink = 0;
        hint.style.whiteSpace = WhiteSpace.Normal;
        hint.style.marginBottom = 5;
        parent.Add(hint);
    }

    private static Toggle AddOption(VisualElement parent, string caption, ConfigEntry<bool> setting, ItemUtilityRules rules,
        bool inverted = false)
    {
        var checkbox = MakeCheckbox(caption, enabled =>
        {
            if (rules.CanConfigure)
                setting.Value = enabled != inverted;
        });
        checkbox.style.marginRight = 12;
        checkbox.style.flexShrink = 0;
        parent.Add(checkbox);
        Watch(checkbox, SetCheckboxValueIfChanged);
        return checkbox;

        void SetCheckboxValueIfChanged()
        {
            var enabled = RoomStateSync.Read(setting);
            SetCheckboxValue(checkbox, enabled.HasValue ? enabled.Value != inverted : (bool?)null);
            SetControlEnabled(checkbox, rules.CanConfigure);
        }
    }

    private static void Watch(VisualElement element, Action refresh)
    {
        element.RegisterCallback<AttachToPanelEvent>(_ => refresh());
        element.schedule.Execute(refresh).Every(500);
    }
}
