using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using Photon.Realtime;
using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI.Controls;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Buttons;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Rooms;

internal sealed class LoadingPanel : VisualElement
{
    private const int DefaultRowHeight = 46;
    private const int MaxVisibleRows = 20;
    private const int MaxListHeight = 740;
    private const int RoleWidth = 88;
    private const int DistanceWidth = 52;
    private const int PingWidth = 54;
    private const int KickWidth = 60;
    private const int RowInset = 14;
    private readonly UiText text;
    private readonly LoadingStatus loading;
    private readonly ConfigEntry<KeyboardShortcut> shortcut;
    private readonly Label title;
    private readonly Label count;
    private readonly VisualElement track;
    private readonly VisualElement fill;
    private readonly ScrollView list;
    private readonly InlineConfirmation confirmation;
    private readonly Dictionary<int, Row> rows = new();
    private readonly List<int> removed = new();
    private readonly List<Player> members = new();
    private Room? displayedRoom;
    private bool displayedLoading;
    private int memberCount;
    private int rowHeight;

    internal bool Visible => style.display == DisplayStyle.Flex;
    internal bool Interactive { get; private set; }

    internal LoadingPanel(UiText text, LoadingStatus loading, ConfigEntry<KeyboardShortcut> shortcut)
    {
        this.text = text;
        this.loading = loading;
        this.shortcut = shortcut;
        confirmation = new InlineConfirmation(text["cancel"]);
        style.position = Position.Absolute;
        style.top = style.right = 18;
        style.width = 518;
        style.maxWidth = Length.Percent(92);
        style.backgroundColor = Surface;
        style.overflow = Overflow.Hidden;
        Round(this, 10);
        Outline(this);

        var header = new VisualElement();
        header.style.paddingLeft = header.style.paddingRight = 14;
        header.style.paddingTop = 10;
        header.style.paddingBottom = 9;
        header.style.borderBottomWidth = 1;
        header.style.borderBottomColor = Divider;
        header.style.backgroundColor = Surface;
        Add(header);

        var headline = MakeActionRow();
        headline.style.flexWrap = Wrap.NoWrap;
        header.Add(headline);
        title = MakeLabel(string.Empty, SectionTitle, Ink);
        title.style.flexGrow = 1;
        headline.Add(title);
        count = MakeLabel(string.Empty, BodyText, Positive);
        count.style.flexShrink = 0;
        headline.Add(count);

        track = new VisualElement();
        track.style.height = 4;
        track.style.marginTop = 7;
        track.style.backgroundColor = Divider;
        track.style.overflow = Overflow.Hidden;
        Round(track, 2);
        header.Add(track);
        fill = new VisualElement();
        fill.style.height = Length.Percent(100);
        fill.style.backgroundColor = Accent;
        track.Add(fill);

        var columns = MakeActionRow();
        columns.style.flexWrap = Wrap.NoWrap;
        columns.style.height = 28;
        columns.style.paddingLeft = columns.style.paddingRight = RowInset;
        columns.style.backgroundColor = WindowBackground;
        columns.style.borderBottomWidth = 1;
        columns.style.borderBottomColor = Divider;
        columns.Add(MakeColumn(text["guest"], 0));
        columns.Add(MakeColumn(text["loadRole"], RoleWidth));
        columns.Add(MakeColumn(text["labelsStatus"], 0));
        columns.Add(MakeReadout(text["loadDistance"], DistanceWidth));
        columns.Add(MakeReadout(text["loadPing"], PingWidth));
        var kickColumn = MakeColumn(text["loadKick"], KickWidth);
        kickColumn.style.marginRight = 0;
        kickColumn.style.unityTextAlign = TextAnchor.MiddleCenter;
        columns.Add(kickColumn);
        Add(columns);

        list = MakeScrollView();
        list.style.flexGrow = list.style.flexShrink = 0;
        list.contentViewport.parent.style.flexBasis = 0;
        list.contentContainer.style.flexShrink = 0;
        list.contentViewport.RegisterCallback<GeometryChangedEvent>(evt =>
            columns.style.paddingRight = RowInset + Mathf.Max(0, list.layout.width - evt.newRect.xMax));
        Add(list);
        style.display = DisplayStyle.None;
    }

    internal void Refresh(Room? room, LateJoining lateJoining, bool expanded, bool allowInput, bool refreshRoster)
    {
        bool loadingNow = loading.CanShow;
        if (!loadingNow && !expanded)
        {
            Hide();
            return;
        }

        bool host = RoomControls.HostRoom != null;
        bool interactive = allowInput && (!loadingNow || host);
        if (Visible && !refreshRoster && ReferenceEquals(displayedRoom, room)
            && displayedLoading == loadingNow && Interactive == interactive)
            return;

        if (!ReferenceEquals(displayedRoom, room) || displayedLoading != loadingNow)
            Hide();
        displayedRoom = room;
        displayedLoading = loadingNow;
        style.display = DisplayStyle.Flex;
        Interactive = interactive;
        list.SetEnabled(allowInput);
        if (!Interactive)
        {
            confirmation.Reset();
            if (focusController?.focusedElement is VisualElement focused && Contains(focused))
                focused.Blur();
        }

        title.text = text[loadingNow ? "loadingDiagnostics" : "loadRoomPlayers"];
        bool confirmedProgress = host || loading.HasHostProgress;
        track.style.display = loadingNow && confirmedProgress ? DisplayStyle.Flex : DisplayStyle.None;

        if (loadingNow)
        {
            int total = loading.Roster.Count;
            SetHeight(total);
            count.text = confirmedProgress ? text.Format("loadProgress", loading.ReadyCount, total) : text.Format("loadObserved", total);
            if (confirmedProgress)
                fill.style.width = Length.Percent(100f * loading.ReadyCount / total);
            for (int index = 0; index < total; index++)
            {
                var entry = loading.Roster[index];
                UpdateRow(index, entry.Player, entry.Player.NickName, entry.StageKey, entry.Ready ? null : entry.Seconds, entry);
            }
        }
        else if (room != null)
        {
            members.Clear();
            foreach (var player in room.Players.Values)
                if (!player.IsInactive)
                    members.Add(player);
            members.Sort((first, second) =>
            {
                int identity = LoadingStatus.CompareIdentity(first, second);
                return identity != 0 ? identity : first.ActorNumber.CompareTo(second.ActorNumber);
            });

            SetHeight(members.Count);
            count.text = text.Format("count", members.Count);
            for (int index = 0; index < members.Count; index++)
            {
                var player = members[index];
                var arrival = lateJoining.Progress.Find(progress => ReferenceEquals(progress.Player, player));
                UpdateRow(index, player, player.NickName, arrival.Stage ?? "loadConnected",
                    arrival.Player != null ? arrival.Seconds : null);
            }
        }
        else
        {
            var avatar = SemiFunc.PlayerAvatarLocal();
            string name = avatar ? SemiFunc.PlayerGetName(avatar) : "";
            SetHeight(1);
            count.text = text.Format("count", 1);
            UpdateRow(0, null, name, "loadConnected", null);
        }

        foreach (var pair in rows)
        {
            int index = list.IndexOf(pair.Value.Root);
            if (index >= 0 && index < memberCount)
                continue;
            confirmation.Reset(pair.Value.Kick);
            pair.Value.Root.RemoveFromHierarchy();
            removed.Add(pair.Key);
        }
        foreach (int actor in removed)
            rows.Remove(actor);
        removed.Clear();
    }

    private void SetHeight(int count)
    {
        if (memberCount > MaxVisibleRows && count <= MaxVisibleRows)
            list.scrollOffset = Vector2.zero;

        memberCount = count;
        int visibleRows = Mathf.Min(count, MaxVisibleRows);
        rowHeight = visibleRows == 0 ? DefaultRowHeight : Mathf.Min(DefaultRowHeight, MaxListHeight / visibleRows);
        list.style.height = visibleRows * rowHeight;
        list.verticalScrollerVisibility = count > MaxVisibleRows ? ScrollerVisibility.Auto : ScrollerVisibility.Hidden;
    }

    private void UpdateRow(int index, Player? player, string? name, string stage, int? seconds, LoadingStatus.Entry? entry = null)
    {
        int actor = player?.ActorNumber ?? 0;
        if (!rows.TryGetValue(actor, out var row))
        {
            row = new Row(this);
            rows.Add(actor, row);
        }
        row.Root.style.height = rowHeight;
        if (list.IndexOf(row.Root) != index)
        {
            row.Root.RemoveFromHierarchy();
            list.Insert(index, row.Root);
        }
        if (!ReferenceEquals(row.Player, player) || !ReferenceEquals(row.Entry, entry))
            confirmation.Reset(row.Kick);
        row.Player = player;
        row.Entry = entry;
        bool local = player?.IsLocal != false;
        bool host = player?.IsMasterClient != false;
        row.Name.text = string.IsNullOrWhiteSpace(name) ? text[local ? "loadYou" : "unnamed"] : name;
        row.Name.tooltip = row.Name.text;
        row.Identity.text = host ? (local ? text["loadLocalHost"] : text["host"]) : local ? text["loadYou"] : text["loadTeammate"];
        row.Identity.style.color = host || local ? Accent : Muted;
        row.Identity.style.backgroundColor = host || local ? AccentBackground : WindowBackground;

        bool waiting = seconds.HasValue;
        bool delayed = seconds >= LoadingStatus.DelayedAfterSeconds
            && (entry == null || RoomControls.HostRoom != null || loading.HasHostProgress);
        bool unconfirmed = waiting && entry?.KickStatus == "loadKickUnconfirmed";
        row.Stage.text = unconfirmed ? text["loadKickUnconfirmed"] : text[stage];
        row.Stage.tooltip = row.Stage.text;
        row.Stage.style.color = unconfirmed ? Danger : waiting ? Muted : Positive;
        row.Stage.style.backgroundColor = unconfirmed ? DangerBackground : waiting ? WindowBackground : AccentBackground;
        row.Time.text = seconds is int elapsed ? text.Format(delayed ? "loadWaitLong" : "loadWaitTime", elapsed) : "";
        row.Time.style.color = delayed ? Danger : Muted;
        row.Time.style.display = waiting ? DisplayStyle.Flex : DisplayStyle.None;

        var (distance, ping) = PlayerRoster.ReadDistanceAndPing(player);
        row.Distance.text = distance is float meters ? text.Format("sceneItemDistance", Mathf.RoundToInt(meters)) : "—";
        row.Ping.text = ping is int milliseconds ? text.Format("playerMilliseconds", milliseconds) : "—";

        bool pending = player != null && loading.IsKickPending(player);
        bool canKick = Interactive && !pending && player != null && PlayerRoster.CanKick(player)
            && (!displayedLoading || entry?.Ready == false);
        if (!canKick)
            confirmation.Reset(row.Kick);
        if (!confirmation.IsArmed(row.Kick))
        {
            row.Kick.text = text[pending ? "loadKickPending" : "loadKick"];
            row.Kick.style.backgroundColor = canKick ? DangerBackground : WindowBackground;
            row.Kick.style.color = canKick ? Danger : Muted;
        }
        SetControlEnabled(row.Kick, canKick);
    }

    internal void Hide()
    {
        if (!Visible)
            return;

        Interactive = false;
        confirmation.Reset();
        list.Clear();
        rows.Clear();
        list.scrollOffset = Vector2.zero;
        style.display = DisplayStyle.None;
    }

    private void AskKick(Row row)
    {
        if (!Interactive || !Application.isFocused || (!displayedLoading && !ShortcutHeld()) || !row.Kick.enabledInHierarchy
            || displayedRoom is not { } room || row.Player is not { } player)
            return;
        if (confirmation.TryConfirm(row.Kick))
            return;

        var entry = row.Entry;
        confirmation.Arm(row.Kick, text["confirmKick"], () =>
        {
            if (!loading.TryKick(room, player, entry, Time.unscaledTime))
                return;
            row.Kick.text = text["loadKickPending"];
            row.Kick.style.backgroundColor = WindowBackground;
            row.Kick.style.color = Muted;
            SetControlEnabled(row.Kick, false);
        }, showCancel: false);
    }

    internal bool ShortcutHeld()
    {
        var binding = shortcut.Value;
        if (!Application.isFocused || binding.MainKey == KeyCode.None)
            return false;

        var input = UnityInput.Current;
        bool mainHeld = binding.MainKey is KeyCode.LeftAlt or KeyCode.RightAlt
            ? input.GetKey(KeyCode.LeftAlt) || input.GetKey(KeyCode.RightAlt)
            : input.GetKey(binding.MainKey);
        if (!mainHeld)
            return false;

        foreach (var modifier in binding.Modifiers)
            if (!input.GetKey(modifier))
                return false;
        return true;
    }

    private static Label MakeColumn(string caption, int width)
    {
        var label = MakeLabel(caption, SmallText, Muted);
        SizeColumn(label, width);
        return label;
    }

    private static Label MakeReadout(string caption, int width)
    {
        var label = MakeColumn(caption, width);
        label.style.unityTextAlign = TextAnchor.MiddleLeft;
        Truncate(label);
        return label;
    }

    private static void SizeColumn(VisualElement column, int width)
    {
        column.style.marginRight = 8;
        if (width == 0)
        {
            column.style.flexBasis = 0;
            column.style.flexGrow = 1;
            column.style.minWidth = 0;
        }
        else
        {
            column.style.width = width;
            column.style.flexShrink = 0;
        }
    }

    private static Label MakeBadge()
    {
        var label = MakeLabel("", SmallText, Muted);
        Truncate(label);
        label.style.alignSelf = Align.FlexStart;
        label.style.maxWidth = Length.Percent(100);
        label.style.paddingLeft = label.style.paddingRight = 5;
        label.style.paddingTop = label.style.paddingBottom = 2;
        Round(label, 4);
        return label;
    }

    private sealed class Row
    {
        internal readonly VisualElement Root = new();
        internal readonly Label Name;
        internal readonly Label Identity;
        internal readonly Label Stage;
        internal readonly Label Time;
        internal readonly Label Distance;
        internal readonly Label Ping;
        internal readonly Button Kick;
        internal Player? Player;
        internal LoadingStatus.Entry? Entry;

        internal Row(LoadingPanel panel)
        {
            StyleListRow(Root);
            Root.style.paddingTop = Root.style.paddingBottom = 1;
            Root.style.flexDirection = FlexDirection.Row;
            Root.style.alignItems = Align.Center;
            Root.style.paddingLeft = Root.style.paddingRight = RowInset;
            Name = MakeLabel(string.Empty, BodyText, Ink);
            Truncate(Name);
            SizeColumn(Name, 0);
            Root.Add(Name);
            var role = new VisualElement();
            SizeColumn(role, RoleWidth);
            Identity = MakeBadge();
            role.Add(Identity);
            Root.Add(role);
            var status = new VisualElement();
            SizeColumn(status, 0);
            Stage = MakeBadge();
            status.Add(Stage);
            Time = MakeLabel(string.Empty, SmallText, Muted);
            Truncate(Time);
            Time.style.marginLeft = 5;
            status.Add(Time);
            Root.Add(status);

            Distance = MakeReadout(string.Empty, DistanceWidth);
            Ping = MakeReadout(string.Empty, PingWidth);
            Root.Add(Distance);
            Root.Add(Ping);

            Kick = MakeButton(panel.text["loadKick"], () => panel.AskKick(this), DangerBackground, Danger);
            SizeColumn(Kick, KickWidth);
            Kick.style.marginRight = 0;
            Kick.style.height = 24;
            Kick.style.paddingLeft = Kick.style.paddingRight = 4;
            Kick.style.fontSize = SmallText;
            Root.Add(Kick);
        }
    }
}
