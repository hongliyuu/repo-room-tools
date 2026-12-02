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

    internal RoomStatusOverlay(UiText text)
    {
        this.text = text;
        pickingMode = PickingMode.Ignore;
        style.position = Position.Absolute;
        style.left = style.bottom = 16;
        style.maxWidth = Length.Percent(42);
        style.unityFontStyleAndWeight = FontStyle.Normal;
        style.display = DisplayStyle.None;

        room = MakeLabel(string.Empty, 14, Color.white);
        room.style.textShadow = new TextShadow { offset = new Vector2(0, 1), blurRadius = 1, color = new Color(0, 0, 0, 0.75f) };
        room.style.whiteSpace = WhiteSpace.Normal;
        Add(room);
    }

    internal void Refresh(Room? current)
    {
        style.display = current != null ? DisplayStyle.Flex : DisplayStyle.None;
        if (current == null)
            return;

        string status = $"{DescribeOccupancy(text, current)}  ·  {text[RoomControls.RoomTypeKey(current)]}  ·  "
            + text[RoomControls.JoinStatusKey(current)];
        room.text = DescribeRoomName(current, status);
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
