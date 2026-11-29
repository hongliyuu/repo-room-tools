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
    private readonly Label feedback;
    private readonly VisualElement overview;
    private readonly Label occupancy;
    private readonly Label currentLocation;
    private readonly VisualElement controls;
    private readonly Label accessStatus;
    private readonly Button join;
    private readonly Button invite;
    private readonly Label inviteHint;
    private readonly VisualElement startRow;
    private readonly VisualElement startConfirmation;
    private readonly Button start;
    private readonly SliderInt capacity;
    private readonly Button applyCapacity;
    private Room? room;
    private int lastLimit = -1;
    private readonly Label roomNotice;
    private readonly Label midRunAccess;
    private readonly Label loadSummary;
    private readonly Label loadNotice;
    private readonly VisualElement loadRows;
    internal PageTabs Tabs { get; }

    internal string StatusText { get; private set; } = string.Empty;

    internal RoomPage(UiText text, ManualLogSource logger, VisualElement saves)
    {
        this.text = text;
        this.logger = logger;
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
        people.style.minWidth = 120;
        people.style.marginRight = 16;
        people.style.marginBottom = 8;
        summary.Add(people);
        occupancy = AddOverviewValue(people, "roomPlayers", SectionTitle);

        var joining = new VisualElement();
        joining.style.flexShrink = 1;
        summary.Add(joining);
        accessStatus = AddOverviewValue(joining, "roomAccess", SectionTitle);
        join = MakeButton(string.Empty, ToggleJoin, AccentBackground, Accent);
        join.style.alignSelf = Align.FlexStart;
        join.style.marginTop = 8;
        joining.Add(join);

        roomNotice = MakeLabel(text["noHostedRoom"], BodyText, Muted);
        roomNotice.style.whiteSpace = WhiteSpace.Normal;
        scroll.Add(roomNotice);
        controls = MakeCard();
        LimitWidth(controls, 680);
        controls.style.paddingTop = controls.style.paddingBottom = 2;
        scroll.Add(controls);

        var capacityRow = MakeControlRow(controls, text["roomCapacity"], first: true);
        var limitControls = MakeActionRow();
        limitControls.style.maxWidth = Length.Percent(100);
        capacityRow.Add(limitControls);
        capacity = MakeNumberControl(string.Empty, 6, 1, 6);
        capacity.style.marginTop = 0;
        capacity.style.width = 132;
        capacity.labelElement.style.unityTextAlign = UnityEngine.TextAnchor.MiddleCenter;
        capacity.labelElement.style.marginBottom = 0;
        limitControls.Add(capacity);
        applyCapacity = MakeButton(text["applyCapacityShort"], () => ChangeCapacity(capacity.value), Accent, Surface);
        applyCapacity.style.marginLeft = 8;
        limitControls.Add(applyCapacity);
        capacity.RegisterValueChangedCallback(_ => RefreshCapacityButton());

        var steamRow = MakeControlRow(controls, text["inviteSteam"]);
        invite = MakeButton(text["openSteamInvite"], OpenInvite, AccentBackground, Accent);
        steamRow.Add(invite);
        inviteHint = MakeLabel(string.Empty, BodyText, Muted);
        inviteHint.style.whiteSpace = WhiteSpace.Normal;
        controls.Add(inviteHint);

        startRow = MakeControlRow(controls, text["roomOperations"]);
        start = MakeButton(text["startRun"], AskStart, Accent, Surface);
        startRow.Add(start);
        startConfirmation = MakeActionRow();
        startConfirmation.Add(MakeButton(text["confirmStartRun"], StartRun, Accent, Surface));
        startConfirmation.Add(MakeButton(text["cancel"], ResetConfirmation, WindowBackground, Ink));
        controls.Add(startConfirmation);

        feedback = MakeLabel(string.Empty, BodyText, Muted);
        feedback.style.whiteSpace = WhiteSpace.Normal;
        scroll.Add(feedback);
        scroll.RegisterCallback<DetachFromPanelEvent>(_ => ResetConfirmation());

        var midRun = MakeScrollView();
        var rules = MakeCard();
        LimitWidth(rules, 640);
        midRun.Add(rules);
        var statusRow = MakeControlRow(rules, text["roomAccess"], first: true);
        midRunAccess = MakeLabel(string.Empty, BodyText, Muted);
        midRunAccess.style.whiteSpace = WhiteSpace.Normal;
        midRunAccess.style.maxWidth = Length.Percent(100);
        statusRow.Add(midRunAccess);
        var syncNotice = MakeLabel(text["midRunRulesPending"], BodyText, Muted);
        syncNotice.style.whiteSpace = WhiteSpace.Normal;
        rules.Add(syncNotice);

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

        Label AddOverviewValue(VisualElement parent, string key, int size)
        {
            var caption = MakeLabel(text[key], SmallText, Muted);
            caption.style.marginBottom = 3;
            parent.Add(caption);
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
            feedback.text = string.Empty;
            lastLimit = -1;
            ResetConfirmation();
        }

        room = current;
        bool canManage = room != null && room == RoomControls.HostRoom;
        roomNotice.style.display = room == null ? DisplayStyle.Flex : DisplayStyle.None;
        overview.style.display = room != null ? DisplayStyle.Flex : DisplayStyle.None;
        controls.style.display = canManage ? DisplayStyle.Flex : DisplayStyle.None;
        join.style.display = room != null && RoomControls.CanChangeJoining(room) ? DisplayStyle.Flex : DisplayStyle.None;
        if (room == null)
        {
            StatusText = string.Empty;
            midRunAccess.text = text["noHostedRoom"];
            return;
        }

        string phaseKey = RoomControls.PhaseKey();
        string joinStatus = RoomControls.JoinStatusKey(room);
        string? levelName = phaseKey == "roomLevel" ? RunManager.instance.levelCurrent.NarrativeName : null;
        string location = string.IsNullOrWhiteSpace(levelName) ? text[phaseKey] : levelName;
        occupancy.text = room.MaxPlayers > 0 ? $"{room.PlayerCount} / {room.MaxPlayers}"
            : $"{room.PlayerCount} / {text["roomUnlimitedCapacity"]}";
        currentLocation.text = location;
        string occupancyText = room.MaxPlayers > 0 ? text.Format("roomOccupancy", room.PlayerCount, room.MaxPlayers)
            : text.Format("roomOccupancyUnlimited", room.PlayerCount);
        StatusText = $"{occupancyText}  ·  {location}  ·  {text[joinStatus]}";
        accessStatus.text = text[joinStatus];
        accessStatus.style.color = room.IsOpen && joinStatus != "roomFull" && phaseKey != "roomTransition" ? Positive : Ink;
        midRunAccess.text = accessStatus.text;
        midRunAccess.style.color = accessStatus.style.color;
        if (!canManage)
        {
            ResetConfirmation();
            return;
        }

        bool canEdit = RoomControls.CanSetCapacity(room);
        join.text = text[room.IsOpen ? "closeJoining" : "openJoining"];
        bool canInvite = RoomControls.CanInvite(room);
        SetControlEnabled(invite, canInvite);
        inviteHint.style.display = canInvite ? DisplayStyle.None : DisplayStyle.Flex;
        if (!canInvite)
        {
            if (!room.IsOpen)
                inviteHint.text = text["inviteRequiresOpenRoom"];
            else if (RoomControls.GetSteamLobby(room).HasValue && RoomControls.CanSetCapacity(room))
                inviteHint.text = text["steamOverlayRequired"];
            else
                inviteHint.text = text["roomSteamUnavailable"];
        }
        bool canStart = RoomControls.CanStart(room);
        startRow.style.display = phaseKey == "roomLobby" ? DisplayStyle.Flex : DisplayStyle.None;
        SetControlEnabled(start, canStart);
        if (!canStart)
            startConfirmation.style.display = DisplayStyle.None;

        SetControlEnabled(capacity, canEdit);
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
        if (!Apply(() => RoomControls.SetCapacity(current, value), "capacity") && room == current)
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

    private bool Apply(Func<bool> action, string operation, string success = "roomChangeApplied", string failure = "roomChangeRejected")
    {
        try
        {
            bool applied = action();
            Refresh(RoomControls.CurrentRoom);
            feedback.text = text[applied ? success : failure];
            logger.LogInfo($"Room {operation} applied={applied}.");
            return applied;
        }
        catch (Exception error)
        {
            logger.LogError($"Room {operation} failed: {error}");
            feedback.text = text[failure];
            return false;
        }
    }
}
