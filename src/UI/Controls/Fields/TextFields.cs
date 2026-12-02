using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.UI.Controls.Fields;

internal static class TextFields
{
    internal static TextField MakeTextField(int width, TextAnchor alignment)
    {
        var field = new TextField();
        field.style.width = width;
        field.style.maxWidth = Length.Percent(100);
        field.style.height = ControlHeight;
        field.style.flexShrink = 0;
        field.style.marginTop = field.style.marginBottom = 0;
        field.style.marginLeft = field.style.marginRight = 0;
        field.labelElement.style.display = DisplayStyle.None;

        if (field.Q(className: TextField.inputUssClassName) is { } input)
        {
            StyleControlFrame(input, WindowBackground);
            input.style.flexDirection = FlexDirection.Column;
            input.style.paddingLeft = input.style.paddingRight = 10;
            input.style.paddingTop = input.style.paddingBottom = 0;

            // UI Toolkit draws the value and caret in a child TextElement.
            if (input.Q<TextElement>() is { } editor)
            {
                editor.style.flexGrow = 1;
                editor.style.alignSelf = Align.Stretch;
                editor.style.marginLeft = editor.style.marginRight = 0;
                editor.style.marginTop = editor.style.marginBottom = 0;
                editor.style.paddingLeft = editor.style.paddingRight = 0;
                editor.style.paddingTop = editor.style.paddingBottom = 0;
                editor.style.fontSize = BodyText;
                editor.style.color = Ink;
                editor.style.unityTextAlign = alignment;
            }

            field.RegisterCallback<FocusInEvent>(_ => SetOutlineColor(input, Accent));
            field.RegisterCallback<FocusOutEvent>(_ => SetOutlineColor(input, Divider));
        }
        return field;
    }
}
