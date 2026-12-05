using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.UI.Controls;

// 固定显示同一组批量操作，不提供折叠状态，适合辅助界面的连续操作。
internal sealed class ActionToolbar : VisualElement
{
    internal ActionToolbar()
    {
        style.flexDirection = FlexDirection.Row;
        style.flexWrap = Wrap.Wrap;
        style.alignItems = Align.Center;
        style.flexShrink = 0;
        style.marginBottom = 6;
    }

    internal void AddControl(VisualElement control) => Add(control);
}

