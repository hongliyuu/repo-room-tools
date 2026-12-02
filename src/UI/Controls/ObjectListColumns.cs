using System;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.UI.Controls;

internal sealed class ObjectListColumns : VisualElement
{
    internal const int ActionSlotWidth = 114;
    private const int CompactHeight = 72;
    private readonly VisualElement identity;
    private readonly bool heading;

    internal Label NameLabel { get; }
    internal Label[] Metrics { get; }
    internal VisualElement Actions { get; }

    internal ObjectListColumns(int actionWidth, bool heading, string nameCaption, string actionsCaption,
        params (int Width, string Caption)[] metrics)
    {
        this.heading = heading;
        StyleObjectListRow(this);
        style.alignItems = Align.Center;
        if (heading)
            StyleTableHeader(this);

        identity = MakeActionRow();
        identity.style.flexWrap = Wrap.NoWrap;
        identity.style.minWidth = 0;
        Add(identity);
        NameLabel = heading ? MakeTableHeaderLabel(nameCaption) : MakeLabel(nameCaption, BodyText, Ink);
        NameLabel.style.unityTextAlign = TextAnchor.MiddleLeft;
        StyleObjectListName(NameLabel);
        identity.Add(NameLabel);
        Metrics = new Label[metrics.Length];
        for (int i = 0; i < metrics.Length; i++)
        {
            var (width, caption) = metrics[i];
            var metric = Metrics[i] = heading ? MakeTableHeaderLabel(caption)
                : MakeLabel(caption, BodyText, Muted);
            metric.style.width = width;
            metric.style.flexShrink = 0;
            metric.style.marginRight = 8;
            metric.style.unityTextAlign = TextAnchor.MiddleLeft;
            Truncate(metric);
            identity.Add(metric);
        }

        Actions = MakeActionRow();
        Actions.style.flexWrap = Wrap.NoWrap;
        Actions.style.flexShrink = 0;
        Actions.style.width = actionWidth;
        Actions.style.maxWidth = Length.Percent(100);
        Add(Actions);
        if (heading)
        {
            var label = MakeTableHeaderLabel(actionsCaption);
            label.style.marginLeft = 4;
            Actions.Add(label);
        }
        Arrange(compact: false);
    }

    // 窄窗把整组操作移到下一行，表头只保留名称和读数。
    internal void Arrange(bool compact)
    {
        bool stacked = compact && !heading;
        style.flexDirection = stacked ? FlexDirection.Column : FlexDirection.Row;
        style.justifyContent = Justify.Center;
        identity.style.flexGrow = stacked ? 0 : 1;
        identity.style.flexBasis = stacked ? new StyleLength(StyleKeyword.Auto) : new StyleLength(0f);
        identity.style.width = stacked ? Length.Percent(100) : StyleKeyword.Auto;
        Actions.style.display = heading && compact ? DisplayStyle.None : DisplayStyle.Flex;
        Actions.style.alignSelf = stacked ? Align.FlexEnd : Align.Center;
        Actions.style.marginTop = stacked ? 4 : 0;
    }

    // 以扣除滚动条后的视口宽度对齐表头，并在跨过断点时调整列表的行高。
    internal void FitToList(ListView list, int minimumWideWidth, Action<bool> reflow)
    {
        bool compact = false;
        list.Q<ScrollView>().contentViewport.RegisterCallback<GeometryChangedEvent>(change =>
        {
            float width = change.newRect.width;
            if (width <= 0)
                return;
            style.width = width;
            bool next = width < minimumWideWidth;
            if (compact == next)
                return;
            compact = next;
            Arrange(compact);
            reflow(compact);
            list.fixedItemHeight = compact ? CompactHeight : ObjectListRowHeight;
        });
    }
}
