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

internal sealed class PlayersPage : VisualElement
{
    private const int RosterWidth = 220;
    private const int TwoColumnMinimum = 560;

    private readonly UiText text;
    private readonly Label count;
    private readonly VisualElement rows;
    private readonly ScrollView detailScroll;
    private readonly Label selectedName;
    private readonly Label selectedStatus;
    private readonly PlayerAbilities abilities;
    private readonly VisualElement personalSection;
    private readonly VisualElement flightRow;
    private readonly Toggle stamina;
    private readonly Toggle invincible;
    private readonly Toggle flight;
    private readonly Toggle noStagger;
    private readonly Button rescue;
    private readonly Button kill;
    private readonly Button knockdown;
    private readonly Button transfer;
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
    private readonly PlayerActions playerActions;
    private readonly Action<string, bool> notify;
    private readonly List<PlayerSummary> roster = new();
    private readonly Dictionary<(int Actor, int Avatar), (Label Health, Label Ping)> rowReadouts = new();
    private PlayerSummary? selection;
    private Button? selectedRow;
    private int adminRevision = -1;

    internal PlayersPage(UiText text, PlayerActions playerActions, PlayerBans bans, RoomActivity activity, RoomAdmins admins,
        PlayerAbilities abilities, ShortcutCapture shortcutCapture, Action<string, bool> notify)
    {
        this.text = text;
        this.playerActions = playerActions;
        this.notify = notify;
        this.bans = bans;
        this.activity = activity;
        this.admins = admins;
        this.abilities = abilities;
        style.flexGrow = 1;
        style.minHeight = 0;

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

        var personal = AddGroup("playerPersonalAbilities", out personalSection);
        personal.style.minHeight = ControlHeight + 4;
        stamina = AddCompactSwitch(personal, text["playerUnlimitedStamina"], false,
            value => SetAbility(isStamina: true, value));
        invincible = AddCompactSwitch(personal, text["playerInvincible"], false,
            value => SetAbility(isStamina: false, value));
        noStagger = AddCompactSwitch(personal, text["playerNoStagger"], abilities.NoStaggerValue,
            enabled =>
            {
                if (abilities.CanConfigure)
                    abilities.SetNoStagger(enabled);
                RefreshPersonalAbilities();
            });
        noStagger.tooltip = text["playerNoStaggerHint"];
        flightRow = MakeActionRow();
        flightRow.style.flexWrap = Wrap.Wrap;
        flightRow.style.marginTop = 4;
        personal.Add(flightRow);
        flight = AddCompactSwitch(flightRow, text["playerFlightToggle"], abilities.IsFlying, enabled =>
        {
            if (selection is not { } player || !PlayerAbilities.IsLocal(player) || enabled == abilities.IsFlying)
                return;
            bool changed = abilities.ToggleFlight();
            notify(text[changed
                ? abilities.IsFlying ? "playerFlightStarted" : "playerFlightStopped"
                : "playerActionUnavailable"], changed);
            RefreshPersonalAbilities();
        });
        flight.tooltip = text["playerFlightProtection"] + "\n" + text["playerFlightControls"];
        var shortcutLabel = MakeLabel(text["settingsShortcuts"], BodyText, Ink);
        shortcutLabel.style.marginLeft = 8;
        shortcutLabel.style.marginRight = 8;
        flightRow.Add(shortcutLabel);
        flightRow.Add(shortcutCapture.CreateFixedField(text["playerFlightShortcut"], abilities.FlightShortcut));

        var rescueActions = AddGroup("playerRescueGroup", out _);
        rescue = AddAction(rescueActions, "healPlayer", RescueSelected);

        var control = AddGroup("playerControlGroup", out _);
        kill = AddAction(control, "playerKill", AskKill, ButtonTone.Destructive);
        knockdown = AddAction(control, "playerKnockdown", ToggleKnockdown, ButtonTone.Caution);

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

        var moderation = AddGroup("playerModerationGroup", out _);
        transfer = AddAction(moderation, "roomTransferHost", AskTransferHost, ButtonTone.Caution);
        kick = AddAction(moderation, "kickPlayer", AskKick, ButtonTone.Destructive);
        banRoom = AddAction(moderation, "banRoom", () => AskBan(false), ButtonTone.Destructive);
        banPermanent = AddAction(moderation, "banPermanent", () => AskBan(true), ButtonTone.Destructive);
        ApplyLayout(false);
        columns.RegisterCallback<GeometryChangedEvent>(evt =>
        {
            bool wide = evt.newRect.width >= TwoColumnMinimum;
            if (wide != (evt.oldRect.width >= TwoColumnMinimum))
                ApplyLayout(wide);
        });
        RenderRows();
        RefreshActions();

        (PlayerRoster.Move, Button) AddMove(string caption, PlayerRoster.Move action)
        {
            var button = AddAction(movement, caption, () =>
            {
                if (selection is not { } player)
                    return;
                if (admins.CanRequest)
                {
                    NotifyResult(admins.Send(player, AdminMove(action)), "adminRequestSent");
                    return;
                }
                string result = playerActions.MovePlayer(player, action);
                notify(text[result], result == "playerMoveSent");
            });
            button.tooltip = text[action == PlayerRoster.Move.ToTruck ? "playerMoveTruckHint" : "playerMoveRequiresHost"];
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

    private void RefreshActions()
    {
        RefreshPersonalAbilities();
        bool canManage = GameManager.instance && SemiFunc.IsMasterClientOrSingleplayer();
        bool canRescue = RoundControls.CanEdit;
        bool canKick = selection is { } player && (PlayerRoster.CanKick(player) || admins.CanAct(player, RoomAdmins.Action.Kick));
        bool canCopy = selection is { } source && PlayerOutfit.CanSelect(source);
        selectedName.text = selection is { } selected ? DisplayName(selected) : text["playerActions"];
        selectedName.tooltip = selectedName.text;
        selectedStatus.text = selection is { } target
            ? $"{Status(target)}  ·  {text.Format("playerHealthReadout", HealthText(target))}  ·  {text.Format("playerPingReadout", PingText(target))}"
            : text["selectPlayer"];
        rescue.text = selection?.Life == PlayerLife.Dead ? text["revive"] : text["healPlayer"];
        SetControlEnabled(rescue, selection is { } rescueTarget
            && (rescueTarget.NeedsHealing && canRescue || rescueTarget.CanRevive)
            && (canManage || admins.CanAct(rescueTarget, RescueAction(rescueTarget))));
        foreach (var (action, button) in moveButtons)
            SetControlEnabled(button, selection is { } targetPlayer
                && ((canManage && PlayerRoster.CanMove(targetPlayer, action))
                    || admins.CanAct(targetPlayer, AdminMove(action))));
        SetControlEnabled(kill, selection is { } killTarget
            && ((canManage && PlayerRoster.CanKillPlayer(killTarget)) || admins.CanAct(killTarget, RoomAdmins.Action.Kill)));
        bool down = selection is { } downTarget && PlayerRoster.IsDown(downTarget);
        knockdown.text = text[down ? "playerStandUp" : "playerKnockdown"];
        var knockdownAction = down ? RoomAdmins.Action.StandUp : RoomAdmins.Action.Knockdown;
        SetControlEnabled(knockdown, selection is { } controlTarget
            && ((canManage && (down ? PlayerRoster.CanStandUp(controlTarget) : PlayerRoster.CanKnockdown(controlTarget)))
                || admins.CanAct(controlTarget, knockdownAction)));
        SetControlEnabled(kick, canKick);
        SetControlEnabled(transfer, canManage && selection is { } transferTarget
            && PlayerRoster.CanTransferHost(transferTarget));
        transfer.tooltip = selection is { } transferHint
            && PlayerAbilities.RoomToolsInstalled(transferHint) != true
            ? text["roomTransferHostNeedsMod"] : text["roomTransferHostHint"];
        bool canBan = selection is { } banTarget && (bans.CanBan(banTarget)
            || admins.CanAct(banTarget, RoomAdmins.Action.BanRoom));
        SetControlEnabled(banRoom, canBan);
        SetControlEnabled(banPermanent, canBan);
        banRoom.tooltip = banPermanent.tooltip = canManage && canKick && !canBan ? text["banIdentityUnavailable"] : string.Empty;
        admin.text = selection is { } candidate && canManage && admins.HasGrant(candidate) ? text["adminRevoke"] : text["adminGrant"];
        SetControlEnabled(admin, selection is { } grant && admins.CanGrant(grant));
        admin.tooltip = selection is { } grantHint && PlayerAbilities.RoomToolsInstalled(grantHint) != true
            ? text["adminNeedsMod"] : text["adminScope"];
        SetControlEnabled(copyOutfit, canCopy);
        SetControlEnabled(mute, selection is { } speaker && PlayerMute.CanToggle(speaker));
        mute.text = selection is { } muted && PlayerMute.IsMuted(muted) ? text["playerUnmute"] : text["playerMute"];
        int? gain = selection is { } voicePlayer ? PlayerMute.ReadVolume(voicePlayer) : null;
        volume.SetValueWithoutNotify(gain ?? PlayerMute.DefaultVolume);
        volumeValue.text = gain is int percent ? $"{percent}%" : "—";
        SetControlEnabled(volume, gain.HasValue);
        if (!canKick)
            ConfirmationOverlay.Dismiss(kick);
        if (!canBan)
        {
            ConfirmationOverlay.Dismiss(banRoom);
            ConfirmationOverlay.Dismiss(banPermanent);
        }
    }

    // 玩家切换时回填当前目标的能力。房主覆盖的本机设置只读显示。
    private void RefreshPersonalAbilities()
    {
        bool local = selection is { } player && PlayerAbilities.IsLocal(player);
        var values = selection is { } target ? abilities.Read(target) : null;
        bool showGroup = selection.HasValue && (local || RoomControls.HostRoom != null);
        personalSection.style.display = showGroup ? DisplayStyle.Flex : DisplayStyle.None;
        flightRow.style.display = local ? DisplayStyle.Flex : DisplayStyle.None;
        SetSwitchValue(stamina, values?.Stamina);
        SetSwitchValue(invincible, values?.Invincible);
        bool canEdit = abilities.CanConfigure && values.HasValue;
        SetControlEnabled(stamina, canEdit && (!local || !abilities.StaminaAssigned));
        SetControlEnabled(invincible, canEdit && (!local || !abilities.InvincibleAssigned));
        stamina.tooltip = AbilityHint("playerUnlimitedStamina", abilities.StaminaAssigned);
        invincible.tooltip = AbilityHint("playerInvincible", abilities.InvincibleAssigned);
        SetSwitchValue(flight, abilities.IsFlying);
        SetControlEnabled(flight, abilities.IsFlying || abilities.CanFly);
        noStagger.style.display = local ? DisplayStyle.Flex : DisplayStyle.None;
        SetSwitchValue(noStagger, abilities.NoStaggerValue);
        SetControlEnabled(noStagger, local && abilities.CanConfigure);

        string AbilityHint(string key, bool assigned) =>
            text[local && assigned ? "playerAbilityHostAssigned" : values.HasValue ? key : "playerAbilityUnavailable"];
    }

    private void SetAbility(bool isStamina, bool value)
    {
        if (selection is not { } player || !abilities.Set(player, isStamina, value))
            notify(text["playerActionUnavailable"], false);
        RefreshPersonalAbilities();
    }

    private void AskKill()
    {
        if (selection is not { } player)
            return;
        bool host = GameManager.instance && SemiFunc.IsMasterClientOrSingleplayer();
        if (host ? !PlayerRoster.CanKillPlayer(player) : !admins.CanAct(player, RoomAdmins.Action.Kill))
            return;
        ConfirmationOverlay.Show(kill, text["playerConfirmKill"],
            () => KillSelected(player), text.Format("playerKillPrompt", DisplayName(player)));
    }

    private void KillSelected(PlayerSummary player)
    {
        if (admins.CanRequest)
        {
            NotifyResult(admins.Send(player, RoomAdmins.Action.Kill), "adminRequestSent");
            return;
        }
        NotifyResult(playerActions.Kill(player) ? "playerKilled" : "playerActionUnavailable", "playerKilled");
    }

    private void ToggleKnockdown()
    {
        if (selection is not { } player)
            return;
        bool down = PlayerRoster.IsDown(player);
        var action = down ? RoomAdmins.Action.StandUp : RoomAdmins.Action.Knockdown;
        if (admins.CanRequest)
        {
            NotifyResult(admins.Send(player, action), "adminRequestSent");
            RefreshActions();
            return;
        }
        bool changed = down ? playerActions.StandUp(player) : playerActions.Knockdown(player);
        NotifyResult(changed ? down ? "playerStoodUp" : "playerKnockedDown" : "playerActionUnavailable",
            down ? "playerStoodUp" : "playerKnockedDown");
        RefreshActions();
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
            NotifyResult(playerActions.RevivePlayer(player).ToString(), nameof(ReviveResult.Revived));
        else
            NotifyResult(playerActions.Heal(player) ? "healSent" : "playerActionUnavailable", "healSent");
    }

    private static RoomAdmins.Action RescueAction(PlayerSummary player) =>
        player.CanRevive ? RoomAdmins.Action.Revive : RoomAdmins.Action.Heal;

    private static RoomAdmins.Action AdminMove(PlayerRoster.Move move) => move switch
    {
        PlayerRoster.Move.ToPlayer => RoomAdmins.Action.MoveToPlayer,
        PlayerRoster.Move.BringPlayer => RoomAdmins.Action.BringPlayer,
        _ => RoomAdmins.Action.MoveToTruck
    };

    private void CopyOutfit()
    {
        if (selection is not { } player)
            return;

        var outcome = playerActions.CopyPlayerOutfit(player);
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

    private void AskTransferHost()
    {
        if (selection is not { } player || !PlayerRoster.CanTransferHost(player))
            return;
        ConfirmationOverlay.Show(transfer, text["roomTransferHostConfirm"],
            () =>
            {
                bool transferred = PlayerRoster.TryTransferHost(player);
                notify(text[transferred ? "roomTransferHostDone" : "playerActionUnavailable"], transferred);
                RefreshActions();
            }, text.Format("roomTransferHostPrompt", DisplayName(player)), caution: true);
    }

    private void AskKick()
    {
        if (selection is not { } player || (!PlayerRoster.CanKick(player) && !admins.CanAct(player, RoomAdmins.Action.Kick)))
            return;
        ConfirmationOverlay.Show(kick, text["confirmKick"], () => Kick(player),
            text.Format("kickPrompt", $"{DisplayName(player)} · #{player.ActorNumber}"));
    }

    private void HideKickConfirmation() => ConfirmationOverlay.Dismiss(this);

    private void AskBan(bool permanent)
    {
        var button = permanent ? banPermanent : banRoom;
        if (selection is not { } player)
            return;
        bool allowed = (GameManager.instance && SemiFunc.IsMasterClientOrSingleplayer() && bans.CanBan(player))
            || admins.CanAct(player, permanent ? RoomAdmins.Action.BanPermanent : RoomAdmins.Action.BanRoom);
        if (!allowed)
            return;

        ConfirmationOverlay.Show(button, text["banConfirm"], () =>
        {
            if (admins.CanRequest)
                NotifyResult(admins.Send(player, permanent ? RoomAdmins.Action.BanPermanent : RoomAdmins.Action.BanRoom),
                    "adminRequestSent");
            else
                NotifyResult(bans.Ban(player, permanent), "banApplied");
        }, text.Format(permanent ? "banConfirmPermanent" : "banConfirmRoom", DisplayName(player)));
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

    // 确认后操作发起时选中的玩家，房主管理和协管请求各走原有校验。
    private void Kick(PlayerSummary player)
    {
        if (admins.CanRequest)
            NotifyResult(admins.Send(player, RoomAdmins.Action.Kick), "adminRequestSent");
        else
            NotifyResult(playerActions.Kick(player) ? "kickSent" : "playerActionUnavailable", "kickSent");
    }

    private void NotifyResult(string result, string success) => notify(text[result], result == success);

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
