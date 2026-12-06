using System;
using BepInEx.Configuration;
using RoomTools.Localization;
using RoomTools.UI.Controls;
using RoomTools.UI.Controls.Fields;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Buttons;
using static RoomTools.UI.Controls.Fields.SliderFields;
using static RoomTools.UI.Controls.Fields.ToggleFields;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Display;

internal sealed class LabelPage : VisualElement
{
    private const int CategoryWidth = 150;
    private const int DistanceWidth = 176;

    internal LabelPage(UiText text, LabelSettings settings, ShortcutCapture shortcuts, bool scanning)
    {
        var mode = scanning ? settings.Scan : settings.Always;
        style.flexGrow = 1;
        style.minHeight = 0;
        var scroll = MakeScrollView(page: true);
        Add(scroll);

        var controlsCard = new SectionCard();
        controlsCard.style.flexShrink = 0;
        scroll.Add(controlsCard);
        var header = MakeActionRow();
        header.style.minHeight = ControlHeight + 4;
        controlsCard.AddContent(header);
        AddSwitch(header, text[scanning ? "labelsEnableScan" : "labelsEnableAlways"], mode.Enabled);
        if (scanning)
        {
            var shortcut = AddLabeledControl(header, text["labelsScanShortcut"]);
            shortcut.style.marginRight = 16;
            shortcut.Add(shortcuts.CreateFixedField(text["labelsScanShortcut"], settings.ScanShortcut));

            var duration = AddLabeledControl(header, text["labelsDuration"]);
            AddSliderWithReadout(duration, settings.ScanDuration.Value, 1, 15,
                value => text.Format("labelsSeconds", value), value => settings.ScanDuration.Value = value, width: DistanceWidth);
        }

        var filters = MakeActionRow();
        filters.style.borderTopWidth = 1;
        filters.style.borderTopColor = Divider;
        filters.style.marginTop = 4;
        filters.style.paddingTop = 5;
        controlsCard.AddContent(filters);
        AddSwitch(filters, text["labelsHideTruckItems"], mode.HideTruckItems);
        AddSwitch(filters, text["labelsHideCartItems"], mode.HideCartItems);
        if (scanning)
            AddSwitch(filters, text["labelsShareDiscovery"], settings.ScanShareDiscovery);

        var heightRow = MakeActionRow();
        heightRow.style.marginTop = 4;
        controlsCard.AddContent(heightRow);
        var heightGroup = AddLabeledControl(heightRow, text["labelsHeight"]);
        var (heightSlider, heightReadout) = AddSliderWithReadout(heightGroup, settings.HeightOffset.Value, -100, 200,
            value => text.Format("labelsCentimeters", value), value => settings.HeightOffset.Value = value,
            width: 176);
        var heightReset = MakeButton(text["labelsHeightReset"], () =>
        {
            settings.HeightOffset.Value = 0;
            heightSlider.SetValueWithoutNotify(0);
            heightReadout.text = text.Format("labelsCentimeters", 0);
        });
        heightReset.style.marginLeft = 8;
        heightRow.Add(heightReset);

        var categoriesCard = new SectionCard(text["labelsTargets"]);
        categoriesCard.style.flexShrink = 0;
        scroll.Add(categoriesCard);
        for (int index = 0; index < mode.Categories.Length; index++)
            AddCategory(categoriesCard.Body, text, mode.Categories[index], (LabelSettings.Kind)index);
    }

    internal void CloseColorPickers() => this.Query<ColorPicker>().ForEach(picker => picker.Close());

    // 每个类别独立保存设置，关掉类别时保留已选的标签细节。
    private void AddCategory(VisualElement parent, UiText text, LabelSettings.Category category, LabelSettings.Kind kind)
    {
        var section = MakeActionRow();
        section.style.alignItems = Align.FlexStart;
        section.style.flexShrink = 0;
        section.style.borderTopWidth = 1;
        section.style.borderTopColor = Divider;
        section.style.paddingTop = section.style.paddingBottom = 5;
        parent.Add(section);

        var categoryControls = MakeActionRow();
        categoryControls.style.flexWrap = Wrap.NoWrap;
        categoryControls.style.width = CategoryWidth;
        categoryControls.style.maxWidth = Length.Percent(100);
        categoryControls.style.flexShrink = 0;
        categoryControls.style.paddingRight = 16;
        section.Add(categoryControls);
        var categoryName = MakeLabel(text[category.Caption], BodyText, Ink);
        categoryName.style.flexGrow = 1;
        categoryName.tooltip = categoryName.text;
        Truncate(categoryName);
        categoryControls.Add(categoryName);
        var enabled = MakeSwitch(string.Empty, category.Enabled.Value, value => category.Enabled.Value = value);
        enabled.tooltip = categoryName.text;
        categoryControls.Add(enabled);

        var options = new VisualElement();
        options.style.flexGrow = 1;
        options.style.flexBasis = 300;
        options.style.maxWidth = Length.Percent(100);
        options.style.minWidth = 0;
        section.Add(options);
        var details = MakeActionRow();
        options.Add(details);
        AddSwitch(details, text["labelsThroughWalls"], category.ThroughWalls);
        foreach (var (field, setting) in category.Details)
        {
            string caption = field switch
            {
                LabelSettings.Detail.Health => "labelsHealth",
                LabelSettings.Detail.Status => "labelsStatus",
                LabelSettings.Detail.Value => "labelsValue",
                LabelSettings.Detail.Battery => "itemBattery",
                _ => "labelsDistance"
            };
            var option = AddSwitch(details, text[caption], setting);
            if (kind == LabelSettings.Kind.Enemy && field == LabelSettings.Detail.Health)
                option.tooltip = text["labelsEnemyHealthHint"];
        }

        var controls = MakeActionRow();
        controls.style.marginTop = 3;
        options.Add(controls);
        var range = AddLabeledControl(controls, text["labelsMaxDistance"]);
        range.style.marginRight = 14;
        var (distance, _) = AddSliderWithReadout(range, category.Distance.Value, 5, 150,
            value => text.Format("sceneItemDistance", value), value => category.Distance.Value = value, width: DistanceWidth);
        distance.tooltip = text["labelsMaxDistance"];

        LabelSettings.Category.TryReadColor((string)category.TextColor.DefaultValue, out var defaultColor);
        var picker = new ColorPicker(text, this, text["labelsTextColor"], category.Tint, defaultColor, color =>
        {
            string value = "#" + ColorUtility.ToHtmlStringRGB(color);
            if (!string.Equals(category.TextColor.Value, value, StringComparison.OrdinalIgnoreCase))
                category.TextColor.Value = value;
        });
        picker.style.flexShrink = 0;
        picker.style.maxWidth = Length.Percent(100);
        controls.Add(picker);

        RefreshEnabled(enabled.value);
        enabled.RegisterValueChangedCallback(change => RefreshEnabled(change.newValue));

        void RefreshEnabled(bool value)
        {
            SetControlEnabled(details, value);
            SetControlEnabled(controls, value);
            if (!value)
                picker.Close();
        }
    }

    private static VisualElement AddLabeledControl(VisualElement parent, string caption)
    {
        var group = MakeActionRow();
        group.style.flexWrap = Wrap.NoWrap;
        group.style.maxWidth = Length.Percent(100);
        group.style.minHeight = ControlHeight;
        var label = MakeLabel(caption, BodyText, Ink);
        label.style.marginRight = 8;
        label.tooltip = caption;
        Truncate(label);
        group.Add(label);
        parent.Add(group);
        return group;
    }

    private static Toggle AddSwitch(VisualElement parent, string caption, ConfigEntry<bool> setting) =>
        AddCompactSwitch(parent, caption, setting.Value, value => setting.Value = value);
}
