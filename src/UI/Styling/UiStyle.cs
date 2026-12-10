using UnityEngine;
using UnityEngine.UIElements;

namespace RoomTools.UI.Styling;

internal static class UiStyle
{
    internal const int SmallText = 11;
    internal const int BodyText = 12;
    internal const int SectionTitle = 15;
    internal const int PageTitle = 20;
    internal const int ControlHeight = 32;
    internal const int NarrowWorkspaceWidth = 700;
    private const int ControlRadius = 8;
    internal static UiTheme Theme { get; set; } = UiTheme.Default;
    internal static readonly Color Ink = new Color32(15, 23, 42, 255);
    internal static readonly Color Muted = new Color32(71, 85, 105, 255);
    internal static readonly Color Surface = new Color32(255, 255, 255, 255);
    internal static readonly Color WindowBackground = new Color32(248, 250, 252, 255);
    internal static readonly Color SidebarBackground = new Color32(241, 245, 249, 255);
    internal static Color Accent => Theme.Accent;
    internal static Color AccentBackground => Theme.Selection;
    internal static readonly Color Divider = new Color32(226, 232, 240, 255);
    internal static Color SelectionOutline => Color.Lerp(Divider, Accent, 0.45f);
    internal static readonly Color PositiveBackground = new Color32(224, 244, 235, 255);
    internal static readonly Color Positive = new Color32(17, 105, 81, 255);
    internal static readonly Color Danger = new Color32(155, 42, 52, 255);
    internal static readonly Color DangerBackground = new Color32(255, 239, 240, 255);
    internal static readonly Color Warning = new Color32(139, 66, 14, 255);
    internal static readonly Color WarningBackground = new Color32(255, 241, 220, 255);
    // 加载阶段色：等待灰、角色蓝、房间紫、敌人橙、就绪绿。
    internal static readonly Color StageBlue = new Color32(30, 64, 175, 255);
    internal static readonly Color StageBlueBackground = new Color32(235, 242, 254, 255);
    internal static readonly Color StagePurple = new Color32(109, 40, 217, 255);
    internal static readonly Color StagePurpleBackground = new Color32(243, 232, 255, 255);

    internal static readonly Color DisabledInk = new Color32(100, 116, 139, 255);
    internal static readonly Color RedFill = new Color32(220, 38, 38, 255);
    internal static readonly Color RedHover = new Color32(185, 28, 28, 255);
    internal static readonly Color RedPressed = new Color32(153, 27, 27, 255);
    internal static Color AccentHover => Color.Lerp(Theme.Tint, Theme.Accent, 0.16f);
    internal static Color AccentPressed => Color.Lerp(Theme.Tint, Theme.Accent, 0.27f);

    internal static Label MakeLabel(string value, int size, Color color)
    {
        var label = new Label(value) { enableRichText = false, pickingMode = PickingMode.Ignore };
        label.style.fontSize = size;
        label.style.color = color;
        return label;
    }

    internal static Label MakeStatusBadge()
    {
        var label = MakeLabel(string.Empty, SmallText, Muted);
        Truncate(label);
        label.style.alignSelf = Align.FlexStart;
        label.style.maxWidth = Length.Percent(100);
        label.style.paddingLeft = label.style.paddingRight = 5;
        label.style.paddingTop = label.style.paddingBottom = 2;
        Round(label, 4);
        return label;
    }

    internal static Label MakeHeading(string caption, int size = SectionTitle)
    {
        var heading = MakeLabel(caption, size, Ink);
        heading.style.marginBottom = 8;
        heading.style.unityFontStyleAndWeight = FontStyle.Bold;
        heading.style.whiteSpace = WhiteSpace.Normal;
        return heading;
    }

    internal static Label MakePageTitle(string caption)
    {
        var title = MakeHeading(caption, PageTitle);
        title.style.flexShrink = 0;
        title.style.marginBottom = 12;
        return title;
    }

    internal static VisualElement MakeActionRow()
    {
        var row = new VisualElement();
        row.style.flexDirection = FlexDirection.Row;
        row.style.flexWrap = Wrap.Wrap;
        row.style.alignItems = Align.Center;
        return row;
    }

    internal static VisualElement MakeControlRow(VisualElement parent, string caption, bool first = false)
    {
        var row = MakeActionRow();
        row.style.justifyContent = Justify.SpaceBetween;
        row.style.minHeight = 44;
        row.style.flexShrink = 0;
        row.style.paddingTop = row.style.paddingBottom = 5;
        row.style.borderTopWidth = first ? 0 : 1;
        row.style.borderTopColor = Divider;
        var label = MakeLabel(caption, BodyText, Ink);
        Truncate(label);
        label.style.flexShrink = 0;
        label.style.maxWidth = Length.Percent(100);
        label.style.paddingRight = 12;
        label.tooltip = caption;
        row.Add(label);
        parent.Add(row);
        return row;
    }

    internal static void Truncate(TextElement element)
    {
        element.style.minWidth = 0;
        element.style.overflow = Overflow.Hidden;
        element.style.whiteSpace = WhiteSpace.NoWrap;
        element.style.textOverflow = TextOverflow.Ellipsis;
    }

    internal static void SetControlEnabled(VisualElement control, bool enabled)
    {
        control.SetEnabled(enabled);
        control.style.opacity = enabled ? 1 : 0.5f;
    }

    internal static void Outline(VisualElement element)
    {
        var style = element.style;
        style.borderTopWidth = style.borderRightWidth = style.borderBottomWidth = style.borderLeftWidth = 1;
        SetOutlineColor(element, Divider);
    }

    internal static void SetOutlineColor(VisualElement element, Color color)
    {
        var style = element.style;
        style.borderTopColor = style.borderRightColor = style.borderBottomColor = style.borderLeftColor = color;
    }

    internal static void StyleControlFrame(VisualElement control, Color background)
    {
        control.style.height = ControlHeight;
        control.style.backgroundColor = background;
        Round(control, ControlRadius);
        Outline(control);
    }

    internal static VisualElement MakeCard()
    {
        var card = new VisualElement();
        StyleCard(card);
        return card;
    }

    internal static void StyleCard(VisualElement card)
    {
        card.style.backgroundColor = Surface;
        card.style.paddingLeft = card.style.paddingRight = 12;
        card.style.paddingTop = card.style.paddingBottom = 10;
        card.style.marginBottom = 8;
        Round(card, 8);
        Outline(card);
    }

    internal static void Round(VisualElement element, int radius)
    {
        element.style.borderTopLeftRadius = radius;
        element.style.borderTopRightRadius = radius;
        element.style.borderBottomLeftRadius = radius;
        element.style.borderBottomRightRadius = radius;
    }
}
