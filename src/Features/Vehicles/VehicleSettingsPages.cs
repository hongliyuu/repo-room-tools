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
