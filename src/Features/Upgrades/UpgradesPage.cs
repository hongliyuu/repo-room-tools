using System;
using System.Collections.Generic;
using BepInEx.Logging;
using RoomTools.Game;
using RoomTools.Localization;
using UnityEngine;
using UnityEngine.UIElements;
using UpgradeChange = System.ValueTuple<string, string, int, int, int, int>;
using static RoomTools.UI.Controls.Buttons;
using static RoomTools.UI.Controls.Fields.SliderFields;
using static RoomTools.UI.Controls.Fields.ToggleFields;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Upgrades;

internal sealed class UpgradesPage : VisualElement
{
    private readonly UiText text;
    private readonly TeamUpgrades upgrades;
    private readonly RoomStateSync roomState;
    private readonly ManualLogSource logger;
    private readonly RoomActivity activity;
    private readonly Row[] rows;
    private readonly Toggle sharing;
    private readonly Label notice;
    private readonly Label preview;
    private readonly Label feedback;
    private readonly Button apply;
    private bool editable;
    private bool hasPlayers;
    private bool rulesKnown;
    private bool sharingEdited;

    private sealed class Row
    {
        internal VisualElement Controls = null!;
        internal SliderInt Level = null!;
        internal SliderInt Limit = null!;
        internal Label Current = null!;
        internal Label Target = null!;
        internal Label Cap = null!;
        internal int? DraftLevel;
        internal bool LimitEdited;
        internal int Highest;
        internal int AppliedLimit;

        // The last slider stop represents the existing zero-valued unlimited setting.
        internal int SelectedLimit => Limit.value == Limit.highValue ? 0 : Limit.value;
    }

    internal UpgradesPage(UiText text, TeamUpgrades upgrades, RoomStateSync roomState, ManualLogSource logger, RoomActivity activity)
    {
        this.text = text;
        this.upgrades = upgrades;
        this.roomState = roomState;
        this.logger = logger;
        this.activity = activity;
        style.flexGrow = 1;
        style.minHeight = 0;
        Add(MakePageTitle(text["upgrades"]));
        sharing = MakeCheckbox(text["upgradeShareItem"], _ =>
        {
            sharingEdited = sharing!.value != upgrades.Shared;
            RefreshControls();
        });
        sharing.style.alignSelf = Align.FlexStart;
        Add(sharing);

        notice = MakeLabel(string.Empty, BodyText, Muted);
        notice.style.whiteSpace = WhiteSpace.Normal;
        Add(notice);

        var scroll = MakeScrollView(page: true);
        scroll.style.flexBasis = 0;
        Add(scroll);
        var table = MakeCard();
        scroll.Add(table);
        rows = new Row[TeamUpgrades.Attributes.Length];
        for (int i = 0; i < rows.Length; i++)
        {
            var attribute = TeamUpgrades.Attributes[i];
            var item = new Row();
            rows[i] = item;
            var line = MakeActionRow();
            line.style.alignItems = Align.FlexStart;
            line.style.paddingTop = line.style.paddingBottom = 4;
            line.style.borderTopWidth = i == 0 ? 0 : 1;
            line.style.borderTopColor = Divider;
            table.Add(line);

            var name = MakeLabel(text["upgrade" + attribute.Name], BodyText, Ink);
            name.style.width = 142;
            name.style.minHeight = 25;
            name.style.unityTextAlign = TextAnchor.MiddleLeft;
            Truncate(name);
            name.tooltip = name.text;
            line.Add(name);

            item.Controls = MakeActionRow();
            item.Controls.style.flexGrow = 1;
            item.Controls.style.flexBasis = 340;
            item.Controls.style.maxWidth = Length.Percent(100);
            line.Add(item.Controls);
            (item.Level, item.Target) = AddSlider(item.Controls, text["upgradeLevel"], attribute.Maximum);
            item.Current = MakeLabel("—", SmallText, Muted);
            item.Current.style.minWidth = 42;
            item.Current.style.marginRight = 9;
            item.Level.parent.style.flexBasis = 188;
            item.Level.parent.Add(item.Current);
            (item.Limit, item.Cap) = AddSlider(item.Controls, text["upgradeLimit"], attribute.Maximum + 1, minimum: 1);
            item.Level.RegisterValueChangedCallback(change =>
            {
                item.DraftLevel = change.newValue;
                RefreshControls();
            });
            item.Limit.RegisterValueChangedCallback(_ =>
            {
                item.LimitEdited = true;
                RefreshControls();
            });
        }

        var footer = MakeActionRow();
        footer.style.justifyContent = Justify.SpaceBetween;
        footer.style.paddingTop = 6;
        footer.style.flexShrink = 0;
        Add(footer);
        preview = MakeLabel(string.Empty, SmallText, Muted);
        preview.style.whiteSpace = WhiteSpace.Normal;
        preview.style.flexShrink = 1;
        footer.Add(preview);
        apply = MakeButton(text["upgradeApplyLevel"], Apply, ButtonTone.Primary);
        footer.Add(apply);
        feedback = MakeLabel(string.Empty, SmallText, Muted);
        feedback.style.whiteSpace = WhiteSpace.Normal;
        Add(feedback);
        RegisterCallback<AttachToPanelEvent>(_ => Refresh());
        Refresh();
    }

    private static (SliderInt Slider, Label Value) AddSlider(VisualElement parent, string caption, int maximum, int minimum = 0)
    {
        var group = MakeActionRow();
        group.style.flexGrow = 1;
        group.style.flexBasis = 152;
        group.style.maxWidth = Length.Percent(100);
        group.style.flexWrap = Wrap.NoWrap;
        group.style.paddingRight = 8;
        parent.Add(group);

        var label = MakeLabel(caption, SmallText, Muted);
        label.style.marginRight = 5;
        group.Add(label);
        var slider = MakeNumberControl(string.Empty, minimum, minimum, maximum);
        slider.name = caption;
        slider.tooltip = caption;
        slider.style.flexGrow = 1;
        slider.style.minWidth = 38;
        slider.style.marginTop = 0;
        slider.labelElement.style.display = DisplayStyle.None;
        group.Add(slider);
        var value = MakeLabel(string.Empty, SmallText, Ink);
        value.style.minWidth = 34;
        value.style.marginLeft = 4;
        group.Add(value);
        return (slider, value);
    }

    internal void Refresh()
    {
        bool canEdit = upgrades.CanEdit;
        bool reset = editable != canEdit;
        editable = canEdit;
        hasPlayers = false;
        bool localRules = RoomControls.CurrentRoom == null || RoomControls.HostRoom != null;
        var hostRules = localRules ? null : roomState.UpgradeRules;
        rulesKnown = localRules || hostRules != null;
        if (reset)
            ClearDraft();
        if (!sharingEdited)
            SetCheckboxValue(sharing, localRules ? upgrades.Shared : hostRules?[0] == 1);
        sharing.showMixedValue = !rulesKnown;

        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            var range = upgrades.Read(i);
            hasPlayers |= range.Players > 0;
            row.Highest = range.High;
            row.AppliedLimit = localRules ? upgrades.GetRule(i).Limit : hostRules?[i + 1] ?? 0;
            row.Current.text = range.Players == 0 ? "—" : range.Low == range.High ? $"{range.High}" : $"{range.Low}–{range.High}";
            row.Current.tooltip = text.Format("upgradeCurrentLevel", row.Current.text);
            if (!row.LimitEdited)
                row.Limit.SetValueWithoutNotify(row.AppliedLimit > 0 ? row.AppliedLimit : row.Limit.highValue);
        }

        notice.text = !localRules ? text[rulesKnown ? "upgradeHostOnly" : "upgradeHostPending"]
            : TeamUpgrades.Instance == null ? text["upgradeUnavailable"]
            : !TeamUpgrades.InRun ? text["upgradeOutsideRun"]
            : !editable || !hasPlayers ? text["upgradeWaiting"] : string.Empty;
        notice.style.display = notice.text.Length == 0 ? DisplayStyle.None : DisplayStyle.Flex;
        RefreshControls();
    }

    private void RefreshControls()
    {
        bool ready = editable && hasPlayers;
        SetControlEnabled(sharing, ready);
        bool changed = sharingEdited;
        var reductions = new List<string>();
        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            int limit = row.SelectedLimit;
            int maximum = limit > 0 ? limit : TeamUpgrades.Attributes[i].Maximum;
            int target = Math.Min(row.DraftLevel ?? row.Highest, maximum);
            // Clamp silently before lowering highValue so UI Toolkit does not emit a user edit.
            if (row.Level.value > maximum)
                row.Level.SetValueWithoutNotify(maximum);
            row.Level.highValue = maximum;
            if (row.Level.value != target)
                row.Level.SetValueWithoutNotify(target);
            row.Cap.text = !rulesKnown ? "—" : limit == 0 ? text["upgradeUnlimited"] : $"{limit}";
            bool limitEdited = row.LimitEdited && limit != row.AppliedLimit;
            bool reducesLevel = row.DraftLevel.HasValue ? target < row.Highest
                : limitEdited && limit > 0 && limit < row.Highest;
            row.Target.text = row.DraftLevel.HasValue || reducesLevel ? $"{target} ←" : string.Empty;
            changed |= row.DraftLevel.HasValue || limitEdited;
            if (reducesLevel)
                reductions.Add(text["upgrade" + TeamUpgrades.Attributes[i].Name]);
            SetControlEnabled(row.Controls, ready);
        }
        preview.text = reductions.Count > 0 ? text.Format("upgradeReductions", string.Join(", ", reductions)) : string.Empty;
        preview.style.display = reductions.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        SetControlEnabled(apply, changed && ready);
    }

    private void Apply()
    {
        var edits = Array.ConvertAll(rows, row => (
            row.DraftLevel.HasValue ? (int?)row.Level.value : null,
            row.LimitEdited && row.SelectedLimit != row.AppliedLimit ? (int?)row.SelectedLimit : null));
        bool sharedBefore = upgrades.Shared;
        var before = new (int Low, int High, int Limit)[rows.Length];
        for (int i = 0; i < rows.Length; i++)
            before[i] = ReadValues(i);
        bool applied = false;
        try
        {
            applied = upgrades.Apply(sharing.value, edits);
        }
        catch (Exception error)
        {
            logger.LogError($"Team upgrade operation failed: {error}");
        }

        var changes = new List<UpgradeChange>();
        if (sharedBefore != upgrades.Shared)
        {
            int previous = sharedBefore ? 1 : 0;
            int current = upgrades.Shared ? 1 : 0;
            changes.Add(("", "upgradeShareItem", previous, previous, current, current));
        }
        for (int i = 0; i < rows.Length; i++)
        {
            var previous = before[i];
            var current = ReadValues(i);
            string attribute = "upgrade" + TeamUpgrades.Attributes[i].Name;
            if (previous.Low != current.Low || previous.High != current.High)
                changes.Add((attribute, "upgradeLevel", previous.Low, previous.High, current.Low, current.High));
            if (previous.Limit != current.Limit)
                changes.Add((attribute, "upgradeLimit", previous.Limit, previous.Limit, current.Limit, current.Limit));
        }
        activity.AddUpgradeAction(applied, changes.ToArray());

        if (applied)
            ClearDraft();
        Refresh();
        feedback.text = text[applied ? "upgradeRuleApplied" : "upgradeApplyFailed"];
        feedback.style.color = applied ? Positive : Danger;
    }

    private (int Low, int High, int Limit) ReadValues(int index)
    {
        var (low, high, _) = upgrades.Read(index);
        return (low, high, upgrades.GetRule(index).Limit);
    }

    private void ClearDraft()
    {
        sharingEdited = false;
        foreach (var row in rows)
        {
            row.DraftLevel = null;
            row.LimitEdited = false;
        }
    }
}
