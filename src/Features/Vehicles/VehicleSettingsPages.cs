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
    // 车辆设置按驾驶、货舱和防坠分组，控件从房间读取生效值。
    internal static ScrollView Vehicles(UiText text, VehicleRules rules, VehicleCargoRules cargoRules, BatteryRules battery)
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
        var (range, rangeValue) = AddSliderRow(cargo, text["itemCargoRange"], cargoRules.CargoRangeMultiplier.Value, 1,
            VehicleCargoRules.MaximumCargoRangeMultiplier, FormatMultiplier, multiplier =>
            {
                if (cargoRules.CanConfigure)
                    cargoRules.CargoRangeMultiplier.Value = multiplier;
            }, first: true);
        Watch(range, () =>
        {
            SetSliderReadout(range, rangeValue, RoomStateSync.Read(cargoRules.CargoRangeMultiplier), FormatMultiplier);
            SetControlEnabled(range, cargoRules.CanConfigure);
        });
        AddHint(cargo, text["itemCargoRangeHint"]);
        AddOption(cargo, text["itemCargoValueUnlimited"], cargoRules.UseOriginalCargoValueLimit, () => cargoRules.CanConfigure, inverted: true);
        AddHint(cargo, text["itemCargoValueHint"]);
        AddOption(cargo, text["itemCargoOversize"], cargoRules.LimitSize, () => cargoRules.CanConfigure, inverted: true);
        AddHint(cargo, text["itemCargoSizeHint"]);
        AddOption(cargo, text["itemCargoAbsorbHeld"], cargoRules.AbsorbHeldItems, () => cargoRules.CanConfigure);
        AddHint(cargo, text["itemCargoAbsorbHeldHint"]);
        AddOption(cargo, text["itemCargoAbsorbCart"], cargoRules.AbsorbCartItems, () => cargoRules.CanConfigure);
        AddHint(cargo, text["itemCargoAbsorbCartHint"]);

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
        var generalOptions = MakeActionRow();
        general.Add(generalOptions);
        var shrink = AddToggle(generalOptions, text["itemCartShrinkCargo"], scaling.Enabled, () => scaling.Available);
        AddToggle(generalOptions, text["itemCartCrushEnemies"], scaling.CrushEnemies, () => CartCargoScaling.CanCrush);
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
            var category = AddToggle(row, text[rule.Caption], rule.Enabled, CanSetScale);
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
            var (slider, value) = AddSliderWithReadout(row, setting.Value, minimum, maximum, FormatValue, amount =>
                {
                    if (CartCargoScaling.CanConfigure && available())
                        setting.Value = amount;
                }, width: 168);
            slider.tooltip = tooltip ?? text["itemCartScalePercent"];
            value.style.minWidth = 48;
            value.style.unityTextAlign = UnityEngine.TextAnchor.MiddleRight;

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

        Toggle AddToggle(VisualElement parent, string caption, ConfigEntry<bool> setting, Func<bool> available) =>
            AddOption(parent, caption, setting, () => CartCargoScaling.CanConfigure && available());
    }

    private static void AddHint(VisualElement parent, string message)
    {
        var hint = MakeLabel(message, SmallText, Muted);
        hint.style.flexShrink = 0;
        hint.style.whiteSpace = WhiteSpace.Normal;
        hint.style.marginBottom = 5;
        parent.Add(hint);
    }

    // 写入前重新检查编辑权限，客机仍能看到房主下发的值。
    private static Toggle AddOption(VisualElement parent, string caption, ConfigEntry<bool> setting, Func<bool> canConfigure,
        bool inverted = false)
    {
        var toggle = AddCompactSwitch(parent, caption, setting.Value != inverted, enabled =>
        {
            if (canConfigure())
                setting.Value = enabled != inverted;
        });
        Watch(toggle, () =>
        {
            var enabled = RoomStateSync.Read(setting);
            SetSwitchValue(toggle, enabled.HasValue ? enabled.Value != inverted : (bool?)null);
            SetControlEnabled(toggle, canConfigure());
        });
        return toggle;
    }

    private static void Watch(VisualElement element, Action refresh)
    {
        element.RegisterCallback<AttachToPanelEvent>(_ => refresh());
        element.schedule.Execute(refresh).Every(500);
    }
}
