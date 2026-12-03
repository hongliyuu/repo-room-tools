using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Logging;
using RoomTools.Features.Players;
using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI.Controls;
using UnityEngine.UIElements;
using UpgradeChange = System.ValueTuple<string, string, int, int, int, int>;
using static RoomTools.UI.Controls.Buttons;
using static RoomTools.UI.Controls.Fields.DropdownFields;
using static RoomTools.UI.Controls.Fields.SliderFields;
using static RoomTools.UI.Controls.Fields.ToggleFields;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Upgrades;

internal sealed class UpgradesPage : VisualElement
{
    private const int AttributeWidth = 136;
    private const int EditorWidth = 160;
    private const int WideTableWidth = AttributeWidth + 2 * EditorWidth + 48;
    private readonly UiText text;
    private readonly TeamUpgrades upgrades;
    private readonly RoomStateSync roomState;
    private readonly ManualLogSource logger;
    private readonly RoomActivity activity;
    private readonly Action<string, bool> notify;
    private readonly Row[] rows;
    private readonly Toggle sharing;
    private readonly Label notice;
    private readonly Label preview;
    private readonly Button apply;
    private readonly List<PlayerSummary> temporaryPlayers = new();
    private readonly DropdownField temporaryPlayer;
    private readonly DropdownField temporaryAttribute;
    private readonly SliderInt temporaryLevel;
    private readonly Label temporaryLevelValue;
    private readonly Button temporaryApply;
    private readonly Button temporaryClearAll;
    private readonly VisualElement temporaryList;
    private readonly List<(string Id, int Index, int Level)> temporaryListEntries = new();
    private bool temporaryListEditable;
    private string temporaryListNames = string.Empty;
    private string temporaryListNameCache = string.Empty;
    private int temporaryAttributeIndex;
    private int temporaryPlayerIndex;
    private int temporarySelectedActor;
    private string? temporarySelectedId;
    private int? temporaryDraft;
    private bool refreshingTemporary;
    private bool temporaryDragging;
    private bool editable;
    private bool hasPlayers;
    private bool rulesKnown;
    private bool sharingEdited;

    private sealed class Row
    {
        internal VisualElement Line = null!;
        internal VisualElement Controls = null!;
        internal Label LevelCaption = null!;
        internal Label LimitCaption = null!;
        internal SliderInt Level = null!;
        internal SliderInt Limit = null!;
        internal Label LevelValue = null!;
        internal Label Cap = null!;
        internal string CurrentRange = "—";
        internal int? DraftLevel;
        internal bool LimitEdited;
        internal int Highest;
        internal int AppliedLimit;

        // 滑条最后一格对应配置中的 0，表示不限。
        internal int SelectedLimit => Limit.value == Limit.highValue ? 0 : Limit.value;
    }

    internal UpgradesPage(UiText text, TeamUpgrades upgrades, RoomStateSync roomState, ManualLogSource logger,
        RoomActivity activity, Action<string, bool> notify)
    {
        this.text = text;
        this.upgrades = upgrades;
        this.roomState = roomState;
        this.logger = logger;
        this.activity = activity;
        this.notify = notify;
        style.flexGrow = 1;
        style.minHeight = 0;
        Add(MakePageTitle(text["upgrades"]));
        var sharingView = new VisualElement();
        sharingView.style.flexGrow = 1;
        sharingView.style.minHeight = 0;
        var temporaryView = new VisualElement();
        temporaryView.style.flexGrow = 1;
        temporaryView.style.minHeight = 0;
        temporaryView.style.display = DisplayStyle.None;
        var tabs = new TabStrip(0, index =>
        {
            sharingView.style.display = index == 0 ? DisplayStyle.Flex : DisplayStyle.None;
            temporaryView.style.display = index == 1 ? DisplayStyle.Flex : DisplayStyle.None;
            if (index == 1)
                RefreshTemporary();
        }, text["upgradeShareTab"], text["upgradeTemporaryTab"]);
        tabs.style.marginBottom = 8;
        Add(tabs);
        Add(sharingView);
        Add(temporaryView);
        sharing = MakeSwitch(text["upgradeShareItem"], _ =>
        {
            sharingEdited = sharing!.value != upgrades.Shared;
            RefreshControls();
        });
        sharing.style.alignSelf = Align.FlexStart;
        sharing.style.marginBottom = 8;
        sharingView.Add(sharing);

        notice = MakeLabel(string.Empty, BodyText, Muted);
        notice.style.whiteSpace = WhiteSpace.Normal;
        sharingView.Add(notice);

        var scroll = MakeScrollView(page: true);
        scroll.style.flexBasis = 0;
        sharingView.Add(scroll);
        var table = MakeCard();
        table.style.flexShrink = 0;
        scroll.Add(table);
        var header = MakeActionRow();
        header.style.flexWrap = Wrap.NoWrap;
        header.style.paddingLeft = header.style.paddingRight = 8;
        StyleTableHeader(header);
        header.Add(StyleAttribute(MakeTableHeaderLabel(text["upgradeAttribute"])));
        var headerColumns = MakeActionRow();
        headerColumns.style.flexWrap = Wrap.NoWrap;
        headerColumns.style.flexGrow = 1;
        headerColumns.style.flexBasis = 0;
        headerColumns.style.minWidth = 0;
        header.Add(headerColumns);
        headerColumns.Add(StyleColumn(MakeTableHeaderLabel(text["upgradeLevel"])));
        headerColumns.Add(StyleColumn(MakeTableHeaderLabel(text["upgradeLimit"])));
        table.Add(header);

        rows = new Row[TeamUpgrades.Attributes.Length];
        for (int i = 0; i < rows.Length; i++)
        {
            var attribute = TeamUpgrades.Attributes[i];
            var item = new Row();
            rows[i] = item;
            var line = item.Line = MakeActionRow();
            line.style.flexWrap = Wrap.NoWrap;
            StyleObjectListRow(line);
            table.Add(line);

            var name = StyleAttribute(MakeLabel(text["upgrade" + attribute.Name], BodyText, Ink));
            Truncate(name);
            name.tooltip = name.text;
            line.Add(name);

            item.Controls = MakeActionRow();
            item.Controls.style.flexWrap = Wrap.NoWrap;
            item.Controls.style.flexGrow = 1;
            item.Controls.style.minWidth = 0;
            line.Add(item.Controls);
            (item.Level, item.LevelValue, item.LevelCaption) = AddEditor(item.Controls, text["upgradeLevel"], 0, attribute.Maximum);
            (item.Limit, item.Cap, item.LimitCaption) = AddEditor(item.Controls, text["upgradeLimit"], 1, attribute.Maximum + 1);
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
        bool compactTable = true;
        Arrange(compactTable);
        table.RegisterCallback<GeometryChangedEvent>(evt =>
        {
            bool compact = evt.newRect.width < WideTableWidth;
            if (compactTable == compact)
                return;
            compactTable = compact;
            Arrange(compact);
        });

        var temporaryScroll = MakeScrollView(page: true);
        temporaryScroll.style.flexGrow = 1;
        temporaryView.Add(temporaryScroll);
        var temporaryCard = MakeCard();
        temporaryCard.style.marginBottom = 8;
        temporaryScroll.Add(temporaryCard);
        var temporaryTitle = MakeLabel(text["upgradeTemporary"], BodyText, Ink);
        temporaryTitle.style.marginBottom = 6;
        temporaryCard.Add(temporaryTitle);
        var temporaryRow = MakeActionRow();
        temporaryRow.style.flexWrap = Wrap.Wrap;
        temporaryCard.Add(temporaryRow);
        var playerCaption = MakeLabel(text["upgradeTemporaryPlayer"], SmallText, Muted);
        playerCaption.style.marginRight = 6;
        temporaryRow.Add(playerCaption);
        temporaryPlayer = MakeDropdown(new List<string> { text["upgradeTemporaryNone"] }, 0, 168);
        temporaryPlayer.style.marginRight = 16;
        temporaryRow.Add(temporaryPlayer);
        var attributeCaption = MakeLabel(text["upgradeTemporaryAttribute"], SmallText, Muted);
        attributeCaption.style.marginRight = 6;
        temporaryRow.Add(attributeCaption);
        var attributeNames = new List<string>();
        foreach (var attribute in TeamUpgrades.Attributes)
            attributeNames.Add(text["upgrade" + attribute.Name]);
        temporaryAttribute = MakeDropdown(attributeNames, 0, 150);
        temporaryAttribute.style.marginRight = 16;
        temporaryRow.Add(temporaryAttribute);
        var levelCaption = MakeLabel(text["upgradeTemporaryLevel"], SmallText, Muted);
        levelCaption.style.marginRight = 6;
        temporaryRow.Add(levelCaption);
        var levelControl = AddSliderWithReadout(temporaryRow, 0, 0, 100,
            value => value.ToString(), value =>
            {
                if (refreshingTemporary)
                    return;
                temporaryDraft = value;
                RefreshTemporary();
            }, width: 180);
        temporaryLevel = levelControl.Slider;
        temporaryLevelValue = levelControl.Readout;
        temporaryLevel.RegisterCallback<PointerDownEvent>(_ => temporaryDragging = true);
        temporaryLevel.RegisterCallback<PointerUpEvent>(_ =>
        {
            temporaryDragging = false;
            temporaryDraft = temporaryLevel.value;
            RefreshTemporary();
        });
        temporaryLevel.RegisterCallback<PointerCaptureOutEvent>(_ => temporaryDragging = false);
        levelControl.Slider.parent.style.marginRight = 8;
        temporaryApply = MakeButton(text["upgradeTemporaryApply"], ApplyTemporary);
        temporaryApply.style.marginLeft = 8;
        temporaryRow.Add(temporaryApply);
        var temporaryListCard = MakeCard();
        temporaryScroll.Add(temporaryListCard);
        var listHeader = MakeActionRow();
        listHeader.style.justifyContent = Justify.SpaceBetween;
        listHeader.Add(MakeLabel(text["upgradeTemporaryList"], BodyText, Ink));
        temporaryClearAll = MakeButton(text["upgradeTemporaryClearAll"], ClearAllTemporary);
        listHeader.Add(temporaryClearAll);
        temporaryListCard.Add(listHeader);
        temporaryList = new VisualElement();
        temporaryListCard.Add(temporaryList);
        temporaryPlayer.RegisterValueChangedCallback(_ =>
        {
            if (refreshingTemporary)
                return;
            temporaryDraft = null;
            temporaryPlayerIndex = temporaryPlayer.index;
            if (temporaryPlayerIndex >= 0 && temporaryPlayerIndex < temporaryPlayers.Count)
            {
                var selected = temporaryPlayers[temporaryPlayerIndex];
                temporarySelectedActor = selected.ActorNumber;
                temporarySelectedId = PlayerId(selected);
            }
            else
            {
                temporarySelectedActor = 0;
                temporarySelectedId = null;
            }
            RefreshTemporary();
        });
        temporaryAttribute.RegisterValueChangedCallback(_ =>
        {
            if (refreshingTemporary)
                return;
            temporaryDraft = null;
            RefreshTemporary();
        });

        var footer = MakeActionRow();
        footer.style.justifyContent = Justify.SpaceBetween;
        footer.style.paddingTop = 6;
        footer.style.flexShrink = 0;
        sharingView.Add(footer);
        preview = MakeLabel(string.Empty, SmallText, Warning);
        preview.style.whiteSpace = WhiteSpace.Normal;
        preview.style.flexGrow = 1;
        preview.style.flexBasis = 180;
        footer.Add(preview);
        apply = MakeButton(text["upgradeApplyLevel"], Apply, ButtonTone.Primary);
        apply.style.marginLeft = StyleKeyword.Auto;
        footer.Add(apply);
        RegisterCallback<AttachToPanelEvent>(_ => Refresh());
        Refresh();

        void Arrange(bool compact)
        {
            var basis = compact ? new StyleLength(StyleKeyword.Auto) : new StyleLength(0f);
            headerColumns.style.display = compact ? DisplayStyle.None : DisplayStyle.Flex;
            foreach (var row in rows)
            {
                row.Line.style.flexDirection = compact ? FlexDirection.Column : FlexDirection.Row;
                row.Line.style.alignItems = compact ? Align.Stretch : Align.Center;
                row.Controls.style.flexDirection = compact ? FlexDirection.Column : FlexDirection.Row;
                row.Controls.style.alignItems = compact ? Align.Stretch : Align.Center;
                row.Controls.style.flexBasis = basis;
                row.LevelCaption.style.display = row.LimitCaption.style.display = compact ? DisplayStyle.Flex : DisplayStyle.None;
                row.LevelCaption.parent.style.flexBasis = row.LimitCaption.parent.style.flexBasis = basis;
            }
        }
    }

    private static Label StyleAttribute(Label label)
    {
        label.style.width = AttributeWidth;
        label.style.maxWidth = Length.Percent(100);
        label.style.flexShrink = 0;
        return label;
    }

    private static T StyleColumn<T>(T column) where T : VisualElement
    {
        column.style.flexGrow = 1;
        column.style.flexBasis = 0;
        column.style.minWidth = 0;
        column.style.paddingRight = 8;
        return column;
    }

    // 草稿需要在拖动期间实时更新，提交统一由页脚按钮处理。
    private static (SliderInt Slider, Label Value, Label Caption) AddEditor(VisualElement parent, string caption, int minimum, int maximum)
    {
        var group = StyleColumn(MakeActionRow());
        group.style.flexWrap = Wrap.NoWrap;
        parent.Add(group);
        var label = MakeLabel(caption, SmallText, Muted);
        label.style.width = 52;
        label.style.flexShrink = 0;
        group.Add(label);
        var (slider, value) = AddSliderWithReadout(group, minimum, minimum, maximum, amount => amount.ToString(),
            changed: null, width: EditorWidth);
        slider.parent.style.flexGrow = 1;
        slider.parent.style.flexBasis = 0;
        value.style.width = 86;
        value.style.flexShrink = 0;
        Truncate(value);
        slider.tooltip = caption;
        return (slider, value, label);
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
            SetSwitchValue(sharing, localRules ? upgrades.Shared : hostRules == null ? null : hostRules[0] == 1);

        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            var range = upgrades.Read(i);
            hasPlayers |= range.Players > 0;
            row.Highest = range.High;
            row.AppliedLimit = localRules ? upgrades.GetRule(i).Limit : hostRules?[i + 1] ?? 0;
            row.CurrentRange = range.Players == 0 ? "—" : range.Low == range.High ? $"{range.High}" : $"{range.Low}–{range.High}";
            if (!row.LimitEdited)
                row.Limit.SetValueWithoutNotify(row.AppliedLimit > 0 ? row.AppliedLimit : row.Limit.highValue);
        }

        notice.text = !localRules ? text[rulesKnown ? "upgradeHostOnly" : "upgradeHostPending"]
            : TeamUpgrades.Instance == null ? text["upgradeUnavailable"]
            : !TeamUpgrades.InRun ? text["upgradeOutsideRun"]
            : !editable || !hasPlayers ? text["upgradeWaiting"] : string.Empty;
        notice.style.display = notice.text.Length == 0 ? DisplayStyle.None : DisplayStyle.Flex;
        RefreshControls();
        RefreshTemporary();
    }

    private void RefreshTemporary()
    {
        refreshingTemporary = true;
        try
        {
            string? selectedId = temporarySelectedId;
            int selectedActor = temporarySelectedActor;
            PlayerRoster.ReadInto(temporaryPlayers);
            var names = temporaryPlayers.Select(player =>
                string.IsNullOrWhiteSpace(player.Name) ? text["unnamed"] : player.Name).ToList();
            if (names.Count == 0)
                names.Add(text["upgradeTemporaryNone"]);
            temporaryListNames = string.Join("\n", temporaryPlayers.Select(player =>
                $"{player.ActorNumber}={PlayerId(player)}={player.Name}"));
            int playerIndex = -1;
            if (selectedActor > 0)
                playerIndex = temporaryPlayers.FindIndex(player => player.ActorNumber == selectedActor);
            if (playerIndex < 0 && !string.IsNullOrEmpty(selectedId))
                playerIndex = temporaryPlayers.FindIndex(player => PlayerId(player) == selectedId);
            if (playerIndex < 0)
                playerIndex = temporaryPlayerIndex < temporaryPlayers.Count ? temporaryPlayerIndex : 0;
            if (playerIndex < 0)
                playerIndex = 0;
            if (!temporaryPlayer.choices.SequenceEqual(names))
                temporaryPlayer.choices = names;
            if (temporaryPlayer.value != names[playerIndex])
                temporaryPlayer.SetValueWithoutNotify(names[playerIndex]);
            temporaryPlayerIndex = playerIndex;
            PlayerSummary? player = playerIndex < temporaryPlayers.Count ? temporaryPlayers[playerIndex] : null;
            temporarySelectedActor = player?.ActorNumber ?? 0;
            temporarySelectedId = player is { } selected ? PlayerId(selected) : null;

            temporaryAttributeIndex = Math.Max(0, Math.Min(temporaryAttribute.index, TeamUpgrades.Attributes.Length - 1));
            var attribute = TeamUpgrades.Attributes[temporaryAttributeIndex];
            int maximum = attribute.Maximum;
            if (temporaryLevel.highValue != maximum)
                temporaryLevel.highValue = maximum;
            string? id = player is { } selectedPlayer ? PlayerId(selectedPlayer) : null;
            int current = string.IsNullOrEmpty(id) ? 0 : upgrades.ReadPlayerLevel(temporaryAttributeIndex, id);
            int? temporary = string.IsNullOrEmpty(id) ? null : upgrades.TemporaryLevel(temporaryAttributeIndex, id);
            int value = Math.Min(temporaryDraft ?? temporary ?? current, maximum);
            if (!temporaryDragging && temporaryLevel.value != value)
                temporaryLevel.SetValueWithoutNotify(value);
            temporaryLevelValue.text = temporaryLevel.value.ToString();
            bool ready = upgrades.CanEdit && player != null;
            SetControlEnabled(temporaryPlayer, upgrades.CanEdit);
            SetControlEnabled(temporaryAttribute, ready);
            SetControlEnabled(temporaryLevel, ready);
            SetControlEnabled(temporaryApply, ready);
            SetControlEnabled(temporaryClearAll, upgrades.CanEdit && upgrades.TemporaryEntries.Any());
            RefreshTemporaryList();
        }
        finally
        {
            refreshingTemporary = false;
        }
    }

    private static string? PlayerId(PlayerSummary player)
    {
        var avatar = PlayerRoster.ResolveAvatar(player);
        return avatar ? SemiFunc.PlayerGetSteamID(avatar) : null;
    }

    private void RefreshTemporaryList()
    {
        var entries = upgrades.TemporaryEntries.OrderBy(entry => entry.Id, StringComparer.Ordinal)
            .ThenBy(entry => entry.Index).ToArray();
        bool editable = upgrades.CanEdit;
        // 列表每帧刷新时只在临时项、玩家名或权限变化时重建，避免按钮焦点和布局抖动。
        if (temporaryList.childCount > 0 && editable == temporaryListEditable
            && temporaryListNames == temporaryListNameCache
            && entries.SequenceEqual(temporaryListEntries))
            return;
        temporaryListEntries.Clear();
        temporaryListEntries.AddRange(entries);
        temporaryListEditable = editable;
        temporaryListNameCache = temporaryListNames;
        temporaryList.Clear();
        if (entries.Length == 0)
        {
            temporaryList.Add(MakeLabel(text["upgradeTemporaryNone"], SmallText, Muted));
            return;
        }
        foreach (var entry in entries)
        {
            string name = temporaryPlayers.FirstOrDefault(player => PlayerId(player) == entry.Id).Name;
            if (string.IsNullOrWhiteSpace(name))
                name = entry.Id;
            string attribute = entry.Index >= 0 && entry.Index < TeamUpgrades.Attributes.Length
                ? text["upgrade" + TeamUpgrades.Attributes[entry.Index].Name] : entry.Index.ToString();
            var row = MakeActionRow();
            row.style.paddingTop = row.style.paddingBottom = 3;
            var label = MakeLabel($"{name} · {attribute}: {entry.Level}", SmallText, Ink);
            label.style.flexGrow = 1;
            label.style.whiteSpace = WhiteSpace.Normal;
            row.Add(label);
            var clear = MakeButton(text["upgradeTemporaryClear"], () =>
            {
                if (RoomAdmins.Instance is { } admins && admins.CanRequest)
                    notify(text[admins.SendTemporaryClear(entry.Id, entry.Index)], true);
                else
                    upgrades.ClearTemporary(entry.Id, entry.Index);
                RefreshTemporary();
            });
            SetControlEnabled(clear, editable);
            row.Add(clear);
            temporaryList.Add(row);
        }
    }

    private void ApplyTemporary()
    {
        if (!TrySelectedTemporary(out var player))
            return;
        if (RoomAdmins.Instance is { } admins && admins.CanRequest)
        {
            string? id = PlayerId(player);
            if (string.IsNullOrEmpty(id))
            {
                notify(text["upgradeTemporaryUnavailable"], false);
                return;
            }
            string sent = admins.SendTemporary(id, temporaryAttributeIndex, temporaryLevel.value);
            notify(text[sent], sent == "adminRequestSent");
            return;
        }
        var avatar = PlayerRoster.ResolveAvatar(player);
        if (!avatar)
        {
            notify(text["upgradeTemporaryUnavailable"], false);
            return;
        }
        bool applied = upgrades.SetTemporary(avatar, temporaryAttributeIndex, temporaryLevel.value);
        if (applied)
            temporaryDraft = null;
        RefreshTemporary();
        notify(text[applied ? "upgradeTemporaryApplied" : "upgradeApplyFailed"], applied);
    }

    private void ClearAllTemporary()
    {
        if (RoomAdmins.Instance is { } admins && admins.CanRequest)
        {
            string sent = admins.SendTemporaryClear(string.Empty, -1);
            notify(text[sent], sent == "adminRequestSent");
            return;
        }
        bool cleared = upgrades.ClearAllTemporary();
        if (cleared)
            temporaryDraft = null;
        RefreshTemporary();
        notify(text[cleared ? "upgradeTemporaryClearedAll" : "upgradeApplyFailed"], cleared);
    }

    private bool TrySelectedTemporary(out PlayerSummary player)
    {
        if (temporaryPlayerIndex >= 0 && temporaryPlayerIndex < temporaryPlayers.Count)
        {
            player = temporaryPlayers[temporaryPlayerIndex];
            return true;
        }
        player = default;
        return false;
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
            row.LevelValue.text = row.DraftLevel.HasValue || reducesLevel ? $"{row.CurrentRange} → {target}" : row.CurrentRange;
            row.LevelValue.tooltip = row.LevelValue.text;
            changed |= row.DraftLevel.HasValue || limitEdited;
            if (reducesLevel)
                reductions.Add(text["upgrade" + TeamUpgrades.Attributes[i].Name]);
            SetControlEnabled(row.Controls, ready);
        }
        preview.text = reductions.Count > 0 ? text.Format("upgradeReductions", string.Join(", ", reductions)) : string.Empty;
        preview.style.display = reductions.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        SetControlEnabled(apply, changed && ready);
    }

    // 只提交已经编辑的属性，并通过顶部短提示报告房主端的结果。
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
        notify(text[applied ? "upgradeRuleApplied" : "upgradeApplyFailed"], applied);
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
