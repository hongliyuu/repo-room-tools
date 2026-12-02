using System;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Buttons;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.UI.Controls;

internal static class SegmentedTabs
{
    // 分段按钮平分底板宽度，选中后统一更新样式并通知页面。
    internal static VisualElement MakeSegmentedTabs(int width, Action<int> selected, params string[] captions)
    {
        var modes = MakeActionRow();
        modes.style.alignSelf = Align.FlexStart;
        modes.style.width = width;
        modes.style.maxWidth = Length.Percent(100);
        modes.style.flexWrap = Wrap.NoWrap;
        modes.style.backgroundColor = SidebarBackground;
        modes.style.paddingLeft = modes.style.paddingRight = 3;
        modes.style.paddingTop = modes.style.paddingBottom = 3;
        Round(modes, 8);
        Outline(modes);
        var buttons = new Button[captions.Length];
        for (int index = 0; index < buttons.Length; index++)
        {
            int tab = index;
            var button = new Button(() => Select(tab)) { text = captions[index], enableRichText = false };
            StyleFlatButton(button, Color.clear, Muted, Color.clear);
            button.style.height = 25;
            button.style.minWidth = 0;
            button.style.flexBasis = 0;
            button.style.flexGrow = 1;
            button.style.marginTop = button.style.marginBottom = button.style.marginRight = 0;
            button.style.marginLeft = index == 0 ? 0 : 3;
            Round(button, 5);
            buttons[index] = button;
            modes.Add(button);
        }
        UpdateSelection(0);
        return modes;

        void Select(int index)
        {
            UpdateSelection(index);
            selected(index);
        }

        void UpdateSelection(int index)
        {
            for (int tab = 0; tab < buttons.Length; tab++)
            {
                bool active = tab == index;
                buttons[tab].style.backgroundColor = active ? Theme.Tint : Color.clear;
                buttons[tab].style.color = active ? Color.black : Muted;
            }
        }
    }
}
