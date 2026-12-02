using System;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.UI.Controls;

internal static class Buttons
{
    private const string SelectedClass = "roomtools-selected";

    internal enum ButtonTone { Standard, Primary, Caution, Destructive }

    internal static Button MakeButton(string caption, Action? action, ButtonTone tone = ButtonTone.Standard)
    {
        var (background, foreground) = tone switch
        {
            ButtonTone.Primary => (Accent, Surface),
            ButtonTone.Caution => (WarningBackground, Warning),
            ButtonTone.Destructive => (DangerBackground, Danger),
            _ => (Surface, Ink)
        };
        return MakeButton(caption, action, background, foreground);
    }

    internal static Button MakeButton(string caption, Action? action, Color background, Color foreground)
    {
        var button = new Button(action) { text = caption, enableRichText = false };
        StyleControlFrame(button, background);
        button.style.color = foreground;
        button.style.fontSize = BodyText;
        button.style.minWidth = 60;
        button.style.paddingLeft = 12;
        button.style.paddingRight = 12;
        button.style.whiteSpace = WhiteSpace.NoWrap;
        button.style.unityTextAlign = TextAnchor.MiddleCenter;
        bool hovered = false;
        button.RegisterCallback<PointerEnterEvent>(_ => UpdateHover(true));
        button.RegisterCallback<PointerLeaveEvent>(_ => UpdateHover(false));
        button.generateVisualContent += context =>
        {
            if (button.enabledInHierarchy && (hovered || button.ClassListContains(SelectedClass)))
                DrawShadow(context.painter2D, button.layout.size);
        };
        return button;

        void UpdateHover(bool value)
        {
            hovered = value;
            button.MarkDirtyRepaint();
        }
    }

    internal static void SetButtonSelected(Button button, bool selected, Color? idle = null, Color? active = null)
    {
        button.EnableInClassList(SelectedClass, selected);
        button.style.backgroundColor = selected ? active ?? Surface : idle ?? Color.clear;
        button.MarkDirtyRepaint();
    }

    private static void DrawShadow(Painter2D painter, Vector2 size)
    {
        if (size.x < 14 || size.y < 14)
            return;

        for (int spread = 3; spread >= 1; spread--)
        {
            painter.fillColor = new Color(0.06f, 0.09f, 0.16f, 0.025f);
            painter.BeginPath();
            RoundedPath(-spread, 0, size.x + spread, size.y + spread + 1, 6 + spread);
            RoundedPath(0, 0, size.x, size.y, 6);
            painter.Fill(FillRule.OddEven);
        }

        void RoundedPath(float left, float top, float right, float bottom, float radius)
        {
            painter.MoveTo(new Vector2(left + radius, top));
            painter.ArcTo(new Vector2(right, top), new Vector2(right, bottom), radius);
            painter.ArcTo(new Vector2(right, bottom), new Vector2(left, bottom), radius);
            painter.ArcTo(new Vector2(left, bottom), new Vector2(left, top), radius);
            painter.ArcTo(new Vector2(left, top), new Vector2(right, top), radius);
            painter.ClosePath();
        }
    }

    // 普通、悬停和按下状态各有独立底色。
    internal static Button MakeFlatButton(string caption, Action? action, Color fill, Color ink, Color edge,
        Color? hover = null, Color? pressed = null)
    {
        var button = new Button(action) { text = caption, enableRichText = false };
        StyleFlatButton(button, fill, ink, edge);
        var hoverFill = hover ?? Shade(fill, 0.08f);
        var pressedFill = pressed ?? Shade(fill, 0.16f);
        button.RegisterCallback<PointerEnterEvent>(_ => button.style.backgroundColor = hoverFill);
        button.RegisterCallback<PointerLeaveEvent>(_ => button.style.backgroundColor = fill);
        button.RegisterCallback<PointerDownEvent>(change =>
        {
            if (change.button == 0)
                button.style.backgroundColor = pressedFill;
        }, TrickleDown.TrickleDown);
        button.RegisterCallback<PointerUpEvent>(change => button.style.backgroundColor =
            button.worldBound.Contains(change.position) ? hoverFill : fill, TrickleDown.TrickleDown);
        return button;
    }

    internal static void StyleFlatButton(TextElement element, Color fill, Color ink, Color edge)
    {
        element.style.height = 30;
        element.style.minWidth = 60;
        element.style.marginTop = element.style.marginBottom = 1;
        element.style.marginLeft = 0;
        element.style.marginRight = 5;
        element.style.paddingLeft = element.style.paddingRight = 6;
        element.style.paddingTop = element.style.paddingBottom = 0;
        element.style.backgroundColor = fill;
        element.style.color = ink;
        element.style.fontSize = 12;
        element.style.unityTextAlign = TextAnchor.MiddleCenter;
        element.style.unityFontStyleAndWeight = FontStyle.Normal;
        Outline(element);
        element.style.borderTopColor = element.style.borderBottomColor =
            element.style.borderLeftColor = element.style.borderRightColor = edge;
        Round(element, 8);
    }

    internal static Color Shade(Color color, float amount) => Color.Lerp(color, Ink, amount);
}
