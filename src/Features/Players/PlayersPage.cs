using System;
using System.Collections.Generic;
using System.Linq;
using Photon.Pun;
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
    private readonly UiText text;
    private readonly Label count;
    private readonly VisualElement rows;
    private readonly ScrollView detailScroll;
    private readonly Label selectedName;
    private readonly Label selectedStatus;
    private readonly CapabilityBadge scopeBadge;
    private readonly PermissionHint actionHint;
    private readonly PlayerAbilities abilities;
    private readonly Button healTeam;
    private readonly Button reviveTeam;
    private readonly Button returnToTruck;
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

        var toolbar = new ActionToolbar();
        healTeam = MakeButton(text["healTeam"], () => RescueTeam(false));
        reviveTeam = MakeButton(text["reviveTeam"], () => RescueTeam(true));
        returnToTruck = MakeButton(text["teamReturnTruck"], AskReturnToTruck);
        toolbar.AddControl(healTeam);
        toolbar.AddControl(reviveTeam);
        toolbar.AddControl(returnToTruck);
        Add(toolbar);

        var columns = new SectionCard();
        columns.style.flexGrow = 1;
        columns.style.flexBasis = 0;
        columns.style.minHeight = 0;
        columns.style.paddingLeft = columns.style.paddingRight = 0;
        columns.style.paddingTop = columns.style.paddingBottom = 0;
        columns.style.marginBottom = 0;
        Add(columns);

        var list = new VisualElement();
        list.style.flexGrow = 1;
        list.style.minWidth = 0;
        list.style.minHeight = 72;
        list.style.paddingLeft = list.style.paddingRight = 10;
        list.style.paddingTop = 6;
        list.style.paddingBottom = 10;
        list.style.borderRightColor = list.style.borderBottomColor = Divider;
        var workspace = new SplitWorkspace();
        columns.AddContent(workspace);
        workspace.ListPane.Add(list);
        var rosterHeader = MakeControlRow(list, text["playerRoster"], first: true);
        rosterHeader.style.minHeight = 33;
        rosterHeader.style.flexShrink = 0;
        rosterHeader.style.marginBottom = 3;
        count = MakeLabel(string.Empty, SmallText, Muted);
        count.style.flexShrink = 0;
        rosterHeader.Add(count);
        var rosterScroll = MakeScrollView();
        rosterScroll.style.flexGrow = 1;
        rosterScroll.style.flexBasis = 0;
        rosterScroll.contentViewport.parent.style.flexBasis = 0;
        list.Add(rosterScroll);
        rows = rosterScroll.contentContainer;
        rows.style.flexShrink = 0;
        rows.style.paddingLeft = rows.style.paddingRight = 3;
        rows.style.paddingBottom = 3;

        var detail = new DetailPanel();
        workspace.DetailPane.Add(detail);
        detailScroll = MakeScrollView();
        detailScroll.style.flexGrow = 1;
        detailScroll.style.flexBasis = 0;
        detailScroll.style.minWidth = 0;
        detailScroll.contentViewport.parent.style.flexBasis = 0;
        detailScroll.contentContainer.style.flexShrink = 0;
        detailScroll.contentContainer.style.paddingLeft = detailScroll.contentContainer.style.paddingRight = 16;
        detailScroll.contentContainer.style.paddingTop = 12;
        detailScroll.contentContainer.style.paddingBottom = 10;
        detail.AddContent(detailScroll);

        var detailHeader = MakeActionRow();
        detailHeader.style.justifyContent = Justify.SpaceBetween;
        detailScroll.Add(detailHeader);
        selectedName = MakeHeading(text["playerActions"]);
        selectedName.style.minWidth = 0;
        selectedName.style.marginBottom = 4;
        detailHeader.Add(selectedName);
        scopeBadge = new CapabilityBadge(text["playerScopeNone"], SidebarBackground, Muted);
        detailHeader.Add(scopeBadge);
        selectedStatus = MakeLabel(string.Empty, BodyText, Muted);
        selectedStatus.style.whiteSpace = WhiteSpace.Normal;
        detailScroll.Add(selectedStatus);
        actionHint = new PermissionHint(string.Empty);
        detailScroll.Add(actionHint);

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

}
