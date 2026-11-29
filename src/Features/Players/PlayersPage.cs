using System;
using System.Collections.Generic;
using System.Linq;
using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI;
using UnityEngine.UIElements;
using static RoomTools.UI.UiStyle;

namespace RoomTools.Features.Players;

internal sealed class PlayersPage : VisualElement
{
    private const int RosterWidth = 268;
    private const int DetailWidth = 420;
    private const int ColumnGap = 16;
    private const int TwoColumnMinimum = 544;

    private readonly UiText text;
    private readonly Label count;
    private readonly VisualElement rows;
    private readonly ScrollView detailScroll;
    private readonly Label selectedName;
    private readonly Label selectedStatus;
    private readonly Label feedback;
    private readonly Button rescue;
    private readonly Button kick;
    private readonly Button copyOutfit;
    private readonly VisualElement kickConfirmation;
    private readonly Label kickPrompt;
    private readonly Button healTeam;
    private readonly Button reviveTeam;
    private readonly Func<PlayerSummary, ReviveResult> revivePlayer;
    private readonly Func<PlayerSummary, bool> healPlayer;
    private readonly Func<PlayerSummary, bool> kickPlayer;
    private readonly Func<PlayerSummary, (bool Changed, int Items, int Skipped)?> copyPlayerOutfit;
    private readonly List<PlayerSummary> roster = new();
    private readonly Dictionary<(int Actor, int Avatar), Label> rowReadouts = new();
    private PlayerSummary? selection;
    private Button? selectedRow;

    internal PlayersPage(UiText text, Func<PlayerSummary, ReviveResult> revivePlayer,
        Func<PlayerSummary, bool> healPlayer, Func<PlayerSummary, bool> kickPlayer,
        Func<PlayerSummary, (bool Changed, int Items, int Skipped)?> copyPlayerOutfit)
    {
        this.text = text;
        this.revivePlayer = revivePlayer;
        this.healPlayer = healPlayer;
        this.kickPlayer = kickPlayer;
        this.copyPlayerOutfit = copyPlayerOutfit;
        style.flexGrow = 1;
        style.minHeight = 0;

        Add(MakePageTitle(text["players"]));

        var columns = new VisualElement();
        columns.style.flexGrow = 1;
        columns.style.flexBasis = 0;
        columns.style.minHeight = 0;
        LimitWidth(columns, RosterWidth + ColumnGap + DetailWidth);
        Add(columns);

        var list = MakeCard();
        list.style.minWidth = 0;
        list.style.maxWidth = DetailWidth;
        list.style.minHeight = 0;
        list.style.marginBottom = 0;
        list.style.paddingLeft = list.style.paddingRight = 14;
        list.style.paddingTop = 8;
        list.style.paddingBottom = 10;
        columns.Add(list);
        var rosterHeader = MakeControlRow(list, text["playerRoster"], first: true);
        rosterHeader.style.minHeight = 33;
        rosterHeader.style.flexShrink = 0;
        rosterHeader.style.marginBottom = 6;
        count = MakeLabel(string.Empty, SmallText, Muted);
        rosterHeader.Add(count);
        var teamActions = MakeActionRow();
        teamActions.style.flexShrink = 0;
        teamActions.style.paddingBottom = 6;
        list.Add(teamActions);
        healTeam = MakeButton(text["healTeam"], () => RescueTeam(false), AccentBackground, Accent);
        healTeam.style.marginRight = 6;
        teamActions.Add(healTeam);
        reviveTeam = MakeButton(text["reviveTeam"], () => RescueTeam(true), AccentBackground, Accent);
        teamActions.Add(reviveTeam);
        var rosterScroll = MakeScrollView();
        rosterScroll.style.flexBasis = 0;
        rosterScroll.contentViewport.parent.style.flexBasis = 0;
        list.Add(rosterScroll);
        rows = rosterScroll.contentContainer;
        rows.style.flexShrink = 0;
        rows.style.paddingLeft = rows.style.paddingRight = 4;
        rows.style.paddingBottom = 3;

        var detail = MakeCard();
        detail.style.minWidth = 0;
        detail.style.maxWidth = DetailWidth;
        detail.style.minHeight = 0;
        detail.style.flexShrink = 0;
        detail.style.paddingLeft = detail.style.paddingRight = 16;
        detail.style.paddingTop = detail.style.paddingBottom = 14;
        columns.Add(detail);
        detailScroll = MakeScrollView();
        detailScroll.style.flexShrink = 1;
        detailScroll.contentViewport.parent.style.flexShrink = 1;
        detailScroll.contentContainer.style.paddingBottom = 4;
        detail.Add(detailScroll);
        selectedName = MakeHeading(text["playerActions"]);
        selectedName.style.minWidth = 0;
        detailScroll.Add(selectedName);
        selectedStatus = MakeLabel(string.Empty, SmallText, Muted);
        selectedStatus.style.whiteSpace = WhiteSpace.Normal;
        selectedStatus.style.marginBottom = 12;
        detailScroll.Add(selectedStatus);
        var actionBar = MakeActionRow();
        detailScroll.Add(actionBar);
        rescue = MakeButton(text["healPlayer"], RescueSelected, AccentBackground, Accent);
        rescue.style.marginRight = 6;
        rescue.style.marginBottom = 4;
        actionBar.Add(rescue);
        kick = MakeButton(text["kickPlayer"], AskKick, DangerBackground, Danger);
        kick.style.marginRight = 6;
        kick.style.marginBottom = 4;
        actionBar.Add(kick);
        copyOutfit = MakeButton(text["copyOutfit"], CopyOutfit, AccentBackground, Accent);
        copyOutfit.style.marginBottom = 4;
        actionBar.Add(copyOutfit);
        kickConfirmation = new VisualElement();
        kickConfirmation.style.marginTop = 8;
        kickPrompt = MakeLabel(string.Empty, BodyText, Danger);
        kickPrompt.style.whiteSpace = WhiteSpace.Normal;
        kickPrompt.style.marginBottom = 6;
        kickConfirmation.Add(kickPrompt);
        var confirmActions = MakeActionRow();
        var confirm = MakeButton(text["confirmKick"], KickSelected, Danger, Surface);
        confirm.style.marginRight = 6;
        confirmActions.Add(confirm);
        confirmActions.Add(MakeButton(text["cancel"], HideKickConfirmation, WindowBackground, Ink));
        kickConfirmation.Add(confirmActions);
        detailScroll.Add(kickConfirmation);

        feedback = MakeLabel(string.Empty, BodyText, Muted);
        feedback.style.whiteSpace = WhiteSpace.Normal;
        detailScroll.Add(feedback);

        RegisterCallback<DetachFromPanelEvent>(_ => HideKickConfirmation());
        ApplyLayout(false);
        columns.RegisterCallback<GeometryChangedEvent>(evt =>
        {
            bool wide = evt.newRect.width >= TwoColumnMinimum;
            if (wide != (evt.oldRect.width >= TwoColumnMinimum))
                ApplyLayout(wide);
        });
        HideKickConfirmation();
        RenderRows();
        RefreshActions();

        void ApplyLayout(bool wide)
        {
            columns.style.flexDirection = wide ? FlexDirection.Row : FlexDirection.ColumnReverse;
            list.style.flexBasis = wide ? RosterWidth : 0;
            list.style.flexGrow = wide ? 0 : 1;
            detail.style.alignSelf = wide ? Align.FlexStart : Align.Stretch;
            detail.style.flexGrow = wide ? 1 : 0;
            detail.style.flexBasis = wide ? new StyleLength(0f) : new StyleLength(StyleKeyword.Auto);
            detail.style.maxHeight = Length.Percent(wide ? 100 : 54);
            detail.style.marginLeft = wide ? ColumnGap : 0;
            detail.style.marginBottom = wide ? 0 : 12;
        }
    }

    internal void SetPlayers(IReadOnlyList<PlayerSummary> players)
    {
        if (!roster.SequenceEqual(players))
        {
            bool rebuild = roster.Count != players.Count;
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
            if (rebuild)
                RenderRows();
            else
                foreach (var current in roster)
                    rowReadouts[(current.ActorNumber, current.AvatarId)].text = Readout(current);
        }
        RefreshActions();
    }

    internal void ClearSelection()
    {
        selection = null;
        if (selectedRow != null)
            SetRosterSelection(selectedRow, false);
        selectedRow = null;
        detailScroll.scrollOffset = UnityEngine.Vector2.zero;
        feedback.text = string.Empty;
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
            row.style.height = 46;
            row.style.flexShrink = 0;
            string displayName = DisplayName(player);
            bool duplicate = duplicateNames.Contains(displayName) && player.ActorNumber > 0;
            row.tooltip = duplicate ? $"{displayName} · #{player.ActorNumber}" : displayName;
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
                feedback.text = string.Empty;
                HideKickConfirmation();
                RefreshActions();
            };
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.paddingLeft = row.style.paddingRight = 12;
            row.style.marginBottom = 5;
            row.style.marginTop = 0;
            if (selection is { } selected && IsSamePlayer(player, selected))
            {
                SetRosterSelection(row, true);
                selectedRow = row;
            }

            var name = MakeLabel(displayName, BodyText, Ink);
            Truncate(name);
            name.style.flexShrink = 1;
            name.style.unityTextAlign = UnityEngine.TextAnchor.MiddleLeft;
            var identity = new VisualElement();
            identity.style.flexGrow = 1;
            identity.style.minWidth = 0;
            identity.Add(name);
            var readout = MakeLabel(Readout(player), SmallText, Muted);
            Truncate(readout);
            readout.style.unityTextAlign = UnityEngine.TextAnchor.MiddleLeft;
            identity.Add(readout);
            row.Add(identity);
            rowReadouts[(player.ActorNumber, player.AvatarId)] = readout;
            string status = Status(player);
            if (duplicate)
                status = $"#{player.ActorNumber} · {status}";
            var life = MakeLabel(status, SmallText, player.Life switch
            {
                PlayerLife.Dead or PlayerLife.Dying => Danger,
                _ => Muted,
            });
            life.style.backgroundColor = Surface;
            life.style.paddingLeft = life.style.paddingRight = 8;
            life.style.paddingTop = life.style.paddingBottom = 3;
            Round(life, 6);
            life.style.marginLeft = 6;
            life.style.flexShrink = 0;
            row.Add(life);
            rows.Add(row);
        }
    }

    private static void SetRosterSelection(Button row, bool selected) =>
        SetButtonSelected(row, selected, WindowBackground, AccentBackground);

    private void RefreshActions()
    {
        bool canManage = GameManager.instance && SemiFunc.IsMasterClientOrSingleplayer();
        bool canRescue = canManage && PlayerRoster.IsActiveRound();
        bool canKick = selection is { } player && PlayerRoster.CanKick(player);
        bool canCopy = selection is { } source && PlayerOutfit.CanSelect(source);
        selectedName.text = selection is { } selected ? DisplayName(selected) : text["playerActions"];
        selectedName.tooltip = selectedName.text;
        selectedStatus.text = selection is { } target
            ? $"{Status(target)}\n{text.Format("playerHealthReadout", HealthText(target))}   ·   {text.Format("playerPingReadout", PingText(target))}"
            : text["selectPlayer"];
        rescue.text = selection?.Life == PlayerLife.Dead ? text["revive"] : text["healPlayer"];
        SetControlEnabled(rescue, canRescue && (selection is { NeedsHealing: true } || selection is { CanRevive: true }));
        SetControlEnabled(kick, canKick);
        SetControlEnabled(copyOutfit, canCopy);
        if (!canKick)
            HideKickConfirmation();

        SetControlEnabled(healTeam, canRescue && roster.Any(player => player.NeedsHealing));
        SetControlEnabled(reviveTeam, canRescue && roster.Any(player => player.CanRevive));
    }

    private void RescueSelected()
    {
        if (selection is not { } player)
            return;
        feedback.text = player.CanRevive ? text[revivePlayer(player).ToString()]
            : text[healPlayer(player) ? "healSent" : "playerActionUnavailable"];
    }

    private void CopyOutfit()
    {
        if (selection is not { } player)
            return;

        feedback.text = copyPlayerOutfit(player) switch
        {
            null => text["copyOutfitUnavailable"],
            { Changed: false, Skipped: 0 } => text["outfitAlreadyMatches"],
            { Changed: false } result => text.Format("outfitUnchangedPartial", result.Skipped),
            { Skipped: 0 } => text["outfitCopied"],
            { } result => text.Format("outfitCopiedPartial", result.Skipped),
        };
        detailScroll.schedule.Execute(() => detailScroll.ScrollTo(feedback));
    }

    private void RescueTeam(bool reviveDead)
    {
        int attempted = 0;
        int accepted = 0;
        foreach (var player in roster)
        {
            if (reviveDead ? !player.CanRevive : !player.NeedsHealing)
                continue;
            attempted++;
            if (reviveDead ? revivePlayer(player) == ReviveResult.Revived : healPlayer(player))
                accepted++;
        }
        feedback.text = text.Format(reviveDead ? "teamReviveResult" : "teamHealResult", accepted, attempted);
    }

    private void AskKick()
    {
        if (selection is not { } player || !PlayerRoster.CanKick(player))
            return;
        kickPrompt.text = text.Format("kickPrompt", $"{DisplayName(player)} · #{player.ActorNumber}");
        kickConfirmation.style.display = DisplayStyle.Flex;
    }

    internal void HideKickConfirmation() => kickConfirmation.style.display = DisplayStyle.None;

    private void KickSelected()
    {
        HideKickConfirmation();
        if (selection is { } player)
            feedback.text = text[kickPlayer(player) ? "kickSent" : "playerActionUnavailable"];
    }

    private string DisplayName(PlayerSummary player) => string.IsNullOrWhiteSpace(player.Name) ? text["unnamed"] : player.Name;

    private string Status(PlayerSummary player) => player.IsHost
        ? $"{text["host"]} · {text[player.Life.ToString()]}" : text[player.Life.ToString()];

    private string HealthText(PlayerSummary player) => player.Health is { } hp ? $"{hp.Current}/{hp.Max}" : "—";

    private string PingText(PlayerSummary player) => player.Ping is int ping ? text.Format("playerMilliseconds", ping) : "—";

    private string Readout(PlayerSummary player) => $"{HealthText(player)}  ·  {PingText(player)}";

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
        player.ActorNumber == previous.ActorNumber && (player.ActorNumber > 0 || player.AvatarId == previous.AvatarId);
}
