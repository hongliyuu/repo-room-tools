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
            ConfirmationOverlay.Dismiss(row.Kick);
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
        bool unconfirmedGameplay = stage == LateJoining.GameplayUnconfirmedStage;
        bool delayed = !unconfirmedGameplay && seconds >= LoadingStatus.DelayedAfterSeconds;
        bool unconfirmed = waiting && entry?.KickStatus == "loadKickUnconfirmed";
        bool suspected = delayed && !unconfirmed && entry?.SuspectedBottleneck == true;
        row.Stage.text = unconfirmed ? text["loadKickUnconfirmed"] : text[stage];
        row.Stage.tooltip = row.Stage.text;
        var (stageInk, stageBackground) = StageColors(stage, waiting);
        row.Stage.style.color = unconfirmed || delayed ? Danger : stageInk;
        row.Stage.style.backgroundColor = unconfirmed || delayed ? DangerBackground : stageBackground;
        row.Time.text = delayed && seconds is int elapsed ? text.Format(suspected ? "loadBottleneck" : "loadWaitLong", elapsed) : "";
        row.Time.tooltip = suspected ? text["loadBottleneckHint"] : row.Time.text;
        row.Time.style.color = suspected ? Warning : Danger;
        row.Time.style.display = delayed ? DisplayStyle.Flex : DisplayStyle.None;

        var (distance, ping) = PlayerRoster.ReadDistanceAndPing(player);
        row.Distance.text = distance is float meters ? text.Format("sceneItemDistance", Mathf.RoundToInt(meters)) : "—";
        row.Ping.text = ping is int milliseconds ? text.Format("playerMilliseconds", milliseconds) : "—";

        bool pending = player != null && loading.IsKickPending(player);
        // 只有加载页允许踢人；局内按住快捷键展开的名单只用于查看状态。
        bool canKick = displayedLoading && Interactive && !pending && player != null && PlayerRoster.CanKick(player);
        if (!canKick)
            ConfirmationOverlay.Dismiss(row.Kick);
        row.Kick.text = text[pending ? "loadKickPending" : "loadKick"];
        row.Kick.tooltip = canKick ? text["loadKickHint"] : text["loadKickBlocked"];
        row.Kick.style.backgroundColor = canKick ? DangerBackground : WindowBackground;
        row.Kick.style.color = canKick ? Danger : Muted;
        SetControlEnabled(row.Kick, canKick);
    }

    // 按加载阶段配色，超时与未确认由调用处覆盖为红色。
    private static (Color Ink, Color Background) StageColors(string stage, bool waiting)
    {
        switch (stage)
        {
            case "loadPending": return (Muted, WindowBackground);
            case "loadAvatar": return (StageBlue, StageBlueBackground);
            case "loadRooms": return (StagePurple, StagePurpleBackground);
            case "loadEnemies": return (Warning, WarningBackground);
            case "loadReady":
            case "loadLocalReady":
            case "midRunAwaitIntro": return (Positive, PositiveBackground);
            case "loadConnected": return (Positive, AccentBackground);
            case "loadAwaitingEntry": return (Muted, WindowBackground);
            default: return waiting ? (Muted, WindowBackground) : (Muted, AccentBackground);
        }
    }

    internal void Hide()
    {
        if (!Visible)
            return;

        Interactive = false;
        ConfirmationOverlay.Dismiss(this);
        list.Clear();
        rows.Clear();
        memberFirstSeen.Clear();
        list.scrollOffset = Vector2.zero;
        style.display = DisplayStyle.None;
    }

    // 浮层可能跨帧打开，执行前确认名单、输入状态和被选玩家仍有效。
    private void AskKick(Row row)
    {
        if (!Interactive || !Application.isFocused || !row.Kick.enabledInHierarchy
            || displayedRoom is not { } room || row.Player is not { } player)
            return;
        var entry = row.Entry;
        ConfirmationOverlay.Show(row.Kick, text["confirmKick"], () =>
        {
            if (!Interactive || !Application.isFocused
                || !ReferenceEquals(row.Player, player) || !loading.TryKick(room, player, entry, Time.unscaledTime))
                return;
            row.Kick.text = text["loadKickPending"];
            row.Kick.style.backgroundColor = WindowBackground;
            row.Kick.style.color = Muted;
            SetControlEnabled(row.Kick, false);
        }, text.Format("kickPrompt", $"{row.Name.text} · #{player.ActorNumber}"));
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

    private static Label MakeReadout(string caption, int width)
    {
        var label = MakeLabel(caption, SmallText, Muted);
        SizeColumn(label, width);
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
            Identity = MakeStatusBadge();
            role.Add(Identity);
            Root.Add(role);
            var status = new VisualElement();
            SizeColumn(status, 0);
            Stage = MakeStatusBadge();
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
