using BepInEx.Configuration;
using RoomTools.Localization;
using RoomTools.UI.Controls.Fields;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Buttons;
using static RoomTools.UI.Controls.Fields.SliderFields;
using static RoomTools.UI.Controls.Fields.TextFields;
using static RoomTools.UI.Controls.Fields.ToggleFields;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Display;

internal static class LabelPages
{
    internal static ScrollView Build(UiText text, LabelSettings settings, ShortcutCapture shortcutCapture, bool scanning)
    {
        const int headerRowHeight = 36;
        var mode = scanning ? settings.Scan : settings.Always;
        var page = MakeScrollView(page: true);
        var controls = MakeCard();
        controls.style.flexShrink = 0;
        page.Add(controls);
        var header = MakeActionRow();
        header.style.justifyContent = Justify.SpaceBetween;
        controls.Add(header);
        AddSwitch(header, text[scanning ? "labelsEnableScan" : "labelsEnableAlways"], mode.Enabled);
        if (scanning)
        {
            var hint = MakeLabel(string.Empty, SmallText, Muted);
            hint.style.whiteSpace = WhiteSpace.Normal;
            hint.style.display = DisplayStyle.None;
            var options = MakeActionRow();
            options.style.maxWidth = Length.Percent(100);
            header.Add(options);
            var shortcutRow = MakeActionRow();
            shortcutRow.style.flexWrap = Wrap.NoWrap;
            shortcutRow.style.height = headerRowHeight;
            shortcutRow.style.marginRight = 12;
            options.Add(shortcutRow);
            var shortcutLabel = MakeLabel(text["labelsScanShortcut"], BodyText, Ink);
            Truncate(shortcutLabel);
            shortcutLabel.style.marginRight = 8;
            shortcutRow.Add(shortcutLabel);
            shortcutRow.Add(shortcutCapture.CreateButton(settings.ScanShortcut, hint, 72));
            var durationRow = MakeActionRow();
            durationRow.style.flexWrap = Wrap.NoWrap;
            durationRow.style.height = headerRowHeight;
            var durationLabel = MakeLabel(text["labelsDuration"], BodyText, Ink);
            Truncate(durationLabel);
            durationLabel.tooltip = text["labelsDuration"];
            durationRow.Add(durationLabel);
            var duration = AddSlider(durationRow, text, settings.ScanDuration, 1, 15, "labelsSeconds", 132);
            duration.style.minWidth = 100;
            options.Add(durationRow);
            controls.Add(hint);
        }
        var categories = MakeCard();
        categories.style.flexShrink = 0;
        page.Add(categories);
        categories.Add(MakeHeading(text["labelsTargets"]));
        var filters = MakeActionRow();
        categories.Add(filters);
        var hideTruck = AddSwitch(filters, text["labelsHideTruckItems"], mode.HideTruckItems);
        hideTruck.style.marginRight = 12;
        AddSwitch(filters, text["labelsHideCartItems"], mode.HideCartItems);
        var palette = new LabelColorPalette(text);
        for (int index = 0; index < mode.Categories.Length; index++)
            AddCategory(categories, text, mode.Categories[index], (LabelSettings.Kind)index, palette, first: index == 0);
        return page;
    }

    private static void AddCategory(VisualElement parent, UiText text, LabelSettings.Category category,
        LabelSettings.Kind kind, LabelColorPalette palette, bool first)
    {
        const int rangeWidth = 140;
        const int colorWidth = 194;
        const int lineHeight = 36;
        var group = new VisualElement();
        group.style.flexShrink = 0;
        group.style.borderTopWidth = first ? 0 : 1;
        group.style.borderTopColor = Divider;
        group.style.paddingTop = group.style.paddingBottom = 3;
        parent.Add(group);
        var layout = MakeActionRow();
        group.Add(layout);
        var switches = MakeActionRow();
        switches.style.maxWidth = Length.Percent(100);
        layout.Add(switches);
        var enabled = AddSwitch(switches, text[category.Caption], category.Enabled);
        var walls = AddSwitch(switches, text["labelsThroughWalls"], category.ThroughWalls);
        var details = MakeActionRow();
        details.style.maxWidth = Length.Percent(100);
        switches.Add(details);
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
        controls.style.maxWidth = Length.Percent(100);
        controls.style.marginTop = 4;
        layout.Add(controls);
        var range = AddSlider(controls, text, category.Distance, 5, 150, "sceneItemDistance", rangeWidth);
        range.style.height = lineHeight;
        range.style.flexGrow = 1;
        AddColorPicker(controls, group, text, category, palette, colorWidth, lineHeight);
        RefreshEnabled(enabled.value);
        enabled.RegisterValueChangedCallback(change => RefreshEnabled(change.newValue));

        void RefreshEnabled(bool value)
        {
            SetControlEnabled(walls, value);
            SetControlEnabled(range, value);
            SetControlEnabled(details, value);
        }

    }

    private static void AddColorPicker(VisualElement parent, VisualElement group, UiText text, LabelSettings.Category category,
        LabelColorPalette palette, int width, int height)
    {
        var row = MakeActionRow();
        row.style.flexWrap = Wrap.NoWrap;
        row.style.flexShrink = 0;
        row.style.width = width;
        row.style.maxWidth = Length.Percent(100);
        row.style.height = height;
        row.style.paddingLeft = 12;
        parent.Add(row);

        var preview = MakeButton(string.Empty, null, Surface, Ink);
        preview.style.width = preview.style.height = 24;
        preview.style.minWidth = 24;
        preview.style.paddingLeft = preview.style.paddingRight = 0;
        preview.style.flexShrink = 0;
        preview.style.marginRight = 6;
        preview.tooltip = text["labelsOpenPalette"];
        row.Add(preview);

        var field = MakeTextField(83, TextAnchor.MiddleCenter);
        field.isDelayed = true;
        field.tooltip = text["labelsColorHint"];
        row.Add(field);
        var reset = MakeButton(text["labelsColorReset"], null, Surface, Muted);
        preview.clicked += () => palette.Toggle(group, category, Refresh);
        reset.clicked += () =>
        {
            category.TextColor.Value = (string)category.TextColor.DefaultValue;
            Refresh();
        };
        reset.style.marginLeft = 5;
        reset.style.width = 60;
        reset.style.paddingLeft = reset.style.paddingRight = 4;
        reset.tooltip = text["labelsColorResetHint"];
        row.Add(reset);

        field.RegisterValueChangedCallback(change =>
        {
            string value = change.newValue.Trim();
            if (!value.StartsWith("#", System.StringComparison.Ordinal))
                value = "#" + value;
            if (LabelSettings.Category.TryReadColor(value, out var color))
                category.TextColor.Value = "#" + ColorUtility.ToHtmlStringRGB(color);
            Refresh();
        });
        Refresh();

        void Refresh()
        {
            string color = "#" + ColorUtility.ToHtmlStringRGB(category.Tint);
            field.SetValueWithoutNotify(color);
            preview.style.backgroundColor = category.Tint;
            palette.Refresh(category);
            SetControlEnabled(reset, !string.Equals(color, category.TextColor.DefaultValue as string,
                System.StringComparison.OrdinalIgnoreCase));
        }
    }

    private static Toggle AddSwitch(VisualElement parent, string caption, ConfigEntry<bool> setting)
    {
        return AddCompactSwitch(parent, caption, setting.Value, value => setting.Value = value);
    }

    private static VisualElement AddSlider(VisualElement parent, UiText text, ConfigEntry<int> setting, int min, int max,
        string unit, int width = 156)
    {
        var controls = MakeActionRow();
        controls.style.flexWrap = Wrap.NoWrap;
        controls.style.width = width;
        controls.style.maxWidth = Length.Percent(100);
        parent.Add(controls);
        var slider = MakeNumberControl(string.Empty, setting.Value, min, max, value => setting.Value = value);
        slider.style.flexGrow = 1;
        slider.style.minWidth = 40;
        slider.style.marginTop = 0;
        slider.labelElement.style.display = DisplayStyle.None;
        slider.tooltip = text[unit == "labelsSeconds" ? "labelsDuration" : "labelsMaxDistance"];
        controls.Add(slider);
        var value = MakeLabel(text.Format(unit, slider.value), BodyText, Ink);
        value.style.width = 58;
        value.style.unityTextAlign = TextAnchor.MiddleRight;
        controls.Add(value);
        slider.RegisterValueChangedCallback(change => value.text = text.Format(unit, change.newValue));
        return controls;
    }
}
