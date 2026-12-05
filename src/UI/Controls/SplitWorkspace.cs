using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.UI.Controls;

// 列表与详情共用响应式两栏，窄窗口时按上下顺序排列。
internal sealed class SplitWorkspace : VisualElement
{
    internal VisualElement ListPane { get; }
    internal VisualElement DetailPane { get; }

    internal SplitWorkspace()
    {
        style.flexGrow = 1;
        style.minHeight = 0;
        style.minWidth = 0;
        style.flexDirection = FlexDirection.Row;

        ListPane = MakePane(0.42f);
        DetailPane = MakePane(0.58f);
        DetailPane.style.marginLeft = 8;
        Add(ListPane);
        Add(DetailPane);
        RegisterCallback<GeometryChangedEvent>(Arrange);
    }

    private void Arrange(GeometryChangedEvent evt)
    {
        bool stacked = evt.newRect.width > 0 && evt.newRect.width < NarrowWorkspaceWidth;
        style.flexDirection = stacked ? FlexDirection.Column : FlexDirection.Row;
        ListPane.style.flexBasis = stacked ? new StyleLength(StyleKeyword.Auto) : new StyleLength(0f);
        ListPane.style.minHeight = stacked ? 180 : 0;
        DetailPane.style.marginLeft = stacked ? 0 : 8;
        DetailPane.style.marginTop = stacked ? 8 : 0;
    }

    private static VisualElement MakePane(float grow)
    {
        var pane = new VisualElement();
        pane.style.flexGrow = grow;
        pane.style.flexBasis = 0;
        pane.style.minWidth = 0;
        pane.style.minHeight = 0;
        pane.style.overflow = Overflow.Hidden;
        return pane;
    }
}

