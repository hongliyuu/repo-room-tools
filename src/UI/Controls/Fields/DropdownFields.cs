using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.UI.Controls.Fields;

internal static class DropdownFields
{
    // 下拉菜单由 UI Toolkit 创建，打开后应用项目的字体和配色。
    internal static DropdownField MakeDropdown(List<string> choices, int index, int width)
    {
        var field = new DropdownField(null, choices, index);
        field.style.width = width;
        field.style.maxWidth = Length.Percent(100);
        field.style.height = ControlHeight;
        field.style.flexShrink = 0;
        field.style.fontSize = BodyText;
        field.labelElement.style.display = DisplayStyle.None;
        var input = field.Q(className: DropdownField.inputUssClassName);
        if (input != null)
        {
            StyleControlFrame(input, WindowBackground);
            input.style.flexDirection = FlexDirection.Row;
            input.style.alignItems = Align.Center;
            input.style.paddingLeft = input.style.paddingRight = 10;
            if (input.Q<TextElement>() is { } caption)
            {
                Truncate(caption);
                caption.style.flexGrow = 1;
                caption.style.unityTextAlign = TextAnchor.MiddleLeft;
            }
            var arrow = input.Q(className: BasePopupField<string, string>.arrowUssClassName);
            if (arrow != null)
            {
                arrow.Add(MakeLabel("▾", BodyText, Muted));
                arrow.style.flexShrink = 0;
            }
        }

        field.RegisterCallback<PointerUpEvent>(_ => StyleAfterOpen(), TrickleDown.TrickleDown);
        field.RegisterCallback<PointerDownEvent>(_ => StyleAfterOpen(), TrickleDown.TrickleDown);
        field.RegisterCallback<NavigationSubmitEvent>(_ => StyleAfterOpen(), TrickleDown.TrickleDown);
        return field;

        void StyleAfterOpen() => field.schedule.Execute(() => field.schedule.Execute(StyleMenu));

        void StyleMenu()
        {
            var popup = field.panel?.visualTree.Q<ScrollView>(className: GenericDropdownMenu.containerInnerUssClassName);
            if (popup == null)
                return;
            if (popup.ClassListContains("roomtools-styled-menu"))
                return;
            popup.AddToClassList("roomtools-styled-menu");
            StyleScrollView(popup);
            popup.style.backgroundColor = Surface;
            popup.parent.style.position = Position.Absolute;
            var menu = popup.parent.parent;
            menu.style.position = Position.Absolute;
            Outline(popup);
            Round(popup, 6);
            popup.Query(className: GenericDropdownMenu.itemUssClassName).ForEach(item =>
            {
                item.style.minHeight = 30;
                item.style.paddingLeft = item.style.paddingRight = 8;
                item.style.justifyContent = Justify.Center;
                if (item.Q<Label>() is { } label)
                {
                    Truncate(label);
                    label.style.color = Ink;
                    label.style.fontSize = BodyText;
                    label.tooltip = label.text;
                    label.style.unityFontDefinition = field.resolvedStyle.unityFontDefinition;
                    label.enableRichText = false;
                }
                item.RegisterCallback<PointerEnterEvent>(_ => item.style.backgroundColor = AccentBackground);
                item.RegisterCallback<PointerLeaveEvent>(_ => item.style.backgroundColor = Surface);
            });
        }
    }
}
