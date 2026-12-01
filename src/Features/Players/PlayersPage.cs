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
    private const int RosterWidth = 176;
    private const int TwoColumnMinimum = 514;

    private readonly UiText text;
    private readonly Label count;
    private readonly VisualElement rows;
    private readonly ScrollView detailScroll;
    private readonly Label selectedName;
    private readonly Label selectedStatus;
    private readonly Label selectedAccount;
    private readonly PlayerAbilities abilities;
    private readonly Toggle stamina;
    private readonly Toggle invincible;
    private readonly Toggle flight;
    private readonly Button rescue;
    private readonly (PlayerRoster.Move Move, Button Button)[] moveButtons;
    private readonly Button kick;
    private readonly Button banRoom;
    private readonly Button banPermanent;
    private readonly Button mute;
    private readonly SliderInt volume;
    private readonly Label volumeValue;
    private readonly Button admin;
    private readonly PlayerBans bans;
    private readonly RoomActivity activity;
    private readonly RoomAdmins admins;
    private readonly Button copyOutfit;
    private readonly InlineConfirmation kickConfirmation;
    private readonly Label kickPrompt;
    private readonly Func<PlayerSummary, ReviveResult> revivePlayer;
    private readonly Func<PlayerSummary, bool> healPlayer;
    private readonly Func<PlayerSummary, bool> kickPlayer;
    private readonly Func<PlayerSummary, PlayerRoster.Move, string> movePlayer;
    private readonly Func<PlayerSummary, (bool Changed, int Items, int Skipped)?> copyPlayerOutfit;
    private readonly Action<string, bool> notify;
    private readonly List<PlayerSummary> roster = new();
    private readonly Dictionary<(int Actor, int Avatar), (Label Health, Label Ping)> rowReadouts = new();
    private PlayerSummary? selection;
    private Button? selectedRow;
    private int adminRevision = -1;

    internal PlayersPage(UiText text, Func<PlayerSummary, ReviveResult> revivePlayer,
        Func<PlayerSummary, bool> healPlayer, Func<PlayerSummary, bool> kickPlayer,
        Func<PlayerSummary, (bool Changed, int Items, int Skipped)?> copyPlayerOutfit, PlayerBans bans,
        RoomActivity activity, RoomAdmins admins, Func<PlayerSummary, PlayerRoster.Move, string> movePlayer,
        PlayerAbilities abilities, ShortcutCapture shortcutCapture, Action<string, bool> notify)
    {
        this.text = text;
        this.revivePlayer = revivePlayer;
        this.healPlayer = healPlayer;
        this.kickPlayer = kickPlayer;
        this.movePlayer = movePlayer;
        this.copyPlayerOutfit = copyPlayerOutfit;
        this.notify = notify;
        this.bans = bans;
        this.activity = activity;
        this.admins = admins;
        this.abilities = abilities;
        kickConfirmation = new InlineConfirmation(text["cancel"]);
        style.flexGrow = 1;
        style.minHeight = 0;

        var personal = MakeCard();
        personal.style.flexShrink = 0;
        personal.style.paddingTop = personal.style.paddingBottom = 5;
        var controls = MakeActionRow();
        personal.Add(controls);
        var personalTitle = MakeLabel(text["playerPersonalAbilities"], BodyText, Ink);
        personalTitle.style.marginRight = 16;
        personalTitle.style.height = CheckboxHeight;
        personalTitle.style.marginTop = personalTitle.style.marginBottom = 0;
        personalTitle.style.paddingTop = personalTitle.style.paddingBottom = 0;
        personalTitle.style.unityTextAlign = UnityEngine.TextAnchor.MiddleLeft;
        controls.Add(personalTitle);
        stamina = MakeCheckbox(text["playerUnlimitedStamina"], value =>
        {
            if (abilities.CanConfigure)
                abilities.Stamina.Value = value;
        });
        invincible = MakeCheckbox(text["playerInvincible"], value =>
        {
            if (abilities.CanConfigure)
                abilities.Invincible.Value = value;
        });
        stamina.style.marginRight = invincible.style.marginRight = 14;
        controls.Add(stamina);
        controls.Add(invincible);
        flight = MakeCheckbox(text["playerFlightToggle"], enabled =>
        {
            if (enabled == abilities.IsFlying)
                return;
            bool changed = abilities.ToggleFlight();
            notify(text[changed
                ? abilities.IsFlying ? "playerFlightStarted" : "playerFlightStopped"
                : "playerActionUnavailable"], changed);
            RefreshPersonalAbilities();
        });
        var flightControls = MakeActionRow();
        flightControls.style.flexWrap = Wrap.NoWrap;
        flightControls.style.flexShrink = 0;
        var flightHint = MakeLabel(string.Empty, SmallText, Muted);
        flightHint.style.whiteSpace = WhiteSpace.Normal;
        flightHint.style.display = DisplayStyle.None;
        var flightKey = shortcutCapture.CreateButton(abilities.FlightShortcut, flightHint, 148,
            captionKey: "playerFlightKeyButton");
        flightKey.style.height = CheckboxHeight;
        flightKey.style.marginLeft = 6;
        flightControls.Add(flight);
        flightControls.Add(flightKey);
        controls.Add(flightControls);
        var changeKeyHelp = MakeLabel(text["playerFlightKeyHelp"], SmallText, Muted);
        changeKeyHelp.style.marginLeft = 8;
        changeKeyHelp.style.whiteSpace = WhiteSpace.Normal;
        changeKeyHelp.style.maxWidth = Length.Percent(100);
        controls.Add(changeKeyHelp);
        personal.Add(flightHint);
        Add(personal);
        RegisterCallback<AttachToPanelEvent>(_ => RefreshPersonalAbilities());

        var columns = MakeCard();
        columns.style.flexGrow = 1;
        columns.style.flexBasis = 0;
        columns.style.minHeight = 0;
        columns.style.paddingLeft = columns.style.paddingRight = 0;
        columns.style.paddingTop = columns.style.paddingBottom = 0;
        columns.style.marginBottom = 0;
        Add(columns);

        var list = new VisualElement();
        list.style.minWidth = 0;
        list.style.minHeight = 72;
        list.style.paddingLeft = list.style.paddingRight = 10;
        list.style.paddingTop = 6;
        list.style.paddingBottom = 10;
        list.style.borderRightColor = list.style.borderBottomColor = Divider;
        columns.Add(list);
        var rosterHeader = MakeControlRow(list, text["playerRoster"], first: true);
        rosterHeader.style.minHeight = 33;
        rosterHeader.style.flexShrink = 0;
        rosterHeader.style.marginBottom = 3;
        count = MakeLabel(string.Empty, SmallText, Muted);
        count.style.flexShrink = 0;
        rosterHeader.Add(count);
        var rosterScroll = MakeScrollView();
        rosterScroll.style.flexBasis = 0;
        rosterScroll.contentViewport.parent.style.flexBasis = 0;
        list.Add(rosterScroll);
        rows = rosterScroll.contentContainer;
        rows.style.flexShrink = 0;
        rows.style.paddingLeft = rows.style.paddingRight = 3;
        rows.style.paddingBottom = 3;

        detailScroll = MakeScrollView();
        detailScroll.style.flexBasis = 0;
        detailScroll.style.minWidth = 0;
        detailScroll.contentViewport.parent.style.flexBasis = 0;
        detailScroll.contentContainer.style.flexShrink = 0;
        detailScroll.contentContainer.style.paddingLeft = detailScroll.contentContainer.style.paddingRight = 16;
        detailScroll.contentContainer.style.paddingTop = 12;
        detailScroll.contentContainer.style.paddingBottom = 10;
        columns.Add(detailScroll);

        selectedName = MakeHeading(text["playerActions"]);
        selectedName.style.minWidth = 0;
        selectedName.style.marginBottom = 4;
        detailScroll.Add(selectedName);
        selectedStatus = MakeLabel(string.Empty, BodyText, Muted);
        selectedStatus.style.whiteSpace = WhiteSpace.Normal;
        detailScroll.Add(selectedStatus);
        selectedAccount = MakeLabel(string.Empty, SmallText, Muted);
        selectedAccount.style.whiteSpace = WhiteSpace.Normal;
        selectedAccount.style.marginTop = 2;
        detailScroll.Add(selectedAccount);

        var rescueActions = AddGroup("playerRescueGroup", out _);
        rescue = AddAction(rescueActions, "healPlayer", RescueSelected);

        var movement = AddGroup("playerMoveGroup", out _);
        moveButtons = new[]
        {
            AddMove("playerMoveTo", PlayerRoster.Move.ToPlayer),
            AddMove("playerMoveHere", PlayerRoster.Move.BringPlayer),
            AddMove("playerMoveTruck", PlayerRoster.Move.ToTruck),
        };

        var interaction = AddGroup("playerInteractionGroup", out _);
        copyOutfit = AddAction(interaction, "copyOutfit", CopyOutfit);
        var voice = AddGroup("playerVoiceGroup", out _);
        volume = MakeNumberControl(string.Empty, PlayerMute.DefaultVolume, 0, PlayerMute.MaximumVolume);
        volume.style.width = 112;
        volume.style.maxWidth = Length.Percent(100);
        volume.style.marginTop = 0;
        volume.labelElement.style.display = DisplayStyle.None;
        volume.tooltip = text["playerVoiceVolume"];
        voice.Add(volume);
        volumeValue = MakeLabel("—", BodyText, Ink);
        volumeValue.style.minWidth = 40;
        volumeValue.style.marginLeft = 6;
        volumeValue.style.marginRight = 8;
        voice.Add(volumeValue);
        volume.RegisterValueChangedCallback(evt =>
        {
            if (selection is { } player)
                PlayerMute.SetVolume(player, evt.newValue);
            volumeValue.text = $"{evt.newValue}%";
        });
        mute = AddAction(voice, "playerMute", ToggleMute);

        var access = AddGroup("playerAccessGroup", out _);
        admin = AddAction(access, "adminGrant", ToggleAdmin);

        var moderation = AddGroup("playerModerationGroup", out var moderationSection);
        kick = AddAction(moderation, "kickPlayer", AskKick, ButtonTone.Destructive);
        banRoom = AddAction(moderation, "banRoom", () => AskBan(false), ButtonTone.Destructive);
        banPermanent = AddAction(moderation, "banPermanent", () => AskBan(true), ButtonTone.Destructive);
        kickPrompt = MakeLabel(string.Empty, BodyText, Danger);
        kickPrompt.style.whiteSpace = WhiteSpace.Normal;
        kickPrompt.style.marginBottom = 6;
        kickPrompt.style.display = DisplayStyle.None;
        moderationSection.Add(kickPrompt);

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

        (PlayerRoster.Move, Button) AddMove(string caption, PlayerRoster.Move action)
        {
            var button = AddAction(movement, caption, () =>
            {
                if (selection is not { } player)
                    return;
                string result = this.movePlayer(player, action);
                notify(text[result], result == "playerMoveSent");
            });
            button.tooltip = text["playerMoveRequiresHost"];
            return (action, button);
        }

        void ApplyLayout(bool wide)
        {
            columns.style.flexDirection = wide ? FlexDirection.Row : FlexDirection.Column;
            list.style.flexBasis = wide ? new Length(RosterWidth) : Length.Percent(36);
            list.style.flexShrink = 0;
            list.style.borderRightWidth = wide ? 1 : 0;
            list.style.borderBottomWidth = wide ? 0 : 1;
        }

        VisualElement AddGroup(string key, out VisualElement section)
        {
            section = new VisualElement();
            section.style.flexShrink = 0;
            section.style.borderTopColor = Divider;
            section.style.borderTopWidth = 1;
            section.style.paddingTop = section.style.paddingBottom = 3;
            var line = MakeActionRow();
            section.Add(line);
            var heading = MakeLabel(text[key], SmallText, Muted);
            heading.style.width = 84;
            heading.style.flexShrink = 0;
            heading.style.whiteSpace = WhiteSpace.Normal;
            line.Add(heading);
            var actions = MakeActionRow();
            actions.style.flexGrow = 1;
            actions.style.flexBasis = 204;
            line.Add(actions);
            detailScroll.Add(section);
            return actions;
        }

        Button AddAction(VisualElement row, string key, Action action, ButtonTone tone = ButtonTone.Standard)
        {
            var button = MakeButton(text[key], action, tone);
            button.style.marginRight = 6;
            button.style.marginTop = button.style.marginBottom = 2;
            row.Add(button);
            return button;
        }
    }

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
            int first = roster.FindIndex(player => player.IsHost);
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
            row.style.height = 42;
            row.style.flexShrink = 0;
            string displayName = DisplayName(player);
            bool duplicate = duplicateNames.Contains(displayName) && player.ActorNumber > 0;
            string caption = duplicate ? $"{displayName} · #{player.ActorNumber}" : displayName;
            string status = Status(player);
            row.tooltip = $"{caption} · {status}";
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
            rows.Add(row);
        }
    }

    private static void SetRosterSelection(Button row, bool selected) =>
        SetButtonSelected(row, selected, WindowBackground, AccentBackground);

    private void RefreshActions()
    {
        RefreshPersonalAbilities();
        bool canManage = GameManager.instance && SemiFunc.IsMasterClientOrSingleplayer();
        bool canRescue = PlayerRoster.IsActiveRound();
        bool canKick = selection is { } player && (PlayerRoster.CanKick(player) || admins.CanAct(player, RoomAdmins.Action.Kick));
        bool canCopy = selection is { } source && PlayerOutfit.CanSelect(source);
        selectedName.text = selection is { } selected ? DisplayName(selected) : text["playerActions"];
        selectedName.tooltip = selectedName.text;
        selectedStatus.text = selection is { } target
            ? $"{Status(target)}  ·  {text.Format("playerHealthReadout", HealthText(target))}  ·  {text.Format("playerPingReadout", PingText(target))}"
            : text["selectPlayer"];
        string? account = selection?.AccountId;
        selectedAccount.text = account != null ? text.Format("playerAccountId", account) : string.Empty;
        selectedAccount.style.display = account != null ? DisplayStyle.Flex : DisplayStyle.None;
        rescue.text = selection?.Life == PlayerLife.Dead ? text["revive"] : text["healPlayer"];
        SetControlEnabled(rescue, selection is { } rescueTarget
            && (rescueTarget.NeedsHealing && canRescue || rescueTarget.CanRevive)
            && (canManage || admins.CanAct(rescueTarget, RescueAction(rescueTarget))));
        foreach (var (action, button) in moveButtons)
            SetControlEnabled(button, canManage && selection is { } targetPlayer && PlayerRoster.CanMove(targetPlayer, action));
        SetControlEnabled(kick, canKick);
        bool canBan = selection is { } banTarget && bans.CanBan(banTarget);
        SetControlEnabled(banRoom, canBan);
        SetControlEnabled(banPermanent, canBan);
        banRoom.tooltip = banPermanent.tooltip = canManage && canKick && !canBan ? text["banIdentityUnavailable"] : string.Empty;
        admin.text = selection is { } candidate && canManage && admins.HasGrant(candidate) ? text["adminRevoke"] : text["adminGrant"];
        SetControlEnabled(admin, selection is { } grant && admins.CanGrant(grant));
        admin.tooltip = text["adminScope"];
        SetControlEnabled(copyOutfit, canCopy);
        SetControlEnabled(mute, selection is { } speaker && PlayerMute.CanToggle(speaker));
        mute.text = selection is { } muted && PlayerMute.IsMuted(muted) ? text["playerUnmute"] : text["playerMute"];
        int? gain = selection is { } voicePlayer ? PlayerMute.ReadVolume(voicePlayer) : null;
        volume.SetValueWithoutNotify(gain ?? PlayerMute.DefaultVolume);
        volumeValue.text = gain is int percent ? $"{percent}%" : "—";
        SetControlEnabled(volume, gain.HasValue);
        if (!canKick)
            HideKickConfirmation();

    }

    private void RefreshPersonalAbilities()
    {
        SetCheckboxValue(stamina, abilities.Stamina.Value);
        SetCheckboxValue(invincible, abilities.Invincible.Value);
        SetControlEnabled(stamina, abilities.CanConfigure);
        SetControlEnabled(invincible, abilities.CanConfigure);
        SetCheckboxValue(flight, abilities.IsFlying);
        SetControlEnabled(flight, abilities.IsFlying || abilities.CanFly);
        flight.tooltip = text["playerFlightProtection"] + "\n" + text["playerFlightControls"];
    }

    private void RescueSelected()
    {
        if (selection is not { } player)
            return;
        if (admins.CanRequest)
        {
            NotifyResult(admins.Send(player, RescueAction(player)), "adminRequestSent");
            return;
        }
        if (player.CanRevive)
            NotifyResult(revivePlayer(player).ToString(), nameof(ReviveResult.Revived));
        else
            NotifyResult(healPlayer(player) ? "healSent" : "playerActionUnavailable", "healSent");
    }

    private static RoomAdmins.Action RescueAction(PlayerSummary player) =>
        player.CanRevive ? RoomAdmins.Action.Revive : RoomAdmins.Action.Heal;

    private void CopyOutfit()
    {
        if (selection is not { } player)
            return;

        var outcome = copyPlayerOutfit(player);
        string message = outcome switch
        {
            null => text["copyOutfitUnavailable"],
            { Changed: false, Skipped: 0 } => text["outfitAlreadyMatches"],
            { Changed: false } result => text.Format("outfitUnchangedPartial", result.Skipped),
            { Skipped: 0 } => text["outfitCopied"],
            { } result => text.Format("outfitCopiedPartial", result.Skipped),
        };
        notify(message, outcome != null);
    }

    private void AskKick()
    {
        if (kickConfirmation.TryConfirm(kick))
            return;
        if (selection is not { } player || (!PlayerRoster.CanKick(player) && !admins.CanAct(player, RoomAdmins.Action.Kick)))
            return;
        kickConfirmation.Arm(kick, text["confirmKick"], KickSelected, kickPrompt,
            text.Format("kickPrompt", $"{DisplayName(player)} · #{player.ActorNumber}"));
    }

    internal void HideKickConfirmation() => kickConfirmation.Reset();

    private void AskBan(bool permanent)
    {
        var button = permanent ? banPermanent : banRoom;
        if (kickConfirmation.TryConfirm(button))
            return;
        if (selection is not { } player || !bans.CanBan(player))
            return;

        kickConfirmation.Arm(button, text["banConfirm"], () => NotifyResult(bans.Ban(player, permanent), "banApplied"),
            kickPrompt, text.Format(permanent ? "banConfirmPermanent" : "banConfirmRoom", DisplayName(player)));
    }

    private void ToggleMute()
    {
        if (selection is not { } player || PlayerMute.Toggle(player) is not bool enabled)
            return;
        activity.Add(enabled ? "playerMute" : "playerUnmute", player.Name, player.AccountId, "activitySuccess");
        notify(text[enabled ? "playerMuted" : "playerUnmuted"], true);
        RefreshActions();
    }

    private void ToggleAdmin()
    {
        if (selection is not { } player || !admins.CanGrant(player))
            return;
        HideKickConfirmation();
        string result = admins.Toggle(player);
        notify(text[result], result is "adminGranted" or "adminRevoked");
        RefreshActions();
    }

    private void KickSelected()
    {
        HideKickConfirmation();
        if (selection is { } player)
        {
            if (admins.CanRequest)
                NotifyResult(admins.Send(player, RoomAdmins.Action.Kick), "adminRequestSent");
            else
                NotifyResult(kickPlayer(player) ? "kickSent" : "playerActionUnavailable", "kickSent");
        }
    }

    private void NotifyResult(string result, string success) => notify(text[result], result == success);

    private string DisplayName(PlayerSummary player) => string.IsNullOrWhiteSpace(player.Name) ? text["unnamed"] : player.Name;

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
