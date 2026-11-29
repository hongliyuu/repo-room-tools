using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace RoomTools.UI;

internal static class UiStyle
{
    internal static readonly Color Ink = new Color32(24, 34, 48, 255);
    internal static readonly Color Muted = new Color32(87, 102, 123, 255);
    internal static readonly Color Surface = new Color32(255, 255, 255, 255);
    internal static readonly Color WindowBackground = new Color32(249, 250, 252, 255);
    internal static readonly Color Accent = new Color32(36, 74, 163, 255);
    internal static readonly Color AccentBackground = new Color32(234, 241, 255, 255);
    internal static readonly Color Divider = new Color32(222, 228, 237, 255);

    internal static Label MakeLabel(string value, int size, Color color)
    {
        var label = new Label(value) { enableRichText = false, pickingMode = PickingMode.Ignore };
        label.style.fontSize = size;
        label.style.color = color;
        return label;
    }

    internal static Button MakeButton(string caption, Action? action, Color background, Color foreground)
    {
        var button = new Button(action) { text = caption };
        button.style.backgroundColor = background;
        button.style.color = foreground;
        button.style.fontSize = 14;
        button.style.height = 32;
        button.style.minWidth = 60;
        button.style.paddingLeft = 12;
        button.style.paddingRight = 12;
        button.style.unityTextAlign = TextAnchor.MiddleCenter;
        Round(button, 6);
        return button;
    }

    internal static void Outline(VisualElement element)
    {
        var style = element.style;
        style.borderTopWidth = style.borderRightWidth = style.borderBottomWidth = style.borderLeftWidth = 1;
        style.borderTopColor = style.borderRightColor = style.borderBottomColor = style.borderLeftColor = Divider;
    }

    internal static void Round(VisualElement element, int radius)
    {
        element.style.borderTopLeftRadius = radius;
        element.style.borderTopRightRadius = radius;
        element.style.borderBottomLeftRadius = radius;
        element.style.borderBottomRightRadius = radius;
    }
}
