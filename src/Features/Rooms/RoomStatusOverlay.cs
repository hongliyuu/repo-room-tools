using System;
using System.Collections.Generic;
using Photon.Realtime;
using RoomTools.Game;
using RoomTools.Localization;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.UiStyle;

namespace RoomTools.Features.Rooms;

internal sealed class RoomStatusOverlay : VisualElement
{
    private readonly UiText text;
    private readonly LateJoining lateJoining;
    private readonly Label room;
    private readonly (VisualElement Row, Label Name, Label Stage)[] joining = new (VisualElement, Label, Label)[3];
    private readonly Label more;

    internal RoomStatusOverlay(UiText text, LateJoining lateJoining)
    {
        this.text = text;
        this.lateJoining = lateJoining;
        pickingMode = PickingMode.Ignore;
        style.position = Position.Absolute;
        style.left = style.bottom = 16;
        style.maxWidth = Length.Percent(42);
        style.unityFontStyleAndWeight = FontStyle.Normal;
        style.display = DisplayStyle.None;

        room = AddLine(14);
        room.style.whiteSpace = WhiteSpace.Normal;
        for (int index = 0; index < joining.Length; index++)
        {
            var row = new VisualElement { pickingMode = PickingMode.Ignore };
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            var name = MakeStatusLabel(BodyText);
            Truncate(name);
            name.style.flexShrink = 1;
            var stage = MakeStatusLabel(BodyText);
            stage.style.whiteSpace = WhiteSpace.Normal;
            stage.style.marginLeft = 6;
            row.Add(name);
            row.Add(stage);
            Add(row);
            joining[index] = (row, name, stage);
        }
        more = AddLine(BodyText);
    }

    internal void Refresh(Room? current, IReadOnlyList<(string Name, string Stage, int Seconds)> arrivals)
    {
        style.display = current != null ? DisplayStyle.Flex : DisplayStyle.None;
        if (current == null)
            return;

        string status = $"{DescribeOccupancy(text, current)}  ·  {text[RoomControls.RoomTypeKey(current)]}  ·  "
            + text[RoomControls.JoinStatusKey(current)];
        room.text = DescribeRoomName(lateJoining, current, status);
        int count = Math.Min(arrivals.Count, joining.Length);
        for (int index = 0; index < joining.Length; index++)
        {
            var (row, nameLabel, stageLabel) = joining[index];
            row.style.display = index < count ? DisplayStyle.Flex : DisplayStyle.None;
            if (index >= count)
                continue;

            var (name, stage, seconds) = arrivals[index];
            nameLabel.text = string.IsNullOrWhiteSpace(name) ? text["unnamed"] : name;
            stageLabel.text = text.Format("midRunStageTime", text[stage], seconds);
        }
        more.style.display = arrivals.Count > count ? DisplayStyle.Flex : DisplayStyle.None;
        if (arrivals.Count > count)
            more.text = text.Format("roomHudMoreArrivals", arrivals.Count - count);
    }

    internal static string DescribeOccupancy(UiText text, Room current) =>
        current.MaxPlayers > 0 ? text.Format("roomOccupancy", current.PlayerCount, current.MaxPlayers)
            : text.Format("roomOccupancyUnlimited", current.PlayerCount);

    internal static string DescribeRoomName(LateJoining lateJoining, Room current, string status)
    {
        string? name = lateJoining.DisplayRoomName(current);
        return string.IsNullOrWhiteSpace(name) ? status : $"{name}  ·  {status}";
    }

    private static Label MakeStatusLabel(int size)
    {
        var label = MakeLabel(string.Empty, size, Color.white);
        label.style.textShadow = new TextShadow { offset = new Vector2(0, 1), blurRadius = 1, color = new Color(0, 0, 0, 0.75f) };
        return label;
    }

    private Label AddLine(int size)
    {
        var line = MakeStatusLabel(size);
        Truncate(line);
        Add(line);
        return line;
    }
}
