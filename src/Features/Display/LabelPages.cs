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
        int singleRowWidth = text.IsChinese ? 460 : 560;
        int optionsRowWidth = text.IsChinese ? 360 : 390;
        var mode = scanning ? settings.Scan : settings.Always;
        var page = MakeScrollView(page: true);
        var controls = MakeCard();
        controls.style.flexShrink = 0;
        page.Add(controls);
        var header = MakeActionRow();
        header.style.flexWrap = Wrap.NoWrap;
        header.style.justifyContent = Justify.SpaceBetween;
        header.style.height = headerRowHeight;
        header.style.flexShrink = 0;
        controls.Add(header);
        var enabled = AddCheckbox(header, text[scanning ? "labelsEnableScan" : "labelsEnableAlways"], mode.Enabled);
        enabled.style.height = headerRowHeight;
        VisualElement? options = null;
        if (scanning)
        {
            var hint = MakeLabel(string.Empty, SmallText, Muted);
            hint.style.whiteSpace = WhiteSpace.Normal;
            hint.style.display = DisplayStyle.None;
            options = MakeActionRow();
            options.style.flexWrap = Wrap.NoWrap;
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
        header.RegisterCallback<GeometryChangedEvent>(change =>
        {
            float width = change.newRect.width;
            if (width <= 0 || width == change.oldRect.width)
                return;

            bool singleRow = width >= singleRowWidth;
            bool stackOptions = width < optionsRowWidth;
            header.style.height = headerRowHeight * (singleRow ? 1 : stackOptions ? 3 : 2);
            header.style.flexDirection = singleRow ? FlexDirection.Row : FlexDirection.Column;
            header.style.alignItems = singleRow ? Align.Center : Align.FlexStart;
            header.style.justifyContent = singleRow ? Justify.SpaceBetween : Justify.FlexStart;
            if (options != null)
            {
                options.style.flexDirection = stackOptions ? FlexDirection.Column : FlexDirection.Row;
                options.style.alignItems = stackOptions ? Align.Stretch : Align.Center;
                options.style.width = stackOptions ? Length.Percent(100) : StyleKeyword.Auto;
            }
        });

        var categories = MakeCard();
        categories.style.flexShrink = 0;
        page.Add(categories);
        categories.Add(MakeHeading(text["labelsTargets"]));
        var filters = MakeActionRow();
        categories.Add(filters);
        var hideTruck = AddCheckbox(filters, text["labelsHideTruckItems"], mode.HideTruckItems);
        hideTruck.style.marginRight = 12;
        AddCheckbox(filters, text["labelsHideCartItems"], mode.HideCartItems);
        var palette = new LabelColorPalette(text);
        for (int index = 0; index < mode.Categories.Length; index++)
            AddCategory(categories, text, mode.Categories[index], (LabelSettings.Kind)index, palette, first: index == 0);
        return page;
    }

    private static void AddCategory(VisualElement parent, UiText text, LabelSettings.Category category,
        LabelSettings.Kind kind, LabelColorPalette palette, bool first)
    {
        int categoryWidth = text.IsChinese ? 68 : 120;
        int toggleWidth = categoryWidth + (text.IsChinese ? 87 : 106);
        int distanceOptionWidth = text.IsChinese ? 84 : 108;
        int extraOptionWidth = text.IsChinese ? 61 : 72;
        int detailsWidth = distanceOptionWidth + 2 * extraOptionWidth;
        const int rangeWidth = 140;
        const int colorWidth = 194;
        const int columnGap = 12;
        int optionsWidth = toggleWidth + detailsWidth;
        const int controlsWidth = rangeWidth + colorWidth;
        const int lineHeight = 36;
        var group = new VisualElement();
        group.style.flexShrink = 0;
        group.style.borderTopWidth = first ? 0 : 1;
        group.style.borderTopColor = Divider;
        group.style.paddingTop = group.style.paddingBottom = 3;
        parent.Add(group);
        var layout = new VisualElement();
        layout.style.flexShrink = 0;
        group.Add(layout);
        var row = MakeActionRow();
        row.style.alignContent = Align.FlexStart;
        row.style.width = optionsWidth;
        row.style.maxWidth = Length.Percent(100);
        row.style.flexShrink = 0;
        layout.Add(row);
        var toggles = MakeActionRow();
        toggles.style.flexWrap = Wrap.NoWrap;
        toggles.style.width = toggleWidth;
        toggles.style.maxWidth = Length.Percent(100);
        toggles.style.height = lineHeight;
        toggles.style.flexShrink = 0;
        row.Add(toggles);
        var enabled = AddCheckbox(toggles, text[category.Caption], category.Enabled);
        enabled.style.width = categoryWidth;
        enabled.style.marginRight = 0;
        enabled.style.flexShrink = 0;
        enabled.style.minWidth = 0;
        var walls = AddCheckbox(toggles, text["labelsThroughWalls"], category.ThroughWalls);
        walls.style.minWidth = 0;
        walls.style.marginRight = 0;
        var details = MakeActionRow();
        details.style.width = detailsWidth;
        details.style.maxWidth = Length.Percent(100);
        details.style.flexWrap = Wrap.NoWrap;
        details.style.height = lineHeight;
        details.style.flexShrink = 0;
        row.Add(details);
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
            var option = AddCheckbox(details, text[caption], setting);
            option.style.width = field == LabelSettings.Detail.Distance ? distanceOptionWidth : extraOptionWidth;
            option.style.marginRight = 0;
            option.style.paddingLeft = option.style.paddingRight = 0;
            option.style.flexShrink = 0;
            if (option.Q<Label>(className: Toggle.textUssClassName) is { } label)
                label.style.whiteSpace = WhiteSpace.NoWrap;
            if (kind == LabelSettings.Kind.Enemy && field == LabelSettings.Detail.Health)
                option.tooltip = text["labelsEnemyHealthHint"];
        }

        var controls = MakeActionRow();
        controls.style.flexWrap = Wrap.NoWrap;
        controls.style.flexGrow = 1;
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

        layout.RegisterCallback<GeometryChangedEvent>(change =>
        {
            float width = change.newRect.width;
            if (width <= 0)
                return;
            bool inline = width >= optionsWidth + columnGap + controlsWidth;
            layout.style.flexDirection = inline ? FlexDirection.Row : FlexDirection.Column;
            layout.style.alignItems = inline ? Align.Center : Align.Stretch;
            controls.style.marginLeft = inline ? columnGap : 0;
            bool stackControls = width < controlsWidth;
            controls.style.flexDirection = stackControls ? FlexDirection.Column : FlexDirection.Row;
            controls.style.alignItems = stackControls ? Align.Stretch : Align.Center;
            range.style.width = stackControls ? Length.Percent(100) : new Length(rangeWidth);
            bool wrapDetails = width < detailsWidth;
            details.style.flexWrap = wrapDetails ? Wrap.Wrap : Wrap.NoWrap;
            details.style.height = wrapDetails ? lineHeight * 2 : lineHeight;

            // UI Toolkit can measure wrapped controls at a single line when the parent scrolls vertically.
            row.style.minHeight = (width >= optionsWidth ? 1 : wrapDetails ? 3 : 2) * lineHeight;
            controls.style.minHeight = stackControls ? lineHeight * 2 : lineHeight;
        });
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

    private static Toggle AddCheckbox(VisualElement parent, string caption, ConfigEntry<bool> setting)
    {
        var toggle = MakeCheckbox(caption, value => setting.Value = value);
        SetCheckboxValue(toggle, setting.Value);
        toggle.style.marginRight = 10;
        parent.Add(toggle);
        return toggle;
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
