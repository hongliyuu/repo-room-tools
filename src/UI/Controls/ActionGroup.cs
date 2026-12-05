using UnityEngine.UIElements;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.UI.Controls;

// 详情区的固定操作分组，统一标题、分隔线和操作行布局。
internal sealed class ActionGroup : VisualElement
{
    internal VisualElement Actions { get; }

    internal ActionGroup(string caption)
    {
        style.flexShrink = 0;
        style.borderTopColor = Divider;
        style.borderTopWidth = 1;
        style.paddingTop = style.paddingBottom = 3;

        var line = MakeActionRow();
        Add(line);
        var heading = MakeLabel(caption, SmallText, Muted);
        heading.style.width = 84;
        heading.style.flexShrink = 0;
        heading.style.whiteSpace = WhiteSpace.Normal;
        line.Add(heading);

        Actions = MakeActionRow();
        Actions.style.flexGrow = 1;
        Actions.style.flexBasis = 204;
        line.Add(Actions);
    }
}
