using Photon.Realtime;
using RoomTools.Game;
using RoomTools.Localization;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Rooms;

internal sealed class RoomStatusOverlay : VisualElement
{
    private readonly UiText text;
    private readonly Label room;
    private readonly Label notice;
    private float noticeUntil;
    private string? noticeText;

    internal RoomStatusOverlay(UiText text)
    {
        this.text = text;
        pickingMode = PickingMode.Ignore;
        style.position = Position.Absolute;
        style.left = style.bottom = 16;
        style.maxWidth = Length.Percent(42);
        style.unityFontStyleAndWeight = FontStyle.Normal;
        style.display = DisplayStyle.None;

        notice = MakeLabel(string.Empty, 14, Color.white);
        notice.style.textShadow = new TextShadow { offset = new Vector2(0, 1), blurRadius = 1, color = new Color(0, 0, 0, 0.75f) };
        notice.style.whiteSpace = WhiteSpace.Normal;
        notice.style.marginBottom = 4;
        notice.style.display = DisplayStyle.None;
        Add(notice);

        room = MakeLabel(string.Empty, 14, Color.white);
        room.style.textShadow = new TextShadow { offset = new Vector2(0, 1), blurRadius = 1, color = new Color(0, 0, 0, 0.75f) };
        room.style.whiteSpace = WhiteSpace.Normal;
        Add(room);
    }

    internal void ShowPlayerJoined(string name) => ShowNotice(text.Format("playerJoinedNotice", name));

    internal void ShowPlayerLeft(string name) => ShowNotice(text.Format("playerLeftNotice", name));

    private void ShowNotice(string message)
    {
        noticeText = message;
        notice.text = message;
        notice.style.display = DisplayStyle.Flex;
        noticeUntil = Time.unscaledTime + 10f;
    }

    internal void Refresh(Room? current, bool showStatus)
    {
        bool hasNotice = noticeText != null && Time.unscaledTime < noticeUntil;
        if (!hasNotice)
        {
            noticeText = null;
            notice.style.display = DisplayStyle.None;
        }
        bool hasStatus = current != null && showStatus;
        style.display = hasNotice || hasStatus ? DisplayStyle.Flex : DisplayStyle.None;
        if (!hasStatus)
        {
            room.text = string.Empty;
            return;
        }

        string status = $"{DescribeOccupancy(text, current!)}  ·  {text[RoomControls.RoomTypeKey(current!)]}  ·  "
            + text[RoomControls.JoinStatusKey(current!)];
        room.text = DescribeRoomName(current!, status);
    }

    internal static string DescribeOccupancy(UiText text, Room current) =>
        current.MaxPlayers > 0 ? text.Format("roomOccupancy", current.PlayerCount, current.MaxPlayers)
            : text.Format("roomOccupancyUnlimited", current.PlayerCount);

    internal static string DescribeRoomName(Room current, string status)
    {
        string? name = RoomControls.PublicRoomName(current);
        return string.IsNullOrWhiteSpace(name) ? status : $"{name}  ·  {status}";
    }
}
