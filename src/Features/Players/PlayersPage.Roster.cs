using System;
using System.Collections.Generic;
using System.Linq;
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

namespace RoomTools.Features.Players;

internal sealed partial class PlayersPage : VisualElement
{
    internal void SetPlayers(IReadOnlyList<PlayerSummary> players)
    {
        bool rolesChanged = adminRevision != admins.Revision;
        adminRevision = admins.Revision;
        if (!roster.SequenceEqual(players))
        {
            bool rebuild = rolesChanged || roster.Count != players.Count;
            for (int i = 0; i < roster.Count && !rebuild; i++)
            {
                var previousRow = roster[i];
                var nextRow = players[i];
                rebuild = !IsSamePlayer(previousRow, nextRow) || previousRow.Name != nextRow.Name
                    || previousRow.AvatarId != nextRow.AvatarId || previousRow.Life != nextRow.Life
                    || previousRow.IsHost != nextRow.IsHost;
            }
            if (selection is { } previous)
            {
                int index = IndexOfPlayer(players, previous);
                if (index >= 0)
                    selection = players[index];
                else
                    ClearSelection();
            }
            roster.Clear();
            roster.AddRange(players);
            if (!rebuild)
                foreach (var current in roster)
                {
                    var (health, ping) = rowReadouts[(current.ActorNumber, current.AvatarId)];
                    health.text = HealthText(current);
                    ping.text = CompactPing(current);
                }
            rolesChanged |= rebuild;
        }
        if (selection == null && roster.Count > 0)
        {
            int first = roster.FindIndex(PlayerAbilities.IsLocal);
            if (first < 0)
                first = roster.FindIndex(player => player.IsHost);
            selection = roster[Math.Max(0, first)];
            rolesChanged = true;
        }
        if (rolesChanged)
            RenderRows();
        RefreshActions();
    }

    internal void ClearSelection()
    {
        selection = null;
        if (selectedRow != null)
            SetRosterSelection(selectedRow, false);
        selectedRow = null;
        detailScroll.scrollOffset = UnityEngine.Vector2.zero;
        HideKickConfirmation();
        RefreshActions();
    }

    private void RenderRows()
    {
        rows.Clear();
        rowReadouts.Clear();
        selectedRow = null;
        count.text = text.Format("count", roster.Count);
        if (roster.Count == 0)
        {
            var empty = MakeLabel(text["empty"], BodyText, Muted);
            empty.style.paddingTop = empty.style.paddingBottom = 8;
            rows.Add(empty);
            return;
        }

        var duplicateNames = roster.GroupBy(DisplayName, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var player in roster.OrderByDescending(player => player.IsHost))
        {
            var row = MakeButton(string.Empty, null, WindowBackground, Ink);
            row.style.height = 54;
            row.style.flexShrink = 0;
            string displayName = DisplayName(player);
            bool duplicate = duplicateNames.Contains(displayName) && player.ActorNumber > 0;
            string caption = duplicate ? $"{displayName} · #{player.ActorNumber}" : displayName;
            string status = Status(player);
            string meta = PlayerMeta(player);
            row.tooltip = $"{caption} · {status} · {meta}";
            row.clicked += () =>
            {
                if (selectedRow != null)
                    SetRosterSelection(selectedRow, false);
                selectedRow = row;
                SetRosterSelection(row, true);
                int index = IndexOfPlayer(roster, player);
                if (index < 0)
                    return;
                selection = roster[index];
                detailScroll.scrollOffset = UnityEngine.Vector2.zero;
                HideKickConfirmation();
                RefreshActions();
            };
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.paddingLeft = row.style.paddingRight = 8;
            row.style.marginBottom = 5;
            row.style.marginTop = 0;
            if (selection is { } selected && IsSamePlayer(player, selected))
            {
                SetRosterSelection(row, true);
                selectedRow = row;
            }

            var name = MakeLabel(caption, BodyText, Ink);
            Truncate(name);
            name.style.flexShrink = 1;
            name.style.unityTextAlign = UnityEngine.TextAnchor.MiddleLeft;
            var identity = new VisualElement();
            identity.style.flexGrow = 1;
            identity.style.minWidth = 0;
            var nameRow = MakeActionRow();
            nameRow.style.flexWrap = Wrap.NoWrap;
            name.style.flexGrow = 1;
            nameRow.Add(name);
            var ping = MakeLabel(CompactPing(player), SmallText, Muted);
            ping.style.marginLeft = 6;
            ping.style.flexShrink = 0;
            nameRow.Add(ping);
            identity.Add(nameRow);
            var secondary = MakeActionRow();
            secondary.style.flexWrap = Wrap.NoWrap;
            identity.Add(secondary);
            var readout = MakeLabel(HealthText(player), SmallText, Muted);
            readout.style.flexShrink = 0;
            readout.style.unityTextAlign = UnityEngine.TextAnchor.MiddleLeft;
            secondary.Add(readout);
            row.Add(identity);
            rowReadouts[(player.ActorNumber, player.AvatarId)] = (readout, ping);
            var life = MakeLabel(status, SmallText, player.Life switch
            {
                PlayerLife.Dead or PlayerLife.Dying => Danger,
                _ => Muted,
            });
            life.style.marginLeft = 4;
            Truncate(life);
            life.style.flexGrow = 1;
            life.style.unityTextAlign = UnityEngine.TextAnchor.MiddleRight;
            secondary.Add(life);
            var metaRow = MakeActionRow();
            metaRow.style.flexWrap = Wrap.NoWrap;
            identity.Add(metaRow);
            var metaLabel = MakeLabel(meta, SmallText, Muted);
            Truncate(metaLabel);
            metaLabel.style.flexShrink = 1;
            metaLabel.style.unityTextAlign = UnityEngine.TextAnchor.MiddleLeft;
            metaRow.Add(metaLabel);
            rows.Add(row);
        }
    }

    private static void SetRosterSelection(Button row, bool selected) =>
        SetButtonSelected(row, selected, WindowBackground, AccentBackground);

    private string DisplayName(PlayerSummary player) => string.IsNullOrWhiteSpace(player.Name) ? text["unnamed"] : player.Name;

    private string PlayerMeta(PlayerSummary player)
    {
        string role = player.IsHost ? text["playerRoleHost"]
            : admins.IsAdmin(player.ActorNumber) ? text["playerRoleAdmin"] : text["playerRolePlayer"];
        return abilities.HasRoomTools(player) == true ? $"{role} · {text["playerModInstalled"]}" : role;
    }

    private string Status(PlayerSummary player)
    {
        string life = text[player.Life.ToString()];
        return player.IsHost ? $"{text["host"]} · {life}"
            : admins.IsAdmin(player.ActorNumber) ? $"{text["adminRole"]} · {life}" : life;
    }

    private string HealthText(PlayerSummary player) => player.Health is { } hp ? $"{hp.Current}/{hp.Max}" : "—";

    private string PingText(PlayerSummary player) => player.Ping is int ping ? text.Format("playerMilliseconds", ping) : "—";

    private static string CompactPing(PlayerSummary player) => player.Ping is int ping ? $"{ping} ms" : "—";

    private static int IndexOfPlayer(IReadOnlyList<PlayerSummary> players, PlayerSummary previous)
    {
        for (int i = 0; i < players.Count; i++)
        {
            if (IsSamePlayer(players[i], previous))
                return i;
        }
        return -1;
    }

    private static bool IsSamePlayer(PlayerSummary player, PlayerSummary previous) =>
        player.ActorNumber == previous.ActorNumber && (player.ActorNumber > 0
            ? previous.AccountId == null || previous.AccountId == player.AccountId : player.AvatarId == previous.AvatarId);
}
