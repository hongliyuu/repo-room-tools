using System.Collections.Generic;
using System.Linq;
using RoomTools.Localization;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.UiStyle;

namespace RoomTools.Features.Players;

internal sealed class PlayersPage : VisualElement
{
    private readonly UiText text;
    private readonly Label count;
    private readonly ScrollView list;
    private readonly List<PlayerSummary> displayed = new();

    internal PlayersPage(UiText text)
    {
        this.text = text;
        style.flexGrow = 1;

        count = MakeLabel(text.Format("count", 0), 15, Muted);
        count.style.marginBottom = 10;
        Add(count);

        list = new ScrollView(ScrollViewMode.Vertical);
        list.style.flexGrow = 1;
        list.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
        list.verticalScrollerVisibility = ScrollerVisibility.Auto;
        list.contentViewport.style.flexGrow = 1;
        list.contentViewport.style.overflow = Overflow.Hidden;
        list.contentViewport.parent.style.flexDirection = FlexDirection.Row;
        list.contentViewport.parent.style.flexGrow = 1;
        list.verticalScroller.style.width = 8;
        list.verticalScroller.style.marginLeft = 5;
        list.verticalScroller.style.backgroundColor = (Color)new Color32(224, 230, 239, 255);
        list.verticalScroller.lowButton.style.display = DisplayStyle.None;
        list.verticalScroller.highButton.style.display = DisplayStyle.None;
        list.verticalScroller.slider.style.flexGrow = 1;
        var thumb = list.verticalScroller.slider.Q(className: BaseSlider<float>.draggerUssClassName);
        if (thumb != null)
        {
            thumb.style.width = 8;
            thumb.style.backgroundColor = Muted;
            Round(thumb, 4);
        }
        Add(list);
        ShowEmptyState();
    }

    internal void SetPlayers(IReadOnlyList<PlayerSummary> players)
    {
        if (displayed.SequenceEqual(players))
            return;

        displayed.Clear();
        displayed.AddRange(players);
        count.text = text.Format("count", players.Count);
        list.Clear();
        if (players.Count == 0)
        {
            ShowEmptyState();
            return;
        }

        foreach (var player in players)
        {
            var row = new VisualElement();
            row.style.minHeight = 42;
            row.style.marginBottom = 6;
            row.style.paddingLeft = 12;
            row.style.paddingRight = 12;
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.justifyContent = Justify.SpaceBetween;
            row.style.backgroundColor = Surface;
            Round(row, 8);
            Outline(row);

            var name = MakeLabel(string.IsNullOrWhiteSpace(player.Name) ? text["unnamed"] : player.Name, 16, Ink);
            name.style.flexShrink = 1;
            name.style.overflow = Overflow.Hidden;
            name.style.whiteSpace = WhiteSpace.NoWrap;
            name.style.textOverflow = TextOverflow.Ellipsis;
            row.Add(name);

            var role = MakeLabel(text[player.IsHost ? "host" : "guest"], 13, player.IsHost ? Accent : Muted);
            role.style.flexShrink = 0;
            role.style.marginLeft = 10;
            row.Add(role);
            list.Add(row);
        }
    }

    private void ShowEmptyState()
    {
        var status = MakeLabel(text["empty"], 15, Muted);
        status.style.backgroundColor = Surface;
        status.style.height = 56;
        status.style.unityTextAlign = TextAnchor.MiddleCenter;
        Round(status, 8);
        Outline(status);
        list.Add(status);
    }
}
