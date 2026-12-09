using System.Collections.Generic;
using RoomTools.Localization;
using RoomTools.UI.Controls;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Fields.DropdownFields;
using static RoomTools.UI.Controls.Fields.SliderFields;
using static RoomTools.UI.Controls.Fields.ToggleFields;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Rooms;

// 房间页签中的对局状态设置；所有选项只影响本机 HUD。
internal sealed class MatchStatusPage : VisualElement
{
    internal MatchStatusPage(UiText text, MatchStatusSettings settings)
    {
        style.flexGrow = 1;
        style.minHeight = 0;
        var scroll = MakeScrollView(page: true);
        Add(scroll);

        var card = new SectionCard(text["matchStatusTab"]);
        card.style.flexShrink = 0;
        scroll.Add(card);
        var body = card.Body;

        AddCompactSwitch(body, text["matchStatusEnable"], settings.Enabled.Value, value => settings.Enabled.Value = value);

        var positionRow = MakeControlRow(body, text["matchStatusPosition"]);
        var corners = new List<string> { text["matchStatusBottomLeft"], text["matchStatusBottomRight"] };
        var position = MakeDropdown(corners, settings.Corner.Value == MatchStatusCorner.BottomRight ? 1 : 0, 160);
        position.RegisterValueChangedCallback(_ => settings.Corner.Value = position.index == 1
            ? MatchStatusCorner.BottomRight
            : MatchStatusCorner.BottomLeft);
        positionRow.Add(position);

        AddCompactSwitch(body, text["matchStatusRoom"], settings.Room.Value, value => settings.Room.Value = value);
        var playersRow = MakeActionRow();
        playersRow.style.flexWrap = Wrap.Wrap;
        body.Add(playersRow);
        var playerList = AddCompactSwitch(playersRow, text["matchStatusPlayersToggle"], settings.Players.Value,
            value => settings.Players.Value = value);
        var playerHealth = AddCompactSwitch(playersRow, text["matchStatusPlayerHealthToggle"],
            settings.PlayerHealth.Value, value => settings.PlayerHealth.Value = value);
        var playerDistance = AddCompactSwitch(playersRow, text["matchStatusPlayerDistanceToggle"],
            settings.PlayerDistance.Value, value => settings.PlayerDistance.Value = value);
        SetControlEnabled(playerHealth, settings.Players.Value);
        SetControlEnabled(playerDistance, settings.Players.Value);
        playerList.RegisterValueChangedCallback(evt =>
        {
            SetControlEnabled(playerHealth, evt.newValue);
            SetControlEnabled(playerDistance, evt.newValue);
        });
        var noticeRow = MakeActionRow();
        noticeRow.style.flexWrap = Wrap.Wrap;
        body.Add(noticeRow);
        var notices = AddCompactSwitch(noticeRow, text["matchStatusNotices"], settings.Notices.Value,
            value => settings.Notices.Value = value);
        var secondsLabel = MakeLabel(text["matchStatusNoticeSeconds"], BodyText, Muted);
        secondsLabel.style.marginLeft = 8;
        secondsLabel.style.marginRight = 6;
        noticeRow.Add(secondsLabel);
        var (seconds, _) = AddSliderWithReadout(noticeRow, settings.NoticeSeconds.Value, 1, 30,
            value => $"{value}s", value => settings.NoticeSeconds.Value = value, width: 170);
        SetControlEnabled(seconds, settings.Notices.Value);
        notices.RegisterValueChangedCallback(evt => SetControlEnabled(seconds, evt.newValue));

        AddCompactSwitch(body, text["matchStatusShortcutToggle"], settings.Shortcut.Value,
            value => settings.Shortcut.Value = value);
    }
}
