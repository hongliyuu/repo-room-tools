using BepInEx.Configuration;
using RoomTools.Localization;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.UiStyle;

namespace RoomTools.Features.Display;

internal static class LabelPages
{
    internal static ScrollView Build(UiText text, LabelSettings settings, bool scanning)
    {
        var mode = scanning ? settings.Scan : settings.Always;
        var page = MakeScrollView();
        var controls = MakeCard();
        controls.style.flexShrink = 0;
        LimitWidth(controls, 660);
        page.Add(controls);
        AddCheckbox(controls, text[scanning ? "labelsEnableScan" : "labelsEnableAlways"], mode.Enabled);
        if (scanning)
        {
            var duration = MakeControlRow(controls, text["labelsDuration"]);
            AddSlider(duration, text, settings.ScanDuration, 1, 15, "labelsSeconds");
            var shortcut = MakeLabel(string.Empty, SmallText, Muted);
            shortcut.style.whiteSpace = WhiteSpace.Normal;
            controls.Add(shortcut);
            shortcut.RegisterCallback<AttachToPanelEvent>(_ => shortcut.text = text.Format("labelsScanHint",
                settings.ScanShortcut.Value.Serialize()));
        }

        var fields = MakeCard();
        fields.style.flexShrink = 0;
        LimitWidth(fields, 660);
        page.Add(fields);
        fields.Add(MakeHeading(text["labelsExtraInfo"]));
        var options = MakeActionRow();
        fields.Add(options);
        AddCheckbox(options, text["labelsDistance"], mode.Distance);
        AddCheckbox(options, text["labelsHealth"], mode.Health);
        AddCheckbox(options, text["labelsEnemyHealth"], mode.EnemyHealth).tooltip = text["labelsEnemyHealthHint"];
        AddCheckbox(options, text["labelsStatus"], mode.Status);
        AddCheckbox(options, text["labelsValue"], mode.Value);
        AddCheckbox(options, text["itemBattery"], mode.Battery);

        var categories = MakeCard();
        categories.style.flexShrink = 0;
        LimitWidth(categories, 660);
        page.Add(categories);
        categories.Add(MakeHeading(text["labelsTargets"]));
        var filters = MakeActionRow();
        categories.Add(filters);
        var hideTruck = AddCheckbox(filters, text["labelsHideTruckItems"], mode.HideTruckItems);
        hideTruck.style.marginRight = 12;
        AddCheckbox(filters, text["labelsHideCartItems"], mode.HideCartItems);
        var palette = new LabelColorPalette(text);
        for (int index = 0; index < mode.Categories.Length; index++)
            AddCategory(categories, text, mode.Categories[index], palette, first: index == 0);
        return page;
    }

    private static void AddCategory(VisualElement parent, UiText text, LabelSettings.Category category,
        LabelColorPalette palette, bool first)
    {
        const int toggleWidth = 232;
        const int rangeWidth = 156;
        const int colorWidth = 204;
        const int lineHeight = 36;
        var row = MakeControlRow(parent, string.Empty, first);
        row[0].RemoveFromHierarchy();
        row.style.alignContent = Align.FlexStart;
        row.style.justifyContent = Justify.FlexStart;
        var toggles = MakeActionRow();
        toggles.style.flexWrap = Wrap.NoWrap;
        toggles.style.width = toggleWidth;
        toggles.style.maxWidth = Length.Percent(100);
        toggles.style.height = lineHeight;
        toggles.style.flexShrink = 0;
        row.Add(toggles);
        var enabled = AddCheckbox(toggles, text[category.Caption], category.Enabled);
        enabled.style.width = 114;
        enabled.style.minWidth = 0;
        var walls = AddCheckbox(toggles, text["labelsThroughWalls"], category.ThroughWalls);
        walls.style.minWidth = 0;
        var range = AddSlider(row, text, category.Distance, 5, 150, "sceneItemDistance", rangeWidth);
        range.style.height = lineHeight;
        range.style.flexShrink = 0;
        AddColorPicker(row, text, category, palette, colorWidth, lineHeight);
        SetControlEnabled(walls, category.Enabled.Value);
        SetControlEnabled(range, category.Enabled.Value);
        enabled.RegisterValueChangedCallback(change =>
        {
            SetControlEnabled(walls, change.newValue);
            SetControlEnabled(range, change.newValue);
        });

        // UI Toolkit can measure wrapped controls at a single line when the parent scrolls vertically.
        row.RegisterCallback<GeometryChangedEvent>(change =>
        {
            float width = change.newRect.width;
            if (width <= 0)
                return;
            int lines = width >= toggleWidth + rangeWidth + colorWidth ? 1
                : width >= rangeWidth + colorWidth ? 2 : 3;
            row.style.minHeight = 10 + (first ? 0 : 1) + lineHeight * lines;
        });
    }

    private static void AddColorPicker(VisualElement parent, UiText text, LabelSettings.Category category,
        LabelColorPalette palette, int width, int height)
    {
        var row = MakeActionRow();
        row.style.flexWrap = Wrap.NoWrap;
        row.style.flexShrink = 0;
        row.style.width = width;
        row.style.maxWidth = Length.Percent(100);
        row.style.height = height;
        row.style.paddingLeft = 8;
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
        preview.clicked += () => palette.Toggle(parent, category, Refresh);
        reset.clicked += () =>
        {
            category.TextColor.Value = (string)category.TextColor.DefaultValue;
            Refresh();
        };
        reset.style.marginLeft = 5;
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
