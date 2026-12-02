using System;
using BepInEx.Configuration;
using BepInEx.Logging;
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
    private readonly Label feedback;
    private readonly Label capacityFeedback;
    private readonly VisualElement overview;
    private readonly Label occupancy;
    private readonly Label currentLocation;
    private readonly Label roomType;
    private readonly Label accessStatus;
    private readonly InlineConfirmation startConfirmation;
    private readonly Button start;
    private readonly SliderInt capacity;
    private readonly Label capacityValue;
    private readonly Button applyCapacity;
    private Room? room;
    private int lastLimit = -1;
    private readonly Label roomNotice;
    private readonly Label midRunAccess;
    private readonly Toggle lateJoiningToggle;
    private readonly Toggle roomNamePrefix;
    private readonly (LateJoining.Stage Stage, Toggle Check)[] stageChecks;
    private readonly Label midRunNotice;
    private readonly VisualElement arrivalDiagnostic;
    private readonly VisualElement arrivalRows;
    internal PageTabs Tabs { get; }

    internal string StatusText { get; private set; } = string.Empty;

    internal RoomPage(UiText text, ManualLogSource logger, VisualElement saves, LateJoining lateJoining,
        bool showRoomStatus, Action<bool> setRoomStatusDisplay, ShortcutCapture shortcutCapture,
        ConfigEntry<KeyboardShortcut> rosterShortcut, ConfigEntry<bool> rosterEnabled)
    {
        this.text = text;
        this.logger = logger;
        this.lateJoining = lateJoining;
        startConfirmation = new InlineConfirmation(text["cancel"]);
        style.flexGrow = 1;
        style.minHeight = 0;
        var scroll = MakeScrollView(page: true);

        overview = MakeCard();
        overview.style.paddingLeft = overview.style.paddingRight = 20;
        overview.style.paddingTop = overview.style.paddingBottom = 16;
        overview.style.marginBottom = 16;
        scroll.Add(overview);
        currentLocation = AddOverviewValue(overview, "roomLocation", PageTitle);

        var summary = MakeActionRow();
        summary.style.alignItems = Align.FlexStart;
        summary.style.marginTop = 14;
        summary.style.paddingTop = 12;
        summary.style.borderTopWidth = 1;
        summary.style.borderTopColor = Divider;
        overview.Add(summary);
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

        accessStatus = AddOverviewValue(joining, "roomAccess", SectionTitle);

        roomNotice = MakeLabel(text["noHostedRoom"], BodyText, Muted);
        roomNotice.style.whiteSpace = WhiteSpace.Normal;
        scroll.Add(roomNotice);
        var controls = MakeCard();
        controls.style.paddingTop = controls.style.paddingBottom = 2;
        scroll.Add(controls);

        var startRow = MakeControlRow(controls, text["roomOperations"], first: true);
        start = MakeButton(text["startRun"], AskStart, ButtonTone.Primary);
        var startActions = MakeActionRow();
        startActions.style.maxWidth = Length.Percent(100);
        startActions.Add(start);
        startRow.Add(startActions);

        feedback = MakeLabel(string.Empty, BodyText, Muted);
        feedback.style.whiteSpace = WhiteSpace.Normal;
        scroll.Add(feedback);
        SetFeedback(feedback, string.Empty);
        scroll.RegisterCallback<DetachFromPanelEvent>(_ => ResetConfirmation());

        var midRun = MakeScrollView(page: true);
        arrivalDiagnostic = AddJoinSection("midRunProgress");
        arrivalDiagnostic.style.display = DisplayStyle.None;
        arrivalRows = new VisualElement();
        arrivalDiagnostic.Add(arrivalRows);

        var rules = AddJoinSection("midRunControls");
        var statusRow = MakeControlRow(rules, text["roomAccess"], first: true);
        midRunAccess = MakeLabel(string.Empty, BodyText, Accent);
        midRunAccess.style.whiteSpace = WhiteSpace.Normal;
        midRunAccess.style.maxWidth = Length.Percent(100);
        statusRow.Add(midRunAccess);
        midRunNotice = MakeLabel(string.Empty, SmallText, Muted);
        midRunNotice.style.whiteSpace = WhiteSpace.Normal;
        midRunNotice.style.marginBottom = 7;
        rules.Add(midRunNotice);
        lateJoiningToggle = MakeCheckbox(text["midRunEnable"], enabled =>
        {
            if (room is { } current)
                lateJoining.SetEnabled(current, enabled);
            Refresh(RoomControls.CurrentRoom);
        });
        rules.Add(lateJoiningToggle);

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
        capacityFeedback = MakeLabel(string.Empty, BodyText, Muted);
        capacityFeedback.style.whiteSpace = WhiteSpace.Normal;
        capacityCard.Add(capacityFeedback);
        SetFeedback(capacityFeedback, string.Empty);

        roomNamePrefix = MakeCheckbox(text["midRunShowRoomNamePrefix"],
            enabled =>
            {
                if (!RoomStateSync.IsGuest)
                    lateJoining.PrefixPublicRoomName.Value = enabled;
            });
        roomNamePrefix.tooltip = text["midRunRoomNamePrefixHint"];
        capacityCard.Add(roomNamePrefix);

        var display = AddJoinSection("roomInGameDisplay");
        var roomStatusDisplay = MakeCheckbox(text["roomHudToggle"], setRoomStatusDisplay);
        SetCheckboxValue(roomStatusDisplay, showRoomStatus);
        display.Add(roomStatusDisplay);

        var shortcutHint = MakeLabel(string.Empty, SmallText, Muted);
        shortcutHint.style.whiteSpace = WhiteSpace.Normal;
        shortcutHint.style.display = DisplayStyle.None;
        var shortcutButton = shortcutCapture.CreateButton(rosterShortcut, shortcutHint, 128, eitherAlt: true);
        var rosterRow = MakeActionRow();
        rosterRow.style.justifyContent = Justify.SpaceBetween;
        rosterRow.style.minHeight = 42;
        rosterRow.style.borderTopWidth = 1;
        rosterRow.style.borderTopColor = Divider;
        rosterRow.style.marginTop = 6;
        var rosterToggle = MakeCheckbox(text["roomRosterEnabled"], enabled =>
        {
            rosterEnabled.Value = enabled;
            shortcutCapture.Reset();
            SetControlEnabled(shortcutButton, enabled);
        });
        SetCheckboxValue(rosterToggle, rosterEnabled.Value);
        SetControlEnabled(shortcutButton, rosterEnabled.Value);
        rosterRow.Add(rosterToggle);
        rosterRow.Add(shortcutButton);
        display.Add(rosterRow);
        display.Add(shortcutHint);

        Tabs = new PageTabs(text["room"], (text["roomOverview"], scroll), (text["midRunJoining"], midRun),
            (text["saves"], saves));
        Add(Tabs);

        ResetConfirmation();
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
            var checkbox = MakeCheckbox(text[key], enabled =>
            {
                if (room is { } current)
                    lateJoining.SetStage(current, stage, enabled);
                Refresh(RoomControls.CurrentRoom);
            });
            checkbox.style.marginRight = 16;
            stages.Add(checkbox);
            return (stage, checkbox);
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
        {
            SetFeedback(feedback, string.Empty);
            SetFeedback(capacityFeedback, string.Empty);
            lastLimit = -1;
            ResetConfirmation();
        }

        room = current;
        bool canManage = room != null && room == RoomControls.HostRoom;
        roomNotice.text = text[room == null ? "noHostedRoom" : "midRunHostOnly"];
        roomNotice.style.display = canManage ? DisplayStyle.None : DisplayStyle.Flex;
        overview.style.display = room != null ? DisplayStyle.Flex : DisplayStyle.None;
        SetControlEnabled(start, room != null && RoomControls.CanStart(room));
        SetControlEnabled(capacity, room != null && RoomControls.CanSetCapacity(room));
        if (!start.enabledSelf)
            ResetConfirmation();
        RefreshJoiningRules(room);
        if (room == null)
        {
            StatusText = string.Empty;
            midRunAccess.text = text["noHostedRoom"];
            midRunAccess.style.color = Muted;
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
        string status = $"{RoomStatusOverlay.DescribeOccupancy(text, room)}  ·  {text[phaseKey]}  ·  {type}  ·  {text[joinStatus]}";
        StatusText = RoomStatusOverlay.DescribeRoomName(room, status);
        accessStatus.text = text[joinStatus];
        accessStatus.style.color = joinStatus == "roomJoinable" ? Positive : Ink;
        midRunAccess.text = accessStatus.text;
        midRunAccess.style.color = accessStatus.style.color;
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

    internal void RefreshJoinProgress()
    {
        if (arrivalRows.panel == null)
            return;

        arrivalRows.Clear();
        arrivalDiagnostic.style.display = lateJoining.Progress.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        foreach (var (player, stage, seconds) in lateJoining.Progress)
            RenderArrival(player.NickName, stage, seconds);
    }

    private void RenderArrival(string name, string stage, int seconds)
    {
        var row = MakeControlRow(arrivalRows, string.IsNullOrWhiteSpace(name) ? text["unnamed"] : name,
            first: arrivalRows.childCount == 0);
        row[0].style.flexShrink = 1;
        string status = text.Format("midRunStageTime", text[stage], seconds);
        if (seconds >= LoadingStatus.DelayedAfterSeconds)
            status = text.Format("midRunDelayed", status);
        var detail = MakeLabel(status, BodyText, Muted);
        detail.style.whiteSpace = WhiteSpace.Normal;
        row.Add(detail);
    }

    private void RefreshJoiningRules(Room? current)
    {
        bool canConfigure = LateJoining.IsSupported && LateJoining.CanConfigure(current);
        SetControlEnabled(lateJoiningToggle, canConfigure);
        SetCheckboxValue(lateJoiningToggle, lateJoining.DisplayEnabled);
        SetCheckboxValue(roomNamePrefix, RoomStateSync.Read(lateJoining.PrefixPublicRoomName));
        SetControlEnabled(roomNamePrefix, !RoomStateSync.IsGuest);
        foreach (var (stage, check) in stageChecks)
        {
            bool available = stage != LateJoining.Stage.Level || LateJoinLevel.IsSupported;
            SetControlEnabled(check, canConfigure && available);
            if (stage == LateJoining.Stage.Level)
                check.tooltip = text[available ? "midRunLevelHint" : "midRunUnsupported"];
            SetCheckboxValue(check, lateJoining.DisplayAllows(stage));
        }
        midRunNotice.text = text[(current == null ? null : lateJoining.ClosedReason(current)) ?? (current == null ? "noHostedRoom"
            : current != RoomControls.HostRoom ? (RoomStateSync.HasHostSettings ? "midRunHostOnly" : "roomSettingsPending")
            : !LateJoining.IsSupported ? "midRunUnsupported" : !canConfigure ? "roomSteamUnavailable" : "midRunRuleHint")];
    }

    private void RefreshCapacityButton()
    {
        // A range change can move the slider and clamp its value without sending a change event.
        capacityValue.text = capacity.value.ToString();
        SetControlEnabled(applyCapacity, room != null && capacity.enabledSelf && capacity.value != room.MaxPlayers);
    }

    private void ChangeCapacity(int value)
    {
        if (room is not { } current || value == current.MaxPlayers)
            return;
        if (!Apply(() => RoomControls.SetCapacity(current, value), "capacity", result: capacityFeedback) && room == current)
            capacity.value = current.MaxPlayers;
    }

    internal void ResetConfirmation() => startConfirmation.Reset();

    private void AskStart()
    {
        if (!startConfirmation.TryConfirm(start) && room is { } current && RoomControls.CanStart(current))
            startConfirmation.Arm(start, text["confirmStartRun"], () => Apply(() => RoomControls.Start(current), "start"),
                caution: true);
    }

    private static void SetFeedback(Label label, string message)
    {
        label.text = message;
        label.style.display = message.Length == 0 ? DisplayStyle.None : DisplayStyle.Flex;
    }

    private bool Apply(Func<bool> action, string operation, string success = "roomChangeApplied",
        string failure = "roomChangeRejected", Label? result = null)
    {
        try
        {
            bool applied = action();
            Refresh(RoomControls.CurrentRoom);
            SetFeedback(result ?? feedback, text[applied ? success : failure]);
            logger.LogInfo($"Room {operation} applied={applied}.");
            return applied;
        }
        catch (Exception error)
        {
            logger.LogError($"Room {operation} failed: {error}");
            SetFeedback(result ?? feedback, text[failure]);
            return false;
        }
    }
}
