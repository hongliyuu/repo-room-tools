using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.UI.Controls;

internal static class ListControls
{
    internal static void StyleListRow(VisualElement row)
    {
        row.style.flexShrink = 0;
        row.style.borderBottomWidth = 1;
        row.style.borderBottomColor = Divider;
        row.style.paddingTop = row.style.paddingBottom = 3;
    }

    internal const int ObjectListRowHeight = 39;

    internal static void StyleObjectListRow(VisualElement row)
    {
        StyleListRow(row);
        row.style.minHeight = ObjectListRowHeight;
        row.style.paddingLeft = row.style.paddingRight = 8;
    }

    internal static void StyleObjectListName(TextElement name)
    {
        name.style.flexGrow = 1;
        name.style.flexBasis = 0;
        name.style.minWidth = 0;
        Truncate(name);
    }

    // 正式列表和组件预览共用表头的行高、底色和上边圆角。
    internal static void StyleTableHeader(VisualElement row)
    {
        row.style.minHeight = 29;
        row.style.backgroundColor = WindowBackground;
        row.style.borderTopLeftRadius = row.style.borderTopRightRadius = 6;
    }

    // 所有表头列共用文字样式，列名统一从左侧起读。
    internal static Label MakeTableHeaderLabel(string caption)
    {
        var label = MakeLabel(caption, SmallText, Muted);
        label.style.unityFontStyleAndWeight = FontStyle.Normal;
        label.style.unityTextAlign = TextAnchor.MiddleLeft;
        label.tooltip = caption;
        Truncate(label);
        return label;
    }

    internal static void AddListActionSlot(VisualElement actions, VisualElement slot)
    {
        slot.style.flexBasis = 0;
        slot.style.flexGrow = 1;
        slot.style.minWidth = 0;
        slot.style.marginLeft = 4;
        if (slot is Button button)
        {
            button.style.marginTop = button.style.marginBottom = 0;
            button.style.paddingLeft = button.style.paddingRight = 4;
            Truncate(button);
        }
        actions.Add(slot);
    }

    internal static ScrollView MakeScrollView(bool page = false)
    {
        var scroll = new ScrollView(ScrollViewMode.Vertical);
        StyleScrollView(scroll, page);
        return scroll;
    }

    internal static void StyleListView(ListView list)
    {
        // Each page already reports its empty state through a localized status label.
        list.makeNoneElement = () => new VisualElement { pickingMode = PickingMode.Ignore };
        if (list.Q<ScrollView>() is { } scroll)
            StyleScrollView(scroll);
    }

    internal static void StyleScrollView(ScrollView scroll, bool page = false)
    {
        scroll.style.flexGrow = 1;
        scroll.style.minHeight = 0;
        scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
        scroll.verticalScrollerVisibility = ScrollerVisibility.Auto;
        scroll.contentViewport.style.flexGrow = 1;
        scroll.contentViewport.style.overflow = Overflow.Hidden;
        scroll.contentViewport.parent.style.flexDirection = FlexDirection.Row;
        scroll.contentViewport.parent.style.flexGrow = 1;
        scroll.verticalScroller.style.width = 8;
        scroll.verticalScroller.style.marginLeft = 5;
        if (page)
        {
            // Use the window's right padding so the content width is stable when scrolling starts.
            scroll.style.overflow = Overflow.Visible;
            scroll.contentViewport.parent.style.overflow = Overflow.Visible;
            var scrollbar = scroll.verticalScroller.style;
            scrollbar.position = Position.Absolute;
            scrollbar.top = scrollbar.bottom = 0;
            scrollbar.right = -12;
            scrollbar.marginLeft = 0;
        }
        scroll.verticalScroller.style.backgroundColor = Divider;
        scroll.verticalScroller.lowButton.style.display = DisplayStyle.None;
        scroll.verticalScroller.highButton.style.display = DisplayStyle.None;
        scroll.verticalScroller.slider.style.flexGrow = 1;
        var thumb = scroll.verticalScroller.slider.Q(className: BaseSlider<float>.draggerUssClassName);
        if (thumb != null)
        {
            thumb.style.width = 8;
            thumb.style.backgroundColor = Muted;
            Round(thumb, 4);
        }
    }

    // 表头和数据行使用相同的列起点，首列吃掉剩余空间。
    internal static VisualElement MakeTableRow(string first, bool heading, bool selected,
        params (string Caption, int Width)[] columns)
    {
        var row = MakeActionRow();
        row.style.flexWrap = Wrap.NoWrap;
        row.style.minHeight = 30;
        row.style.paddingLeft = row.style.paddingRight = 10;
        row.style.backgroundColor = selected ? AccentBackground : Color.clear;
        row.style.borderBottomWidth = 1;
        row.style.borderBottomColor = Divider;
        if (heading)
            StyleTableHeader(row);
        var nameLabel = MakeCell(first, 13);
        nameLabel.style.flexGrow = 1;
        Truncate(nameLabel);
        row.Add(nameLabel);
        foreach (var (caption, width) in columns)
        {
            var metric = MakeCell(caption, BodyText);
            metric.style.width = width;
            metric.style.flexShrink = 0;
            row.Add(metric);
        }
        return row;

        Label MakeCell(string caption, int dataSize)
        {
            if (heading)
                return MakeTableHeaderLabel(caption);

            var label = MakeLabel(caption, dataSize, Ink);
            label.style.unityFontStyleAndWeight = FontStyle.Normal;
            label.style.unityTextAlign = TextAnchor.MiddleLeft;
            return label;
        }
    }
}
