using System;
using System.Collections.Generic;
using BepInEx.Logging;
using Photon.Realtime;
using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI;
using UnityEngine.UIElements;
using static RoomTools.UI.UiStyle;

namespace RoomTools.Features.Rooms;

internal sealed class RoomPage : VisualElement
{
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
    private readonly Button join;
    private readonly Button invite;
    private readonly Label inviteHint;
    private readonly VisualElement startConfirmation;
    private readonly Button start;
    private readonly SliderInt capacity;
    private readonly Button applyCapacity;
    private Room? room;
    private int lastLimit = -1;
    private readonly Label roomNotice;
    private readonly Label midRunAccess;
    private readonly Toggle lateJoiningToggle;
    private readonly (LateJoining.Stage Stage, Toggle Check)[] stageChecks;
    private readonly Label midRunNotice;
    private readonly VisualElement arrivalDiagnostic;
    private readonly VisualElement arrivalRows;
    private readonly Label loadSummary;
    private readonly Label loadNotice;
    private readonly VisualElement loadRows;
    internal PageTabs Tabs { get; }

    internal string StatusText { get; private set; } = string.Empty;

    internal RoomPage(UiText text, ManualLogSource logger, VisualElement saves, LateJoining lateJoining,
        bool showRoomStatus, Action<bool> setRoomStatusDisplay)
    {
        this.text = text;
        this.logger = logger;
        this.lateJoining = lateJoining;
        style.flexGrow = 1;
        style.minHeight = 0;
        var scroll = MakeScrollView();

        overview = MakeCard();
        LimitWidth(overview, 680);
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

        AddOverviewCaption(joining, "roomAccess");
        var joinRow = MakeActionRow();
        joining.Add(joinRow);
        accessStatus = MakeLabel(string.Empty, SectionTitle, Ink);
        accessStatus.style.marginRight = 8;
        joinRow.Add(accessStatus);
        join = MakeButton(string.Empty, ToggleJoin, AccentBackground, Accent);
        join.style.height = 26;
        join.style.flexShrink = 0;
        joinRow.Add(join);

        roomNotice = MakeLabel(text["noHostedRoom"], BodyText, Muted);
        roomNotice.style.whiteSpace = WhiteSpace.Normal;
        scroll.Add(roomNotice);
        var controls = MakeCard();
        LimitWidth(controls, 680);
        controls.style.paddingTop = controls.style.paddingBottom = 2;
        scroll.Add(controls);

        var steamRow = MakeControlRow(controls, text["inviteSteam"], first: true);
        invite = MakeButton(text["openSteamInvite"], OpenInvite, AccentBackground, Accent);
        steamRow.Add(invite);
        inviteHint = MakeLabel(string.Empty, BodyText, Muted);
        inviteHint.style.whiteSpace = WhiteSpace.Normal;
        controls.Add(inviteHint);

        var startRow = MakeControlRow(controls, text["roomOperations"]);
        start = MakeButton(text["startRun"], AskStart, Accent, Surface);
        startRow.Add(start);
        startConfirmation = MakeActionRow();
        startConfirmation.Add(MakeButton(text["confirmStartRun"], StartRun, Accent, Surface));
        startConfirmation.Add(MakeButton(text["cancel"], ResetConfirmation, WindowBackground, Ink));
        controls.Add(startConfirmation);

        feedback = MakeLabel(string.Empty, BodyText, Muted);
        feedback.style.whiteSpace = WhiteSpace.Normal;
        scroll.Add(feedback);
        SetFeedback(feedback, string.Empty);
        scroll.RegisterCallback<DetachFromPanelEvent>(_ => ResetConfirmation());

        var midRun = MakeScrollView();
        var capacityCard = MakeCard();
        LimitWidth(capacityCard, 640);
        var capacityRow = MakeControlRow(capacityCard, text["roomCapacity"], first: true);
        var limitControls = MakeActionRow();
        limitControls.style.maxWidth = Length.Percent(100);
        capacityRow.Add(limitControls);
        capacity = MakeNumberControl(string.Empty, 6, 1, 6);
        capacity.style.marginTop = 0;
        capacity.style.width = 132;
        capacity.style.maxWidth = Length.Percent(100);
        capacity.labelElement.style.unityTextAlign = UnityEngine.TextAnchor.MiddleCenter;
        capacity.labelElement.style.marginBottom = 0;
        limitControls.Add(capacity);
        applyCapacity = MakeButton(text["applyCapacityShort"], () => ChangeCapacity(capacity.value), Accent, Surface);
        applyCapacity.style.marginLeft = 8;
        limitControls.Add(applyCapacity);
        capacity.RegisterValueChangedCallback(_ => RefreshCapacityButton());
        capacityFeedback = MakeLabel(string.Empty, BodyText, Muted);
        capacityFeedback.style.whiteSpace = WhiteSpace.Normal;
        capacityCard.Add(capacityFeedback);
        SetFeedback(capacityFeedback, string.Empty);

        var rules = MakeCard();
        LimitWidth(rules, 640);
        midRun.Add(rules);
        var statusRow = MakeControlRow(rules, text["roomAccess"], first: true);
        midRunAccess = MakeLabel(string.Empty, BodyText, Muted);
        midRunAccess.style.whiteSpace = WhiteSpace.Normal;
        midRunAccess.style.maxWidth = Length.Percent(100);
        statusRow.Add(midRunAccess);
        lateJoiningToggle = MakeCheckbox(text["midRunEnable"], enabled =>
        {
            if (room is { } current)
                lateJoining.SetEnabled(current, enabled);
            Refresh(RoomControls.CurrentRoom);
        });
        lateJoiningToggle.style.marginTop = 8;
        rules.Add(lateJoiningToggle);

        var stages = MakeActionRow();
        stages.style.marginLeft = 8;
        stages.style.marginBottom = 8;
        rules.Add(stages);
        stageChecks = new[]
        {
            AddStage(LateJoining.Stage.Shop, "roomShop"),
            AddStage(LateJoining.Stage.Truck, "roomTruck"),
            AddStage(LateJoining.Stage.Level, "midRunLevel")
        };
        midRunNotice = MakeLabel(string.Empty, BodyText, Muted);
        midRunNotice.style.whiteSpace = WhiteSpace.Normal;
        rules.Add(midRunNotice);
        midRun.Add(capacityCard);

        var display = MakeCard();
        LimitWidth(display, 640);
        midRun.Add(display);
        var roomStatusDisplay = MakeCheckbox(text["roomHudToggle"], setRoomStatusDisplay);
        SetCheckboxValue(roomStatusDisplay, showRoomStatus);
        display.Add(roomStatusDisplay);

        arrivalDiagnostic = MakeCard();
        LimitWidth(arrivalDiagnostic, 640);
        arrivalDiagnostic.style.display = DisplayStyle.None;
        midRun.Add(arrivalDiagnostic);
        arrivalDiagnostic.Add(MakeHeading(text["midRunProgress"]));
        arrivalRows = new VisualElement();
        arrivalDiagnostic.Add(arrivalRows);

        var diagnostic = MakeCard();
        LimitWidth(diagnostic, 640);
        midRun.Add(diagnostic);
        diagnostic.Add(MakeHeading(text["loadingDiagnostics"]));
        loadSummary = MakeLabel(text["noActiveLoading"], BodyText, Muted);
        loadSummary.style.whiteSpace = WhiteSpace.Normal;
        diagnostic.Add(loadSummary);
        loadRows = new VisualElement();
        diagnostic.Add(loadRows);
        loadNotice = MakeLabel(text["loadLong"], BodyText, Muted);
        loadNotice.style.whiteSpace = WhiteSpace.Normal;
        loadNotice.style.marginTop = 6;
        diagnostic.Add(loadNotice);
        loadNotice.style.display = DisplayStyle.None;
        Tabs = new PageTabs(text["room"], (text["roomOverview"], scroll), (text["midRunJoining"], midRun),
            (text["saves"], saves));
        Add(Tabs);

        ResetConfirmation();
        Refresh(null);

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
        SetControlEnabled(join, room != null && RoomControls.CanChangeJoining(room));
        SetControlEnabled(invite, room != null && RoomControls.CanInvite(room));
        SetControlEnabled(start, room != null && RoomControls.CanStart(room));
        SetControlEnabled(capacity, room != null && RoomControls.CanSetCapacity(room));
        if (!start.enabledSelf)
            ResetConfirmation();
        RefreshJoiningRules(room);
        if (room == null)
        {
            StatusText = string.Empty;
            join.text = text["openJoining"];
            midRunAccess.text = text["noHostedRoom"];
            midRunAccess.style.color = Muted;
            inviteHint.style.display = DisplayStyle.None;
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
        StatusText = $"{RoomStatusOverlay.DescribeOccupancy(text, room)}  ·  {text[phaseKey]}  ·  {type}  ·  {text[joinStatus]}";
        accessStatus.text = text[joinStatus];
        accessStatus.style.color = room.IsOpen ? Positive : Ink;
        midRunAccess.text = accessStatus.text;
        midRunAccess.style.color = accessStatus.style.color;
        join.text = text[room.IsOpen ? "closeJoining" : "openJoining"];
        bool showInviteHint = canManage && !invite.enabledSelf;
        inviteHint.style.display = showInviteHint ? DisplayStyle.Flex : DisplayStyle.None;
        if (showInviteHint)
        {
            if (!room.IsOpen)
                inviteHint.text = text["inviteRequiresOpenRoom"];
            else if (RoomControls.GetSteamLobby(room).HasValue && RoomControls.CanSetCapacity(room))
                inviteHint.text = text["steamOverlayRequired"];
            else
                inviteHint.text = text["roomSteamUnavailable"];
        }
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

    internal void RefreshLoading(LoadingStatus loading)
    {
        if (loadRows.panel == null)
            return;

        arrivalRows.Clear();
        bool showArrivals = lateJoining.Progress.Count > 0 || lateJoining.LastInterrupted.HasValue;
        arrivalDiagnostic.style.display = showArrivals ? DisplayStyle.Flex : DisplayStyle.None;
        foreach (var (name, stage, seconds) in lateJoining.Progress)
            RenderArrival(name, stage, seconds, interrupted: false);
        if (lateJoining.LastInterrupted is { } interrupted)
            RenderArrival(interrupted.Name, interrupted.Stage, interrupted.Seconds, interrupted: true);

        loadRows.Clear();
        if (loading.Active)
        {
            RenderLoading(loading.Players, loading.Seconds, loading.WaitingCount, "loadingStarted");
        }
        else if (loading.LastDelay is { } delay)
        {
            RenderLoading(delay.Players, delay.Seconds, delay.WaitingCount, "lastLoadingDelay");
        }
        else
        {
            loadSummary.text = text["noActiveLoading"];
            loadNotice.style.display = DisplayStyle.None;
        }
    }

    private void RenderArrival(string name, string stage, int seconds, bool interrupted)
    {
        var row = MakeControlRow(arrivalRows, string.IsNullOrWhiteSpace(name) ? text["unnamed"] : name,
            first: arrivalRows.childCount == 0);
        row[0].style.flexShrink = 1;
        string status = text.Format("midRunStageTime", text[stage], seconds);
        if (interrupted)
            status = text.Format("midRunInterrupted", status);
        else if (seconds >= LoadingStatus.DelayedAfterSeconds)
            status = text.Format("midRunDelayed", status);
        var detail = MakeLabel(status, BodyText, Muted);
        detail.style.whiteSpace = WhiteSpace.Normal;
        row.Add(detail);
    }

    private void RefreshJoiningRules(Room? current)
    {
        bool canConfigure = LateJoining.IsSupported && LateJoining.CanConfigure(current);
        SetControlEnabled(lateJoiningToggle, canConfigure);
        SetCheckboxValue(lateJoiningToggle, lateJoining.Enabled);
        foreach (var (stage, check) in stageChecks)
        {
            bool available = stage != LateJoining.Stage.Level || LateJoinLevel.IsSupported;
            SetControlEnabled(check, canConfigure && available);
            if (stage == LateJoining.Stage.Level)
                check.tooltip = text[available ? "midRunLevelHint" : "midRunUnsupported"];
            SetCheckboxValue(check, lateJoining.Allows(stage));
        }
        midRunNotice.text = text[lateJoining.AccessError ?? (current == null ? "noHostedRoom"
            : current != RoomControls.HostRoom ? "midRunHostOnly"
            : !LateJoining.IsSupported ? "midRunUnsupported" : !canConfigure ? "roomSteamUnavailable" : "midRunRuleHint")];
    }

    private void RenderLoading(IReadOnlyList<(string Name, string Stage)> players, int seconds, int waiting, string summaryKey)
    {
        loadNotice.style.display = seconds >= LoadingStatus.DelayedAfterSeconds && waiting != 0
            ? DisplayStyle.Flex : DisplayStyle.None;
        loadSummary.text = $"{text.Format(summaryKey, seconds)}  ·  "
            + text.Format("loadProgress", players.Count - waiting, players.Count);
        foreach (var (name, stage) in players)
        {
            var row = MakeControlRow(loadRows, string.IsNullOrWhiteSpace(name) ? text["unnamed"] : name);
            row.style.minHeight = 34;
            row.Add(MakeLabel(text[stage], BodyText, stage == "loadReady" ? Positive : Muted));
        }
    }

    private void RefreshCapacityButton() => SetControlEnabled(applyCapacity,
        room != null && capacity.enabledSelf && capacity.value != room.MaxPlayers);

    private void ChangeCapacity(int value)
    {
        if (room is not { } current || value == current.MaxPlayers)
            return;
        if (!Apply(() => RoomControls.SetCapacity(current, value), "capacity", result: capacityFeedback) && room == current)
            capacity.value = current.MaxPlayers;
    }

    private void ToggleJoin()
    {
        if (room is { } current)
            Apply(() => RoomControls.SetJoinable(current, !current.IsOpen), "joinable");
    }

    private void OpenInvite()
    {
        if (room is { } current)
            Apply(() => RoomControls.OpenInvite(current), "steam invite dialog", "steamInviteDialogRequested", "roomInviteFailed");
    }

    internal void ResetConfirmation()
    {
        startConfirmation.style.display = DisplayStyle.None;
    }

    private void StartRun()
    {
        ResetConfirmation();
        if (room is { } current)
            Apply(() => RoomControls.Start(current), "start");
    }

    private void AskStart() => startConfirmation.style.display = DisplayStyle.Flex;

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
