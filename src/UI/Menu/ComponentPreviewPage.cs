using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using RoomTools.Localization;
using UnityEngine;
using UnityEngine.UIElements;
using RoomTools.UI.Controls.Fields;
using static RoomTools.UI.Controls.Buttons;
using static RoomTools.UI.Controls.Fields.SliderFields;
using static RoomTools.UI.Controls.Fields.DropdownFields;
using static RoomTools.UI.Controls.Fields.TextFields;
using static RoomTools.UI.Controls.Fields.ToggleFields;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Controls.SegmentedTabs;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.UI.Menu;

internal sealed class ComponentPreviewPage : VisualElement
{
    private readonly UiText text;
    private readonly ShortcutCapture shortcuts;
    private readonly ColorPicker colorPicker;
    private readonly Label notice;
    private IVisualElementScheduledItem? hideNotice;

    // 样例操作只改动当前页面的控件值，用游戏内渲染核对扁平样式。
    internal ComponentPreviewPage(UiText text, ShortcutCapture shortcuts)
    {
        this.text = text;
        this.shortcuts = shortcuts;
        style.flexGrow = 1;
        style.minHeight = 0;
        Add(MakePageTitle(text["componentPreview"]));

        var scroll = MakeScrollView(page: true);
        Add(scroll);
        Color sampleColor = new Color32(255, 77, 77, 255);
        colorPicker = new ColorPicker(text, this, text["previewLabelColor"], sampleColor, sampleColor);
        colorPicker.style.marginTop = 8;
        var gallery = MakeActionRow();
        gallery.style.alignItems = Align.Stretch;
        scroll.Add(gallery);
        gallery.Add(BuildButtons());
        gallery.Add(BuildType());
        gallery.Add(BuildInputs());
        gallery.Add(BuildSwitches());
        gallery.Add(BuildList());
        gallery.Add(BuildFeedback());

        notice = MakeLabel(string.Empty, 13, Positive);
        notice.style.display = DisplayStyle.None;
        notice.style.position = Position.Absolute;
        notice.style.top = 4;
        notice.style.alignSelf = Align.Center;
        notice.style.paddingLeft = notice.style.paddingRight = 14;
        notice.style.paddingTop = notice.style.paddingBottom = 8;
        notice.style.backgroundColor = PositiveBackground;
        Round(notice, 8);
        Add(notice);
        RegisterCallback<DetachFromPanelEvent>(_ => notice.style.display = DisplayStyle.None);
    }

    internal void CloseColorPicker() => colorPicker.Close();

    private VisualElement BuildButtons()
    {
        var section = Section("previewButtons");
        foreach (var (key, fill, hover, pressed, ink, edge) in new[]
        {
            ("previewPrimary", Theme.Tint, AccentHover, AccentPressed, Color.black, Color.clear),
            ("previewSecondary", SidebarBackground, Divider, Shade(SidebarBackground, 0.10f), Ink, Color.clear),
            ("previewOutline", Surface, SidebarBackground, Divider, Ink, Divider),
            ("previewDanger", RedFill, RedHover, RedPressed, Surface, Color.clear)
        })
        {
            var row = MakeActionRow();
            row.style.marginBottom = 2;
            var title = MakeLabel(text[key], 12, Muted);
            title.style.width = 64;
            row.Add(title);
            row.Add(MakeFlatButton(text["previewDefault"], ShowNotice, fill, ink, edge, hover, pressed));
            row.Add(ButtonSample(text["previewHover"], hover, ink, edge));
            row.Add(ButtonSample(text["previewPressed"], pressed, ink, edge));
            row.Add(ButtonSample(text["previewDisabled"], SidebarBackground, DisabledInk, Color.clear));
            section.Add(row);
        }
        return section;
    }

    private VisualElement BuildType()
    {
        var section = Section("previewTypography");
        var pageTitle = MakeLabel(text["labelsPage"], 24, Ink);
        pageTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
        section.Add(pageTitle);
        var groupTitle = MakeLabel(text["playersOnline"], 18, Ink);
        groupTitle.style.marginTop = 6;
        groupTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
        section.Add(groupTitle);
        section.Add(MakeLabel(text["previewBodySample"], 14, Ink));
        var regular = MakeLabel(text["previewFontRegular"], 14, Ink);
        var bold = MakeLabel(text["previewFontBold"], 14, Ink);
        bold.style.unityFontStyleAndWeight = FontStyle.Bold;
        var weights = MakeActionRow();
        weights.style.marginTop = 8;
        regular.style.marginRight = 16;
        weights.Add(regular);
        weights.Add(bold);
        section.Add(weights);
        var caption = MakeLabel(text["previewSampleData"], 12, Muted);
        caption.style.marginTop = 7;
        section.Add(caption);
        return section;
    }

    private VisualElement BuildInputs()
    {
        var section = Section("previewInputs");
        var search = MakeTextField(200, TextAnchor.MiddleLeft);
        search.textEdition.placeholder = text["sceneItemSearch"];
        search.tooltip = text["sceneItemSearch"];
        search.style.flexGrow = 1;
        search.style.minWidth = 125;
        search.style.marginRight = 8;
        var category = MakeDropdown(new List<string>
        {
            text["previewAll"], text["sceneItemsEquipment"], text["sceneItemsValuables"], text["vehicles"]
        }, 0, 120);
        category.tooltip = text["labelsTargets"];
        var filters = MakeActionRow();
        filters.Add(search);
        filters.Add(category);
        section.Add(filters);

        var distance = AddSlider(section, "labelsMaxDistance", "sceneItemDistance", 60, 5, 150);
        distance.style.marginTop = 8;
        var duration = AddSlider(section, "labelsDuration", "labelsSeconds", 5, 1, 15);
        var field = shortcuts.CreateFixedField(text["labelsScanShortcut"], new KeyboardShortcut(KeyCode.F));
        field.style.marginLeft = 8;
        duration.Add(field);
        return section;
    }


    private VisualElement BuildSwitches()
    {
        var section = Section("previewSwitches");
        var enabled = MakeSwitch(text["labelsEnableAlways"], true);
        section.Add(MakeSegmentedTabs(168, index => enabled.text = text[index == 0 ? "labelsEnableAlways" : "labelsEnableScan"],
            text["labelsAlways"], text["labelsScan"]));
        var throughWalls = MakeSwitch(text["labelsThroughWalls"], false);
        var disabled = MakeSwitch(text["labelsHealth"], false);
        SetControlEnabled(disabled, false);
        var switches = MakeActionRow();
        switches.style.marginTop = 10;
        foreach (var toggle in new[] { enabled, throughWalls, disabled })
        {
            toggle.style.marginRight = 12;
            switches.Add(toggle);
        }
        section.Add(switches);

        section.Add(colorPicker);

        return section;
    }


    private VisualElement BuildList()
    {
        var section = Section("previewList");
        AddRow(text["players"], text["loadPing"], text["labelsHealth"], heading: true);
        AddRow("Luna", "36 ms", "85 / 100", selected: true);
        AddRow("Milo", "72 ms", "60 / 100");
        AddRow("Nori", "104 ms", "100 / 100");
        return section;

        void AddRow(string name, string ping, string health, bool heading = false, bool selected = false)
        {
            var row = MakeTableRow(name, heading, selected, (ping, 78), (health, 78));
            section.Add(row);
        }
    }

    private VisualElement BuildFeedback()
    {
        var section = Section("previewFeedback");
        var status = MakeActionRow();
        var badge = MakeLabel(text["playersOnline"], 12, Positive);
        badge.style.backgroundColor = PositiveBackground;
        badge.style.paddingLeft = badge.style.paddingRight = 8;
        badge.style.paddingTop = badge.style.paddingBottom = 3;
        Round(badge, 5);
        status.Add(badge);
        var progress = MakeLabel(text.Format("loadProgress", 3, 4), 12, Muted);
        progress.style.marginLeft = 10;
        status.Add(progress);
        section.Add(status);

        var track = new VisualElement { pickingMode = PickingMode.Ignore };
        track.style.height = 5;
        track.style.marginTop = 7;
        track.style.marginBottom = 12;
        track.style.backgroundColor = SidebarBackground;
        Round(track, 3);
        var fill = new VisualElement { pickingMode = PickingMode.Ignore };
        fill.style.width = Length.Percent(75);
        fill.style.height = Length.Percent(100);
        fill.style.backgroundColor = Theme.Tint;
        Round(fill, 3);
        track.Add(fill);
        section.Add(track);

        var actions = MakeActionRow();
        section.Add(actions);
        bool confirming = false;
        var delete = MakeFlatButton(text["deleteSave"], null, RedFill, Surface, Color.clear, RedHover, RedPressed);
        var cancel = MakeFlatButton(text["cancel"], null, Surface, Ink, Divider);
        cancel.clicked += () => Confirm(false);
        delete.clicked += () =>
        {
            if (confirming)
            {
                Confirm(false);
                ShowNotice();
            }
            else
            {
                Confirm(true);
            }
        };
        actions.Add(delete);
        actions.Add(cancel);
        Confirm(false);
        return section;

        void Confirm(bool active)
        {
            confirming = active;
            delete.text = text[active ? "confirmDeleteSave" : "deleteSave"];
            cancel.style.display = active ? DisplayStyle.Flex : DisplayStyle.None;
        }
    }

    private VisualElement Section(string caption)
    {
        var section = new VisualElement();
        section.style.flexBasis = 340;
        section.style.flexGrow = 1;
        section.style.minWidth = 0;
        section.style.maxWidth = Length.Percent(100);
        section.style.marginRight = 8;
        section.style.marginBottom = 8;
        section.style.paddingLeft = section.style.paddingRight = 13;
        section.style.paddingTop = 9;
        section.style.paddingBottom = 9;
        section.style.backgroundColor = Surface;
        Round(section, 10);
        Outline(section);
        var title = MakeLabel(text[caption], 14, Ink);
        title.style.unityFontStyleAndWeight = FontStyle.Bold;
        title.style.marginBottom = 6;
        section.Add(title);
        return section;
    }

    private VisualElement AddSlider(VisualElement section, string caption, string format, int value, int min, int max)
    {
        var row = MakeActionRow();
        row.style.minHeight = 32;
        var label = MakeLabel(text[caption], 12, Ink);
        label.style.width = 96;
        row.Add(label);
        var slider = MakeNumberControl(string.Empty, value, min, max);
        slider.labelElement.style.display = DisplayStyle.None;
        slider.style.marginTop = 0;
        slider.style.minWidth = 60;
        slider.style.flexGrow = 1;
        slider.tooltip = text[caption];
        row.Add(slider);
        var readout = MakeLabel(text.Format(format, value), 12, Muted);
        readout.style.width = 52;
        readout.style.unityTextAlign = TextAnchor.MiddleRight;
        slider.RegisterValueChangedCallback(change => readout.text = text.Format(format, change.newValue));
        row.Add(readout);
        section.Add(row);
        return row;
    }


    private static Label ButtonSample(string caption, Color fill, Color ink, Color edge)
    {
        var label = MakeLabel(caption, 12, ink);
        StyleFlatButton(label, fill, ink, edge);
        return label;
    }


    private void ShowNotice()
    {
        notice.text = text["previewActionDone"];
        notice.style.display = DisplayStyle.Flex;
        hideNotice ??= notice.schedule.Execute(() => notice.style.display = DisplayStyle.None);
        hideNotice.ExecuteLater(2200);
    }
}
