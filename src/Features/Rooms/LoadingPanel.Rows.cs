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
        bool delayed = !unconfirmedGameplay && seconds >= LoadingStatus.DelayedAfterSeconds
            && (entry == null || RoomControls.HostRoom != null || loading.HasHostProgress);
        bool unconfirmed = waiting && entry?.KickStatus == "loadKickUnconfirmed";
        row.Stage.text = unconfirmed ? text["loadKickUnconfirmed"] : text[stage];
        row.Stage.tooltip = row.Stage.text;
        row.Stage.style.color = unconfirmed || delayed ? Danger : waiting ? Muted : Positive;
        row.Stage.style.backgroundColor = unconfirmed || delayed ? DangerBackground
            : waiting ? WindowBackground : AccentBackground;
        row.Time.text = delayed && seconds is int elapsed ? text.Format("loadWaitLong", elapsed) : "";
        row.Time.style.color = Danger;
        row.Time.style.display = delayed ? DisplayStyle.Flex : DisplayStyle.None;

        var (distance, ping) = PlayerRoster.ReadDistanceAndPing(player);
        row.Distance.text = distance is float meters ? text.Format("sceneItemDistance", Mathf.RoundToInt(meters)) : "—";
        row.Ping.text = ping is int milliseconds ? text.Format("playerMilliseconds", milliseconds) : "—";

        bool pending = player != null && loading.IsKickPending(player);
        // 就绪与否只影响是否还需要等待，不应阻止房主踢人；不再用列表整体禁用吞掉点击。
        bool canKick = Interactive && !pending && player != null && PlayerRoster.CanKick(player);
        if (!canKick)
            ConfirmationOverlay.Dismiss(row.Kick);
        row.Kick.text = text[pending ? "loadKickPending" : "loadKick"];
        row.Kick.tooltip = canKick ? text["loadKickHint"] : text["loadKickBlocked"];
        row.Kick.style.backgroundColor = canKick ? DangerBackground : WindowBackground;
        row.Kick.style.color = canKick ? Danger : Muted;
        SetControlEnabled(row.Kick, canKick);
    }

    internal void Hide()
    {
        if (!Visible)
            return;

        Interactive = false;
        ConfirmationOverlay.Dismiss(this);
        list.Clear();
        rows.Clear();
        list.scrollOffset = Vector2.zero;
        style.display = DisplayStyle.None;
    }

    // 浮层可能跨帧打开，执行前确认名单、输入状态和被选玩家仍有效。
    private void AskKick(Row row)
    {
        logger.LogInfo($"[Kick] click actor={row.Player?.ActorNumber}, interactive={Interactive}, "
            + $"focused={Application.isFocused}, enabled={row.Kick.enabledInHierarchy}, "
            + $"room={displayedRoom != null}, host={RoomControls.HostRoom != null}.");
        if (!Interactive || !Application.isFocused || !row.Kick.enabledInHierarchy
            || displayedRoom is not { } room || row.Player is not { } player)
            return;
        var entry = row.Entry;
        ConfirmationOverlay.Show(row.Kick, text["confirmKick"], () =>
        {
            if (!Interactive || !Application.isFocused || !ReferenceEquals(row.Player, player))
                return;
            bool sent = loading.TryKick(room, player, entry, Time.unscaledTime);
            logger.LogInfo($"[Kick] confirm actor={player.ActorNumber}, sent={sent}.");
            if (!sent)
                return;
            row.Kick.text = text["loadKickPending"];
            row.Kick.style.backgroundColor = WindowBackground;
            row.Kick.style.color = Muted;
            SetControlEnabled(row.Kick, false);
        }, text.Format("kickPrompt", $"{row.Name.text} · #{player.ActorNumber}"));
        logger.LogInfo($"[Kick] overlay open={HasOpenConfirmation}.");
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
