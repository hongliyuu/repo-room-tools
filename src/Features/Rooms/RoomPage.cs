using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using BepInEx.Logging;
using Photon.Pun;
using Photon.Realtime;
using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI.Controls;
using RoomTools.UI.Controls.Fields;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Buttons;
using static RoomTools.UI.Controls.Fields.SliderFields;
using static RoomTools.UI.Controls.Fields.ToggleFields;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Rooms;
internal sealed partial class RoomPage : VisualElement
{
    private const int DefaultCapacity = 6;
    private readonly UiText text;
    private readonly ManualLogSource logger;
    private readonly LateJoining lateJoining;
    private readonly RoomActivity activity;
    private readonly Action<string, bool> notify;
    private readonly ConfigEntry<int> capacitySetting;
    private readonly VisualElement overview;
    private readonly Label occupancy;
    private readonly Label currentLocation;
    private readonly Label host;
    private readonly Label region;
    private readonly Label midRunSummary;
    private readonly Label roomType;
    private readonly Label accessStatus;
    private readonly SliderInt capacity;
    private readonly Label capacityValue;
    private readonly Button applyCapacity;
    private Room? room;
    private Room? capacityAutoRoom;
    private int lastLimit = -1;
    private readonly Label roomNotice;
    private readonly Toggle lateJoiningToggle;
    private readonly Toggle roomNamePrefix;
    private readonly Toggle dropGearOnLeave;
    private readonly (LateJoining.Stage Stage, Toggle Check)[] stageChecks;
    private readonly VisualElement recentCard;
    private readonly VisualElement recentRows;
    private int recentRevision = -1;
    internal PageTabs Tabs { get; }

    internal RoomPage(UiText text, ManualLogSource logger, VisualElement saves, LateJoining lateJoining,
        RoomActivity activity, MatchStatusSettings matchStatus, ConfigEntry<int> capacitySetting,
        ShortcutCapture shortcutCapture,
        ConfigEntry<KeyboardShortcut> rosterShortcut, ConfigEntry<bool> rosterEnabled, Action<string, bool> notify)
    {
        this.text = text;
        this.logger = logger;
        this.lateJoining = lateJoining;
        this.activity = activity;
        this.notify = notify;
        this.capacitySetting = capacitySetting;
        style.flexGrow = 1;
        style.minHeight = 0;
        var scroll = MakeScrollView(page: true);
        scroll.contentContainer.style.flexGrow = 1;

        overview = new SectionCard();
        overview.style.paddingLeft = overview.style.paddingRight = 20;
        overview.style.paddingTop = overview.style.paddingBottom = 16;
        overview.style.marginBottom = 16;
        scroll.Add(overview);
        currentLocation = AddOverviewValue(overview, "roomLocation", PageTitle);

        var summary = MakeActionRow();
        summary.style.alignItems = Align.FlexStart;
        summary.style.flexWrap = Wrap.Wrap;
        summary.style.marginTop = 14;
        summary.style.paddingTop = 12;
        summary.style.borderTopWidth = 1;
        summary.style.borderTopColor = Divider;
        ((SectionCard)overview).AddContent(summary);
        var hostInfo = new VisualElement();
        hostInfo.style.marginRight = 20;
        hostInfo.style.marginBottom = 12;
        summary.Add(hostInfo);
        host = AddOverviewValue(hostInfo, "roomHost", SectionTitle);

        var regionInfo = new VisualElement();
        regionInfo.style.marginRight = 20;
        regionInfo.style.marginBottom = 12;
        summary.Add(regionInfo);
        region = AddOverviewValue(regionInfo, "roomRegion", SectionTitle);

        var people = new VisualElement();
        people.style.maxWidth = Length.Percent(100);
        people.style.marginRight = 20;
        people.style.marginBottom = 12;
        summary.Add(people);
        occupancy = AddOverviewValue(people, "roomPlayers", SectionTitle);

        var visibility = new VisualElement();
        visibility.style.marginRight = 20;
        visibility.style.marginBottom = 12;
        summary.Add(visibility);
        roomType = AddOverviewValue(visibility, "roomType", SectionTitle);

        var joining = new VisualElement();
        joining.style.maxWidth = Length.Percent(100);
        joining.style.marginBottom = 12;
        summary.Add(joining);

        AddOverviewCaption(joining, "roomAccess");
        accessStatus = MakeStatusBadge();
        joining.Add(accessStatus);

        var midRunInfo = new VisualElement();
        midRunInfo.style.maxWidth = Length.Percent(100);
        midRunInfo.style.marginBottom = 12;
        summary.Add(midRunInfo);
        midRunSummary = AddOverviewValue(midRunInfo, "roomMidRun", SectionTitle);

        // 概况按三列换行，避免所有标签和值挤成一整行。
        foreach (var child in summary.Children())
        {
            child.style.flexBasis = Length.Percent(30);
            child.style.flexGrow = 1;
            child.style.minWidth = 150;
            child.style.marginRight = 12;
            child.style.marginBottom = 12;
        }

        var recent = new SectionCard(text["roomRecent"]);
        recentCard = recent;
        recent.style.flexGrow = 1;
        recent.style.minHeight = 160;
        recent.style.marginBottom = 16;
        recentRows = new VisualElement();
        recentRows.style.marginTop = 8;
        recent.AddContent(recentRows);
        scroll.Add(recent);

        roomNotice = MakeLabel(text["noHostedRoom"], BodyText, Muted);
        roomNotice.style.whiteSpace = WhiteSpace.Normal;
        scroll.Add(roomNotice);

        var midRun = MakeScrollView(page: true);

        var rules = AddJoinSection("midRunControls");
        lateJoiningToggle = AddCompactSwitch(rules.Body, text["midRunEnable"], false, enabled =>
        {
            if (room is { } current)
                lateJoining.SetEnabled(current, enabled);
            Refresh(RoomControls.CurrentRoom);
        });

        var stageHeading = MakeHeading(text["midRunStages"], BodyText);
        stageHeading.style.marginTop = 6;
        stageHeading.style.marginBottom = 4;
        stageHeading.style.marginLeft = 8;
        rules.AddContent(stageHeading);

        var stages = MakeActionRow();
        stages.style.marginLeft = 8;
        rules.AddContent(stages);
        stageChecks = new[]
        {
            AddStage(LateJoining.Stage.Shop, "roomShop"),
            AddStage(LateJoining.Stage.Truck, "roomTruck"),
            AddStage(LateJoining.Stage.Level, "midRunLevel")
        };

        var capacityCard = AddJoinSection("midRunRoomSettings");
        var capacityRow = MakeControlRow(capacityCard.Body, text["roomCapacity"], first: true);
        var limitControls = MakeActionRow();
        limitControls.style.flexWrap = Wrap.NoWrap;
        limitControls.style.width = 230;
        limitControls.style.maxWidth = Length.Percent(100);
        limitControls.style.marginLeft = StyleKeyword.Auto;
        capacityRow.Add(limitControls);
        capacity = MakeNumberControl(string.Empty, DefaultCapacity, 1, DefaultCapacity);
        capacity.style.marginTop = 0;
        capacity.style.flexGrow = 1;
        capacity.style.minWidth = 32;
        capacity.labelElement.style.display = DisplayStyle.None;
        limitControls.Add(capacity);
        capacityValue = MakeLabel(string.Empty, BodyText, Ink);
        capacityValue.style.minWidth = 28;
        capacityValue.style.marginLeft = 6;
        capacityValue.style.marginRight = 6;
        capacityValue.style.unityTextAlign = UnityEngine.TextAnchor.MiddleCenter;
        limitControls.Add(capacityValue);
        applyCapacity = MakeButton(text["applyCapacityShort"], () => ChangeCapacity(capacity.value), ButtonTone.Primary);
        applyCapacity.style.flexShrink = 0;
        limitControls.Add(applyCapacity);
        capacity.RegisterValueChangedCallback(_ => RefreshCapacityButton());
        roomNamePrefix = AddCompactSwitch(capacityCard.Body, text["midRunShowRoomNamePrefix"], lateJoining.PrefixPublicRoomName.Value,
            enabled =>
            {
                if (!RoomStateSync.IsGuest)
                    lateJoining.PrefixPublicRoomName.Value = enabled;
            });
        dropGearOnLeave = AddCompactSwitch(capacityCard.Body, text["midRunDropGearOnLeave"], true, enabled =>
        {
            if (room is { } current)
                RoomInventory.Instance?.SetDropOnLeave(current, enabled);
            RefreshJoiningRules(RoomControls.CurrentRoom);
        });

        var display = AddJoinSection("roomInGameDisplay");

        var shortcutField = shortcutCapture.CreateFixedField(text["roomRosterEnabled"], rosterShortcut, eitherAlt: true);
        var rosterRow = MakeActionRow();
        rosterRow.style.justifyContent = Justify.SpaceBetween;
        rosterRow.style.minHeight = 42;
        rosterRow.style.borderTopWidth = 1;
        rosterRow.style.borderTopColor = Divider;
        rosterRow.style.marginTop = 6;
        AddCompactSwitch(rosterRow, text["roomRosterEnabled"], rosterEnabled.Value, enabled =>
        {
            rosterEnabled.Value = enabled;
            shortcutCapture.Reset();
            SetControlEnabled(shortcutField, enabled);
        });
        SetControlEnabled(shortcutField, rosterEnabled.Value);
        rosterRow.Add(shortcutField);
        display.AddContent(rosterRow);

        Tabs = new PageTabs(text["room"], (text["roomOverview"], scroll), (text["midRunJoining"], midRun),
            (text["matchStatusTab"], new MatchStatusPage(text, matchStatus)), (text["saves"], saves));
        Add(Tabs);

        Refresh(null);

        SectionCard AddJoinSection(string caption)
        {
            var card = new SectionCard(text[caption]);
            card.style.flexShrink = 0;
            midRun.Add(card);
            return card;
        }

        (LateJoining.Stage, Toggle) AddStage(LateJoining.Stage stage, string key)
        {
            var toggle = AddCompactSwitch(stages, text[key], false, enabled =>
            {
                if (room is { } current)
                    lateJoining.SetStage(current, stage, enabled);
                Refresh(RoomControls.CurrentRoom);
            });
            return (stage, toggle);
        }

        void AddOverviewCaption(VisualElement parent, string key)
        {
            var caption = MakeLabel(text[key], SmallText, Muted);
            caption.style.marginBottom = 3;
            parent.Add(caption);
        }

        Label AddOverviewValue(VisualElement parent, string key, int size)
        {
            AddOverviewCaption(parent, key);
            var value = MakeLabel(string.Empty, size, Ink);
            value.style.whiteSpace = WhiteSpace.Normal;
            parent.Add(value);
            return value;
        }
    }

}
