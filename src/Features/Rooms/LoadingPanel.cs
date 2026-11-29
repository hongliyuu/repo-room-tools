using System;
using System.Text;
using RoomTools.Game;
using RoomTools.Localization;
using UnityEngine.UIElements;
using static RoomTools.UI.UiStyle;

namespace RoomTools.Features.Rooms;

internal sealed class LoadingPanel : VisualElement
{
    private readonly UiText text;
    private readonly Label label;

    internal LoadingPanel(UiText text)
    {
        this.text = text;
        pickingMode = PickingMode.Ignore;
        style.position = Position.Absolute;
        style.top = style.right = 18;
        style.maxWidth = Length.Percent(45);
        style.backgroundColor = Surface;
        style.paddingLeft = style.paddingRight = 14;
        style.paddingTop = style.paddingBottom = 10;
        Round(this, 8);
        Outline(this);
        label = MakeLabel(string.Empty, BodyText, Ink);
        label.style.whiteSpace = WhiteSpace.Normal;
        Add(label);
        style.display = DisplayStyle.None;
    }

    internal void Refresh(LoadingStatus loading)
    {
        bool shown = loading.Active && loading.Seconds >= 3;
        style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
        if (!shown)
            return;

        var caption = new StringBuilder(text.Format("loadingStarted", loading.Seconds));
        caption.AppendLine().Append(text.Format("loadProgress", loading.Players.Count - loading.WaitingCount, loading.Players.Count));
        int shownPlayers = Math.Min(10, loading.Players.Count);
        int written = 0;
        foreach (var (name, stage) in loading.Players)
        {
            if (stage == "loadReady")
                continue;
            caption.AppendLine().Append(name).Append(" · ").Append(text[stage]);
            if (++written >= shownPlayers)
                break;
        }
        if (written < loading.WaitingCount)
            caption.AppendLine().Append('+').Append(loading.WaitingCount - written);
        if (loading.Seconds >= LoadingStatus.DelayedAfterSeconds && loading.WaitingCount != 0)
            caption.AppendLine().Append(text["loadLong"]);
        label.text = caption.ToString();
    }
}
