using System.Globalization;
using Photon.Realtime;
using RoomTools.Game;
using RoomTools.Localization;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Rooms;

// 底部锚定的对局状态：提示在上，房间和收集信息在下；提示出现时整块向上长，底部行不移动。
internal sealed class MatchStatusHud : VisualElement
{
    private readonly UiText text;
    private readonly MatchStatusSettings settings;
    private readonly Label notice;
    private readonly Label room;
    private readonly Label haul;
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

        haul = MakeLabel(string.Empty, 14, Color.white);
        haul.style.textShadow = Shadow;
        haul.style.whiteSpace = WhiteSpace.Normal;
        Add(haul);

        style.left = 16;
    }

    internal void ShowPlayerJoined(string name) => ShowNotice(text.Format("playerJoinedNotice", name));

    internal void ShowPlayerLeft(string name) => ShowNotice(text.Format("playerLeftNotice", name));

    internal void Refresh(Room? current)
    {
        bool enabled = settings.Enabled.Value;
        ApplyCorner();

        bool inLevel = SemiFunc.RunIsLevel()
            && GameDirector.instance
            && GameDirector.instance.currentState == GameDirector.gameState.Main;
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

        var progress = inLevel && settings.Haul.Value ? RunHaul.Read() : default;
        bool hasHaul = enabled && settings.Haul.Value && progress.Total > 0;
        haul.style.display = hasHaul ? DisplayStyle.Flex : DisplayStyle.None;
        if (hasHaul)
        {
            int percent = Mathf.Clamp(progress.Collected * 100 / progress.Total, 0, 100);
            haul.text = string.Format(CultureInfo.CurrentCulture, text["matchStatusHaul"],
                progress.Collected.ToString("N0", CultureInfo.InvariantCulture),
                progress.Total.ToString("N0", CultureInfo.InvariantCulture), percent,
                progress.Lost.ToString("N0", CultureInfo.InvariantCulture));
        }

        style.display = enabled && (hasNotice || hasRoom || hasHaul) ? DisplayStyle.Flex : DisplayStyle.None;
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
