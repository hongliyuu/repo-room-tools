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

internal sealed class RoomPage : VisualElement
{
    private const int DefaultCapacity = 6;
    private readonly UiText text;
    private readonly ManualLogSource logger;
    private readonly LateJoining lateJoining;
    private readonly RoomActivity activity;
    private readonly Action<string, bool> notify;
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

    internal string StatusText { get; private set; } = string.Empty;

    internal RoomPage(UiText text, ManualLogSource logger, VisualElement saves, LateJoining lateJoining,
        RoomActivity activity, bool showRoomStatus, Action<bool> setRoomStatusDisplay, ShortcutCapture shortcutCapture,
        ConfigEntry<KeyboardShortcut> rosterShortcut, ConfigEntry<bool> rosterEnabled, Action<string, bool> notify)
    {
        this.text = text;
        this.logger = logger;
        this.lateJoining = lateJoining;
        this.activity = activity;
        this.notify = notify;
        style.flexGrow = 1;
        style.minHeight = 0;
        var scroll = MakeScrollView(page: true);
        scroll.contentContainer.style.flexGrow = 1;

        overview = MakeCard();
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
        overview.Add(summary);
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

        var recent = MakeCard();
        recentCard = recent;
        recent.style.flexGrow = 1;
        recent.style.minHeight = 160;
        recent.style.marginBottom = 16;
        recent.Add(MakeHeading(text["roomRecent"]));
        recentRows = new VisualElement();
        recentRows.style.marginTop = 8;
        recent.Add(recentRows);
        scroll.Add(recent);

        roomNotice = MakeLabel(text["noHostedRoom"], BodyText, Muted);
        roomNotice.style.whiteSpace = WhiteSpace.Normal;
        scroll.Add(roomNotice);

        var midRun = MakeScrollView(page: true);

        var rules = AddJoinSection("midRunControls");
        lateJoiningToggle = AddCompactSwitch(rules, text["midRunEnable"], false, enabled =>
        {
            if (room is { } current)
                lateJoining.SetEnabled(current, enabled);
            Refresh(RoomControls.CurrentRoom);
        });

        var stageHeading = MakeHeading(text["midRunStages"], BodyText);
        stageHeading.style.marginTop = 6;
        stageHeading.style.marginBottom = 4;
        stageHeading.style.marginLeft = 8;
        rules.Add(stageHeading);

        var stages = MakeActionRow();
        stages.style.marginLeft = 8;
        rules.Add(stages);
        stageChecks = new[]
        {
            AddStage(LateJoining.Stage.Shop, "roomShop"),
            AddStage(LateJoining.Stage.Truck, "roomTruck"),
            AddStage(LateJoining.Stage.Level, "midRunLevel")
        };

        var capacityCard = AddJoinSection("midRunRoomSettings");
        var capacityRow = MakeControlRow(capacityCard, text["roomCapacity"], first: true);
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
        roomNamePrefix = AddCompactSwitch(capacityCard, text["midRunShowRoomNamePrefix"], lateJoining.PrefixPublicRoomName.Value,
            enabled =>
            {
                if (!RoomStateSync.IsGuest)
                    lateJoining.PrefixPublicRoomName.Value = enabled;
            });
        dropGearOnLeave = AddCompactSwitch(capacityCard, text["midRunDropGearOnLeave"], true, enabled =>
        {
            if (room is { } current)
                RoomInventory.Instance?.SetDropOnLeave(current, enabled);
            RefreshJoiningRules(RoomControls.CurrentRoom);
        });

        var display = AddJoinSection("roomInGameDisplay");
        AddCompactSwitch(display, text["roomHudToggle"], showRoomStatus, setRoomStatusDisplay);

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
        display.Add(rosterRow);

        Tabs = new PageTabs(text["room"], (text["roomOverview"], scroll), (text["midRunJoining"], midRun),
            (text["saves"], saves));
        Add(Tabs);

        Refresh(null);

        VisualElement AddJoinSection(string caption)
        {
            var card = MakeCard();
            card.style.flexShrink = 0;
            card.Add(MakeHeading(text[caption]));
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

    internal void Refresh(Room? current)
    {
        if (room != current)
            lastLimit = -1;

        room = current;
        roomNotice.style.display = room == null ? DisplayStyle.Flex : DisplayStyle.None;
        overview.style.display = room != null ? DisplayStyle.Flex : DisplayStyle.None;
        recentCard.style.display = room != null ? DisplayStyle.Flex : DisplayStyle.None;
        if (room != null)
            RefreshRecent();
        SetControlEnabled(capacity, room != null
            && (RoomControls.CanSetCapacity(room) || RoomAdmins.CanAdminRequest));
        RefreshJoiningRules(room);
        if (room == null)
        {
            StatusText = string.Empty;
            capacity.lowValue = 1;
            capacity.highValue = Math.Max(DefaultCapacity, RoomControls.CapacityLimit);
            capacity.SetValueWithoutNotify(DefaultCapacity);
            RefreshCapacityButton();
            return;
        }

        string phaseKey = RoomControls.PhaseKey();
        string joinStatus = RoomControls.JoinStatusKey(room);
        string type = text[RoomControls.RoomTypeKey(room)];
        string location = phaseKey == "roomLevel" ? text.MapName(RunManager.instance.levelCurrent) : text[phaseKey];
        occupancy.text = room.MaxPlayers > 0 ? $"{room.PlayerCount} / {room.MaxPlayers}"
            : $"{room.PlayerCount} / {text["roomUnlimitedCapacity"]}";
        currentLocation.text = location;
        roomType.text = type;
        host.text = room.GetPlayer(room.MasterClientId, false)?.NickName ?? text["roomUnknown"];
        region.text = RegionName(PhotonNetwork.CloudRegion);
        midRunSummary.text = MidRunText();
        string status = $"{RoomStatusOverlay.DescribeOccupancy(text, room)}  ·  {text[phaseKey]}  ·  {type}  ·  {text[joinStatus]}";
        StatusText = RoomStatusOverlay.DescribeRoomName(room, status);
        accessStatus.text = text[joinStatus];
        var (foreground, background) = joinStatus switch
        {
            "roomJoinable" => (Positive, PositiveBackground),
            "roomFull" => (Warning, WarningBackground),
            _ => (Muted, SidebarBackground)
        };
        accessStatus.style.color = foreground;
        accessStatus.style.backgroundColor = background;
        int minimum = Math.Max(1, room.PlayerCount);
        capacity.highValue = Math.Max(minimum, Math.Max(room.MaxPlayers, RoomControls.CapacityLimit));
        capacity.lowValue = minimum;
        if (room.MaxPlayers != lastLimit)
        {
            lastLimit = room.MaxPlayers;
            capacity.value = lastLimit;
        }
        RefreshCapacityButton();
    }

    // 总开关关闭时保留各阶段的已保存值，只禁用编辑。
    private void RefreshJoiningRules(Room? current)
    {
        bool canConfigure = LateJoining.IsSupported
            && (LateJoining.CanConfigure(current) || RoomAdmins.CanAdminRequest);
        SetControlEnabled(lateJoiningToggle, canConfigure);
        SetSwitchValue(lateJoiningToggle, lateJoining.DisplayEnabled);
        SetSwitchValue(roomNamePrefix, RoomStateSync.Read(lateJoining.PrefixPublicRoomName));
        SetControlEnabled(roomNamePrefix, !RoomStateSync.IsGuest || RoomAdmins.CanAdminRequest);
        var inventory = RoomInventory.Instance;
        bool canChangeDropRule = current != null && ReferenceEquals(current, RoomControls.HostRoom) && inventory != null;
        SetSwitchValue(dropGearOnLeave, canChangeDropRule ? inventory!.DropOnLeave : null);
        SetControlEnabled(dropGearOnLeave, canChangeDropRule);
        foreach (var (stage, check) in stageChecks)
        {
            SetControlEnabled(check, lateJoining.CanSetStage(current, stage));
            SetSwitchValue(check, lateJoining.DisplayAllows(stage));
        }
    }

    // 最近动态只复用现有活动记录，不新增网络状态。
    private void RefreshRecent()
    {
        if (recentRevision == activity.Revision)
            return;
        recentRevision = activity.Revision;
        recentRows.Clear();
        var entries = activity.Entries.AsEnumerable().Reverse().Take(8).ToArray();
        if (entries.Length == 0)
        {
            recentRows.Add(MakeLabel(text["roomRecentEmpty"], SmallText, Muted));
            return;
        }
        foreach (var entry in entries)
        {
            string name = string.IsNullOrWhiteSpace(entry.Name) ? string.Empty : $" · {entry.Name}";
            var row = MakeLabel($"{entry.Time:HH:mm}  {text[entry.Action]}{name}", SmallText, Muted);
            row.style.whiteSpace = WhiteSpace.Normal;
            recentRows.Add(row);
        }
    }

    private string RegionName(string? code)    {
        if (string.IsNullOrWhiteSpace(code))
            return "—";
        string? key = code.ToLowerInvariant() switch
        {
            "cn" => "regionCn",
            "jp" => "regionJp",
            "asia" => "regionAsia",
            "eu" => "regionEu",
            "us" => "regionUs",
            "usw" => "regionUsWest",
            _ => null
        };
        return key == null ? code.ToUpperInvariant() : $"{text[key]} ({code})";
    }

    private string MidRunText()
    {
        if (lateJoining.DisplayEnabled != true)
            return text["roomMidRunOff"];
        var stages = new List<string>();
        if (lateJoining.DisplayAllows(LateJoining.Stage.Shop) == true)
            stages.Add(text["roomShop"]);
        if (lateJoining.DisplayAllows(LateJoining.Stage.Truck) == true)
            stages.Add(text["roomTruck"]);
        if (lateJoining.DisplayAllows(LateJoining.Stage.Level) == true)
            stages.Add(text["midRunLevel"]);
        return stages.Count == 0 ? text["roomMidRunOff"] : string.Join(" / ", stages);
    }

    private void RefreshCapacityButton()
    {
        // A range change can move the slider and clamp its value without sending a change event.
        capacityValue.text = capacity.value.ToString();
        SetControlEnabled(applyCapacity, room != null && capacity.enabledSelf && capacity.value != room.MaxPlayers);
    }

    // 人数上限生效后立即重算当前房间的接纳状态，再刷新页面并显示操作结果。
    private void ChangeCapacity(int value)
    {
        if (room is not { } current || value == current.MaxPlayers)
            return;
        if (RoomAdmins.Instance is { } admins && admins.CanRequest)
        {
            string sent = admins.SendCapacity(value);
            notify(text[sent], sent == "adminRequestSent");
            return;
        }
        bool applied = TryApply(() => RoomControls.SetCapacity(current, value), "capacity");
        if (applied && LateJoining.IsSupported && current == RoomControls.HostRoom)
            lateJoining.RefreshAccess(UnityEngine.Time.unscaledTime, immediate: true);
        Refresh(RoomControls.CurrentRoom);
        if (!applied && room == current)
            capacity.value = current.MaxPlayers;

        notify(text[applied ? "roomChangeApplied" : "roomChangeRejected"], applied);
    }

    private bool TryApply(Func<bool> action, string operation)
    {
        try
        {
            bool applied = action();
            logger.LogInfo($"Room {operation} applied={applied}.");
            return applied;
        }
        catch (Exception error)
        {
            logger.LogError($"Room {operation} failed: {error}");
            return false;
        }
    }
}
