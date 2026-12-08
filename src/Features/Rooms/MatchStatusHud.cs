using System.Collections.Generic;
using Photon.Realtime;
using RoomTools.Game;
using RoomTools.Localization;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Rooms;

// 底部锚定的对局状态：提示在上，房间信息和玩家列表在下；提示出现时整块向上长，底部行不移动。
internal sealed class MatchStatusHud : VisualElement
{
    private readonly UiText text;
    private readonly MatchStatusSettings settings;
    private readonly Label notice;
    private readonly Label room;
    private readonly Label players;
    private readonly List<PlayerSummary> roster = new();
    private string? noticeText;
    private float noticeStarted;

    internal MatchStatusHud(UiText text, MatchStatusSettings settings)
    {
        this.text = text;
        this.settings = settings;
        pickingMode = PickingMode.Ignore;
        style.position = Position.Absolute;
        style.bottom = 16;
        style.maxWidth = Length.Percent(46);
        style.flexDirection = FlexDirection.Column;
        style.display = DisplayStyle.None;

        notice = MakeLabel(string.Empty, 14, Color.white);
        notice.style.textShadow = Shadow;
        notice.style.whiteSpace = WhiteSpace.Normal;
        notice.style.marginBottom = 4;
        notice.style.display = DisplayStyle.None;
        Add(notice);

        room = MakeLabel(string.Empty, 14, Color.white);
        room.style.textShadow = Shadow;
        room.style.whiteSpace = WhiteSpace.Normal;
        Add(room);

        players = MakeLabel(string.Empty, 14, Color.white);
        players.style.textShadow = Shadow;
        players.style.whiteSpace = WhiteSpace.Normal;
        players.style.marginTop = 4;
        Add(players);

        style.left = 16;
    }

    internal void ShowPlayerJoined(string name) => ShowNotice(text.Format("playerJoinedNotice", name));

    internal void ShowPlayerLeft(string name) => ShowNotice(text.Format("playerLeftNotice", name));

    internal void Refresh(Room? current)
    {
        bool enabled = settings.Enabled.Value;
        ApplyCorner();

        bool hasNotice = enabled && settings.Notices.Value && noticeText != null
            && Time.unscaledTime - noticeStarted < settings.NoticeSeconds.Value;
        if (!hasNotice)
            noticeText = null;
        notice.style.display = hasNotice ? DisplayStyle.Flex : DisplayStyle.None;

        bool hasRoom = enabled && settings.Room.Value && current != null;
        room.style.display = hasRoom ? DisplayStyle.Flex : DisplayStyle.None;
        if (hasRoom)
        {
            string status = $"{DescribeOccupancy(text, current!)}  ·  {text[RoomControls.RoomTypeKey(current!)]}  ·  "
                + text[RoomControls.JoinStatusKey(current!)];
            room.text = DescribeRoomName(current!, status);
        }

        string? playerList = enabled && settings.Players.Value ? DescribePlayers() : null;
        bool hasPlayers = playerList != null;
        players.style.display = hasPlayers ? DisplayStyle.Flex : DisplayStyle.None;
        if (hasPlayers)
            players.text = playerList!;

        style.display = enabled && (hasNotice || hasRoom || hasPlayers) ? DisplayStyle.Flex : DisplayStyle.None;
    }

    // 每行一个玩家：名字后跟当前血量（100HP）和距本机距离，倒地/死亡显示状态。
    private string? DescribePlayers()
    {
        roster.Clear();
        PlayerRoster.ReadInto(roster);
        if (roster.Count == 0)
            return null;

        bool showHealth = settings.PlayerHealth.Value;
        bool showDistance = settings.PlayerDistance.Value;
        var lines = new List<string>(roster.Count);
        foreach (var player in roster)
        {
            if (player.Life == PlayerLife.Dead)
            {
                lines.Add(text.Format("matchStatusPlayerDead", player.Name));
                continue;
            }
            if (player.Life == PlayerLife.Dying)
            {
                lines.Add(text.Format("matchStatusPlayerDown", player.Name));
                continue;
            }

            string line = showHealth && player.Health is { } hp
                ? text.Format("matchStatusPlayerHealth", player.Name, hp.Current)
                : player.Name;
            if (showDistance && player.Distance is float meters)
                line += "  " + text.Format("matchStatusPlayerDistance", Mathf.RoundToInt(meters));
            lines.Add(line);
        }
        return string.Join("\n", lines);
    }

    private void ShowNotice(string message)
    {
        if (!settings.Enabled.Value || !settings.Notices.Value)
            return;
        noticeText = message;
        noticeStarted = Time.unscaledTime;
    }

    private void ApplyCorner()
    {
        if (settings.Corner.Value == MatchStatusCorner.BottomRight)
        {
            style.left = StyleKeyword.Auto;
            style.right = 16;
        }
        else
        {
            style.left = 16;
            style.right = StyleKeyword.Auto;
        }
    }

    internal static string DescribeOccupancy(UiText text, Room current) =>
        current.MaxPlayers > 0 ? text.Format("roomOccupancy", current.PlayerCount, current.MaxPlayers)
            : text.Format("roomOccupancyUnlimited", current.PlayerCount);

    internal static string DescribeRoomName(Room current, string status)
    {
        string? name = RoomControls.PublicRoomName(current);
        return string.IsNullOrWhiteSpace(name) ? status : $"{name}  ·  {status}";
    }

    private static TextShadow Shadow => new() { offset = new Vector2(0, 1), blurRadius = 1, color = new Color(0, 0, 0, 0.75f) };
}
