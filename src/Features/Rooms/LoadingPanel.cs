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

internal sealed partial class LoadingPanel : VisualElement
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
    private readonly Dictionary<int, Row> rows = new();
    private readonly List<int> removed = new();
    private readonly List<Player> members = new();
    private readonly Dictionary<int, float> memberFirstSeen = new();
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
        columns.style.paddingLeft = columns.style.paddingRight = RowInset;
        columns.style.borderBottomWidth = 1;
        columns.style.borderBottomColor = Divider;
        StyleTableHeader(columns);
        AddColumn(text["guest"], 0);
        AddColumn(text["loadRole"], RoleWidth);
        AddColumn(text["labelsStatus"], 0);
        AddColumn(text["loadDistance"], DistanceWidth);
        AddColumn(text["loadPing"], PingWidth);
        AddColumn(text["loadKick"], KickWidth).style.marginRight = 0;
        Add(columns);

        list = MakeScrollView();
        list.style.flexGrow = list.style.flexShrink = 0;
        list.contentViewport.parent.style.flexBasis = 0;
        list.contentContainer.style.flexShrink = 0;
        list.contentViewport.RegisterCallback<GeometryChangedEvent>(evt =>
            columns.style.paddingRight = RowInset + Mathf.Max(0, list.layout.width - evt.newRect.xMax));
        Add(list);
        style.display = DisplayStyle.None;

        Label AddColumn(string caption, int width)
        {
            var label = MakeTableHeaderLabel(caption);
            SizeColumn(label, width);
            columns.Add(label);
            return label;
        }
    }

    internal void Refresh(Room? room, LateJoining lateJoining, bool expanded, bool allowInput, bool refreshRoster)
    {
        bool hasProgress = loading.HasProgress;
        if (!loading.CanShow && !expanded)
        {
            Hide();
            return;
        }

        bool host = RoomControls.HostRoom != null;
        bool interactive = allowInput;
        if (Visible && !refreshRoster && !hasProgress && ReferenceEquals(displayedRoom, room)
            && displayedLoading == hasProgress && Interactive == interactive)
            return;

        if (!ReferenceEquals(displayedRoom, room) || displayedLoading != hasProgress)
            Hide();
        displayedRoom = room;
        displayedLoading = hasProgress;
        style.display = DisplayStyle.Flex;
        Interactive = interactive;
        list.SetEnabled(allowInput);
        if (!Interactive)
        {
            ConfirmationOverlay.Dismiss(this);
            if (focusController?.focusedElement is VisualElement focused && Contains(focused))
                focused.Blur();
        }

        title.text = text[hasProgress ? "loadingDiagnostics" : "loadRoomPlayers"];
        bool confirmedProgress = host || loading.HasHostProgress;
        track.style.display = hasProgress && confirmedProgress ? DisplayStyle.Flex : DisplayStyle.None;
        count.style.color = hasProgress && loading.SharedDelay ? Warning : Positive;

        if (hasProgress)
        {
            int total = loading.Roster.Count;
            SetHeight(total);
            count.text = confirmedProgress
                ? text.Format(loading.SharedDelay ? "loadSharedDelay" : "loadProgress", loading.ReadyCount, total)
                : text.Format("loadObserved", total);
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

            // 加载屏期间生成器尚未建立时，房间成员不能算已进入加载，统一按等待加载计时。
            bool loadingScreen = LoadingStatus.LoadingScreenVisible();
            var present = new HashSet<int>();
            foreach (var avatar in SemiFunc.PlayerGetAll())
                if (avatar && avatar.photonView && avatar.photonView.OwnerActorNr != 0)
                    present.Add(avatar.photonView.OwnerActorNr);

            float now = Time.unscaledTime;
            var stale = new List<int>();
            foreach (int actor in memberFirstSeen.Keys)
                if (room.GetPlayer(actor, false) is not { IsInactive: false })
                    stale.Add(actor);
            foreach (int actor in stale)
                memberFirstSeen.Remove(actor);

            for (int index = 0; index < members.Count; index++)
            {
                var player = members[index];
                var arrival = lateJoining.Progress.Find(progress => ReferenceEquals(progress.Player, player));
                if (arrival.Player != null)
                {
                    UpdateRow(index, player, player.NickName, arrival.Stage, arrival.Seconds);
                    memberFirstSeen.Remove(player.ActorNumber);
                    continue;
                }

                // 已有本地角色说明玩家已进入，不计时；只有缺角色的玩家才累计等待，避免全员超时。
                if (present.Contains(player.ActorNumber))
                {
                    UpdateRow(index, player, player.NickName,
                        loadingScreen ? "loadPending" : "loadConnected", null);
                    memberFirstSeen.Remove(player.ActorNumber);
                    continue;
                }

                if (!memberFirstSeen.TryGetValue(player.ActorNumber, out float first))
                    memberFirstSeen[player.ActorNumber] = first = now;
                UpdateRow(index, player, player.NickName, "loadAwaitingEntry", Mathf.FloorToInt(now - first));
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

}
