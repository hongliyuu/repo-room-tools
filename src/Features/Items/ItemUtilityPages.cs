using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using BepInEx.Logging;
using RoomTools.Game;
using RoomTools.Localization;
using UnityEngine.UIElements;
using static RoomTools.UI.UiStyle;

namespace RoomTools.Features.Items;

internal static class ItemUtilityPages
{
    internal static ScrollView Battery(UiText text, ItemUtilityRules rules)
    {
        var page = MakeScrollView();
        var card = MakeCard();
        LimitWidth(card, 592);
        page.Add(card);
        card.Add(MakeHeading(text["itemUnlimitedBattery"]));
        var categories = MakeActionRow();
        card.Add(categories);
        AddOption(categories, text["itemBatteryTools"], rules.Tools, rules);
        AddOption(categories, text["itemBatteryWeapons"], rules.Weapons, rules);
        AddOption(categories, text["itemBatteryDrones"], rules.Drones, rules);
        AddOption(categories, text["itemDriveableVehicles"], rules.Vehicles, rules);
        return page;
    }

    internal static ScrollView Vehicles(UiText text, ItemUtilityRules rules, ManualLogSource logger, Action<string, bool> notify)
    {
        var page = MakeScrollView();
        var roster = MakeCard();
        LimitWidth(roster, 592);
        page.Add(roster);
        roster.Add(MakeHeading(text["sceneVehicles"]));
        var list = new VisualElement();
        roster.Add(list);
        var empty = MakeLabel(string.Empty, SmallText, Muted);
        roster.Add(empty);
        PhysGrabObject[] snapshot = Array.Empty<PhysGrabObject>();
        var entries = new List<(PhysGrabObject Object, Button Move)>();
        Watch(roster, RefreshVehicles);

        var cargo = MakeCard();
        LimitWidth(cargo, 592);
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
        Watch(range, () => SetControlEnabled(range, rules.CanConfigure));
        AddHint(cargo, text["itemCargoRangeHint"]);
        AddOption(cargo, text["itemCargoValueUnlimited"], rules.UseOriginalCargoValueLimit, rules, inverted: true);
        AddHint(cargo, text["itemCargoValueHint"]);
        AddOption(cargo, text["itemCargoOversize"], rules.LimitSize, rules, inverted: true);
        AddHint(cargo, text["itemCargoSizeHint"]);

        var hover = MakeCard();
        LimitWidth(hover, 592);
        page.Add(hover);
        hover.Add(MakeHeading(text["itemVehicleHover"]));
        var categories = MakeActionRow();
        hover.Add(categories);
        AddOption(categories, text["itemHandCarts"], rules.HoverCarts, rules);
        AddOption(categories, text["itemDriveableVehicles"], rules.HoverVehicles, rules);
        AddHint(hover, text["itemVehicleHoverHint"]);
        return page;

        void RefreshVehicles()
        {
            var vehicles = SceneItems.CanRead
                ? UnityEngine.Object.FindObjectsByType<PhysGrabObject>(UnityEngine.FindObjectsSortMode.InstanceID)
                    .Where(obj => obj.TryGetComponent<PhysGrabCart>(out _) || obj.TryGetComponent<ItemVehicle>(out _)).ToArray()
                : Array.Empty<PhysGrabObject>();
            if (!snapshot.SequenceEqual(vehicles))
            {
                snapshot = vehicles;
                list.Clear();
                entries.Clear();
                foreach (var vehicle in vehicles)
                    AddVehicle(vehicle);
            }
            empty.style.display = vehicles.Length == 0 ? DisplayStyle.Flex : DisplayStyle.None;
            empty.text = text[SceneItems.CanRead ? "sceneVehiclesEmpty" : "sceneItemsOutside"];
            bool canMove = SceneItems.CanMoveItems;
            foreach (var (obj, button) in entries)
            {
                string? blocked = canMove ? SceneItems.VehicleBlockReason(obj) : "sceneItemMoveUnavailable";
                SetControlEnabled(button, blocked == null);
                button.tooltip = blocked == null ? button.text : text[blocked];
            }
        }

        void AddVehicle(PhysGrabObject vehicle)
        {
            var row = new VisualElement();
            row.style.flexShrink = 0;
            row.style.paddingTop = 4;
            row.style.paddingBottom = 4;
            row.style.borderBottomWidth = 1;
            row.style.borderBottomColor = Divider;
            var line = MakeActionRow();
            line.style.flexWrap = Wrap.NoWrap;
            row.Add(line);
            string kind = text[vehicle.TryGetComponent<ItemVehicle>(out _) ? "itemDriveableVehicles" : "itemHandCarts"];
            string name = vehicle.TryGetComponent<ItemAttributes>(out var attrs) && attrs.item
                ? text.LocalizedName(attrs.item.itemNameLocalized, attrs.item.itemName) : kind;
            var title = MakeLabel(text.Format("sceneVehicleName", name, entries.Count + 1), BodyText, Ink);
            title.style.flexGrow = 1;
            title.style.marginRight = 8;
            Truncate(title);
            line.Add(title);
            var move = MakeButton(text["sceneItemMove"], () => MoveVehicle(vehicle), Surface, Accent);
            move.style.flexShrink = 0;
            line.Add(move);
            list.Add(row);
            entries.Add((vehicle, move));
        }

        void MoveVehicle(PhysGrabObject vehicle)
        {
            string? errorKey;
            try
            {
                errorKey = SceneItems.TryMoveToHost(vehicle, vehicle: true);
                if (errorKey == null)
                    logger.LogInfo($"Moved vehicle {vehicle.name} in front of the host.");
            }
            catch (Exception error)
            {
                errorKey = "sceneItemMoveUnavailable";
                logger.LogWarning($"Could not move a scene vehicle: {error}");
            }
            notify(text[errorKey ?? "sceneVehicleMoved"], errorKey == null);
            RefreshVehicles();
        }
    }

    internal static ScrollView Charging(UiText text, ItemUtilityRules rules)
    {
        var page = MakeScrollView();
        var card = MakeCard();
        LimitWidth(card, 592);
        page.Add(card);
        card.Add(MakeHeading(text["itemFreeCharging"]));
        AddOption(card, text["itemFreeChargingToggle"], rules.FreeCharging, rules);
        AddHint(card, text["itemFreeChargingHint"]);

        var healing = MakeCard();
        LimitWidth(healing, 592);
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
        return page;

        void RefreshHealing() => SetControlEnabled(rate, rules.CanConfigure && rules.StationHealing.Value);
    }

    private static void AddHint(VisualElement parent, string message)
    {
        var hint = MakeLabel(message, SmallText, Muted);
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
        parent.Add(checkbox);
        Watch(checkbox, SetCheckboxValueIfChanged);
        return checkbox;

        void SetCheckboxValueIfChanged()
        {
            bool enabled = setting.Value != inverted;
            if (checkbox.value != enabled)
                SetCheckboxValue(checkbox, enabled);
            SetControlEnabled(checkbox, rules.CanConfigure);
        }
    }

    private static void Watch(VisualElement element, Action refresh)
    {
        element.RegisterCallback<AttachToPanelEvent>(_ => refresh());
        element.schedule.Execute(refresh).Every(500);
    }
}
