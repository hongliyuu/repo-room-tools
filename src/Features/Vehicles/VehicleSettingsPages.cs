using System;
using BepInEx.Configuration;
using RoomTools.Features.Items;
using RoomTools.Game;
using RoomTools.Localization;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Fields.SliderFields;
using static RoomTools.UI.Controls.Fields.ToggleFields;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Vehicles;

internal static class VehicleSettingsPages
{
    internal static ScrollView Vehicles(UiText text, VehicleRules rules, BatteryRules battery)
    {
        var page = MakeScrollView(page: true);
        var driving = MakeCard();
        driving.style.flexShrink = 0;
        page.Add(driving);
        AddOption(driving, text["itemVehicleUnlimitedBattery"], battery.Vehicles, () => battery.CanConfigure);
        AddOption(driving, text["vehicleLift"], rules.DrivingLift, () => rules.CanConfigure);
        AddHint(driving, text["vehicleLiftHint"]);

        var cargo = MakeCard();
        cargo.style.flexShrink = 0;
        page.Add(cargo);
        cargo.Add(MakeHeading(text["itemCargo"]));
        var (range, rangeValue) = AddSliderRow(cargo, text["itemCargoRange"], rules.CargoRangeMultiplier.Value, 1,
            VehicleRules.MaximumCargoRangeMultiplier, FormatMultiplier, multiplier =>
            {
                if (rules.CanConfigure)
                    rules.CargoRangeMultiplier.Value = multiplier;
            }, first: true);
        Watch(range, () =>
        {
            SetSliderReadout(range, rangeValue, RoomStateSync.Read(rules.CargoRangeMultiplier), FormatMultiplier);
            SetControlEnabled(range, rules.CanConfigure);
        });
        AddHint(cargo, text["itemCargoRangeHint"]);
        AddOption(cargo, text["itemCargoValueUnlimited"], rules.UseOriginalCargoValueLimit, () => rules.CanConfigure, inverted: true);
        AddHint(cargo, text["itemCargoValueHint"]);
        AddOption(cargo, text["itemCargoOversize"], rules.LimitSize, () => rules.CanConfigure, inverted: true);
        AddHint(cargo, text["itemCargoSizeHint"]);

        var hover = MakeCard();
        hover.style.flexShrink = 0;
        page.Add(hover);
        hover.Add(MakeHeading(text["itemVehicleHover"]));
        var categories = MakeActionRow();
        categories.style.flexShrink = 0;
        hover.Add(categories);
        AddOption(categories, text["itemHandCarts"], rules.HoverCarts, () => rules.CanConfigure);
        AddOption(categories, text["itemDriveableVehicles"], rules.HoverVehicles, () => rules.CanConfigure);
        AddHint(hover, text["itemVehicleHoverHint"]);
        return page;

        static string FormatMultiplier(int amount) => $"×{amount}";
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
            var toggle = MakeSwitch(caption, value =>
            {
                if (CartCargoScaling.CanConfigure && available())
                    setting.Value = value;
            });
            toggle.style.flexShrink = 0;
            parent.Add(toggle);
            Watch(toggle, () =>
            {
                SetSwitchValue(toggle, RoomStateSync.Read(setting));
                SetControlEnabled(toggle, CartCargoScaling.CanConfigure && available());
            });
            return toggle;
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

    private static void AddOption(VisualElement parent, string caption, ConfigEntry<bool> setting, Func<bool> canConfigure,
        bool inverted = false)
    {
        var toggle = MakeSwitch(caption, enabled =>
        {
            if (canConfigure())
                setting.Value = enabled != inverted;
        });
        toggle.style.marginRight = 12;
        toggle.style.flexShrink = 0;
        parent.Add(toggle);
        Watch(toggle, SetSwitchValueIfChanged);

        void SetSwitchValueIfChanged()
        {
            var enabled = RoomStateSync.Read(setting);
            SetSwitchValue(toggle, enabled.HasValue ? enabled.Value != inverted : (bool?)null);
            SetControlEnabled(toggle, canConfigure());
        }
    }

    private static void Watch(VisualElement element, Action refresh)
    {
        element.RegisterCallback<AttachToPanelEvent>(_ => refresh());
        element.schedule.Execute(refresh).Every(500);
    }
}
