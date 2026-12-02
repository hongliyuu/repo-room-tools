using System;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Buttons;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.UI.Controls;

internal sealed class TabStrip : VisualElement
{
    private readonly Button[] buttons;
    private int selected = -1;
    private int focused = -1;

    // 页签条按文案取宽。窄窗时缩短标签，避免自动换行把页签挤出底板。
    internal TabStrip(int initial, Action<int> changed, params string[] captions)
    {
        style.flexDirection = FlexDirection.Row;
        style.flexWrap = Wrap.NoWrap;
        style.alignSelf = Align.FlexStart;
        style.flexShrink = 0;
        style.maxWidth = Length.Percent(100);
        style.backgroundColor = SidebarBackground;
        style.paddingLeft = style.paddingRight = 2;
        style.paddingTop = style.paddingBottom = 2;
        Round(this, 8);
        Outline(this);

        buttons = new Button[captions.Length];
        for (int i = 0; i < buttons.Length; i++)
        {
            int index = i;
            var button = new Button(() =>
            {
                if (index == selected)
                    return;
                Select(index);
                changed(index);
            }) { text = captions[i], enableRichText = false, tooltip = captions[i] };
            StyleFlatButton(button, Color.clear, Muted, Color.clear);
            button.style.height = 28;
            button.style.paddingLeft = button.style.paddingRight = 10;
            button.style.marginLeft = button.style.marginRight = 1;
            button.style.flexShrink = 1;
            Round(button, 5);
            Truncate(button);
            button.RegisterCallback<FocusInEvent>(_ => SetFocus(index, true));
            button.RegisterCallback<FocusOutEvent>(_ => SetFocus(index, false));
            buttons[i] = button;
            Add(button);
        }
        Select(initial);
    }

    // 程序切换页签时只更新选中外观，避免回调重复进入页面切换。
    internal void Select(int index)
    {
        if (index == selected)
            return;
        int previous = selected;
        selected = index;
        if (previous >= 0)
            Paint(previous);
        Paint(index);
    }

    private void SetFocus(int index, bool hasFocus)
    {
        if (hasFocus)
            focused = index;
        else if (focused == index)
            focused = -1;
        Paint(index);
    }

    // 失焦后仍按当前选中项绘制描边，关闭和重开面板时保持一致。
    private void Paint(int index)
    {
        var button = buttons[index];
        bool active = index == selected;
        button.style.backgroundColor = active ? AccentBackground : Color.clear;
        button.style.color = active ? Accent : Muted;
        SetOutlineColor(button, index == focused ? Accent : active ? SelectionOutline : Color.clear);
    }
}
