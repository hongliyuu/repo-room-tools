using System;
using System.IO;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.UI.Controls;

internal sealed class SidebarNavigation : VisualElement, IDisposable
{
    private const int MaximumExpandedWidth = 180;
    private const int CompactWidth = 56;
    private const int ListPadding = 6;
    private const int ItemPadding = 8;
    private const int IconSize = 16;
    private const int IconGap = 8;
    private const int ScrollbarWidth = 4;
    private readonly (Button Button, Image Icon, Label Caption, VisualElement Badge, bool Hovered, bool Focused)[] items;
    private readonly bool[] badges;
    private float expandedWidth = MaximumExpandedWidth;
    private int selectedIndex = -1;
    private bool compact;

    // 菜单项由调用方提供，侧栏负责图标、提示和选中样式。
    internal SidebarNavigation((string Caption, string Icon)[] entries, Action<int> select)
    {
        style.width = expandedWidth;
        style.flexShrink = 0;
        style.minHeight = 0;
        style.marginLeft = 10;
        style.marginTop = style.marginBottom = 12;
        style.backgroundColor = Surface;
        Round(this, 10);
        Outline(this);

        var scroll = ListControls.MakeScrollView();
        scroll.verticalScroller.style.width = ScrollbarWidth;
        scroll.verticalScroller.style.marginLeft = 0;
        scroll.contentContainer.style.paddingLeft = scroll.contentContainer.style.paddingRight = ListPadding;
        scroll.contentContainer.style.paddingTop = scroll.contentContainer.style.paddingBottom = ListPadding;
        Add(scroll);

        items = new (Button, Image, Label, VisualElement, bool, bool)[entries.Length];
        badges = new bool[entries.Length];
        for (int index = 0; index < entries.Length; index++)
        {
            int itemIndex = index;
            var (caption, iconName) = entries[index];
            var button = new Button(() => select(itemIndex)) { tooltip = caption };
            button.style.flexDirection = FlexDirection.Row;
            button.style.alignItems = Align.Center;
            button.style.justifyContent = Justify.FlexStart;
            button.style.flexShrink = 0;
            button.style.height = 32;
            button.style.marginBottom = index == entries.Length - 1 ? 0 : 3;
            button.style.marginTop = button.style.marginLeft = button.style.marginRight = 0;
            button.style.paddingLeft = button.style.paddingRight = ItemPadding;
            button.style.paddingTop = button.style.paddingBottom = 0;
            Round(button, 7);
            Outline(button);

            var icon = new Image { image = LoadIcon(iconName), pickingMode = PickingMode.Ignore };
            icon.style.width = icon.style.height = IconSize;
            icon.style.flexShrink = 0;
            button.Add(icon);

            var label = MakeLabel(caption, BodyText, Muted);
            label.style.flexGrow = 1;
            label.style.flexBasis = 0;
            label.style.marginLeft = IconGap;
            label.style.marginRight = 0;
            label.style.paddingLeft = label.style.paddingRight = 0;
            label.style.unityTextAlign = TextAnchor.MiddleLeft;
            Truncate(label);
            button.Add(label);

            // 未读提示在展开时跟在文案右侧，收起时隐藏，不影响图标居中。用方块而非字符，避免字体缺字。
            var badge = new VisualElement { pickingMode = PickingMode.Ignore };
            badge.style.width = badge.style.height = 7;
            badge.style.marginLeft = 5;
            badge.style.flexShrink = 0;
            badge.style.backgroundColor = Accent;
            badge.style.display = DisplayStyle.None;
            Round(badge, 4);
            button.Add(badge);

            scroll.Add(button);
            items[index] = (button, icon, label, badge, false, false);

            button.RegisterCallback<PointerEnterEvent>(_ => SetHover(itemIndex, true));
            button.RegisterCallback<PointerLeaveEvent>(_ => SetHover(itemIndex, false));
            button.RegisterCallback<FocusInEvent>(_ => SetFocus(itemIndex, true));
            button.RegisterCallback<FocusOutEvent>(_ => SetFocus(itemIndex, false));
            Paint(itemIndex);
        }

        RegisterCallback<GeometryChangedEvent>(FitExpandedWidth);
    }

    // 等侧栏展开且字体已继承后测量一次。切换语言会重建侧栏并按新文案测量。
    private void FitExpandedWidth(GeometryChangedEvent evt)
    {
        if (compact || !(evt.newRect.width > 0 && evt.newRect.height > 0))
            return;

        float longestCaption = 0;
        foreach (var (_, _, caption, _, _, _) in items)
        {
            float width = caption.MeasureTextSize(caption.text, 0, MeasureMode.Undefined, 0, MeasureMode.Undefined).x;
            longestCaption = Mathf.Max(longestCaption, width);
        }

        const int outlineWidth = 4; // 侧栏和按钮各有两条竖边。
        int horizontalSpacing = 2 * (ListPadding + ItemPadding) + IconSize + IconGap + ScrollbarWidth + outlineWidth;
        expandedWidth = Mathf.Min(MaximumExpandedWidth, Mathf.Ceil(longestCaption) + horizontalSpacing);
        style.width = expandedWidth;
        UnregisterCallback<GeometryChangedEvent>(FitExpandedWidth);
    }

    internal void Select(int index)
    {
        int previous = selectedIndex;
        selectedIndex = index;
        if (previous >= 0 && previous != index)
            Paint(previous);
        Paint(index);
    }

    internal void SetBadge(int index, bool visible)
    {
        badges[index] = visible;
        items[index].Badge.style.display = visible && !compact ? DisplayStyle.Flex : DisplayStyle.None;
    }

    // 缩窄时保留同一组按钮和键盘焦点，只收起菜单文字。
    internal void SetCompact(bool value)
    {
        if (compact == value)
            return;
        compact = value;
        style.width = compact ? CompactWidth : expandedWidth;

        for (int index = 0; index < items.Length; index++)
        {
            var (button, _, caption, badge, _, _) = items[index];
            caption.style.display = compact ? DisplayStyle.None : DisplayStyle.Flex;
            badge.style.display = compact || !badges[index] ? DisplayStyle.None : DisplayStyle.Flex;
            button.style.justifyContent = compact ? Justify.Center : Justify.FlexStart;
            button.style.paddingLeft = button.style.paddingRight = compact ? 0 : ItemPadding;
            Paint(index);
        }
    }

    private void SetHover(int index, bool hovered)
    {
        items[index].Hovered = hovered;
        Paint(index);
    }

    private void SetFocus(int index, bool focused)
    {
        items[index].Focused = focused;
        Paint(index);
    }

    // 描边跟随当前页，键盘焦点用更深的主题色单独标记。
    private void Paint(int index)
    {
        var (button, icon, caption, _, hovered, focused) = items[index];
        bool active = index == selectedIndex;
        button.style.backgroundColor = active ? AccentBackground : hovered ? SidebarBackground : Surface;
        var border = compact ? Color.clear : Divider;
        if (active)
            border = SelectionOutline;
        if (focused)
            border = Accent;
        SetOutlineColor(button, border);
        icon.tintColor = active ? Accent : Muted;
        caption.style.color = active ? Accent : Muted;
    }

    private static Texture2D? LoadIcon(string name)
    {
        using var stream = typeof(SidebarNavigation).Assembly.GetManifestResourceStream($"RoomTools.MenuIcons.{name}.png");
        if (stream == null)
            return null;

        using var data = new MemoryStream();
        stream.CopyTo(data);
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false)
        {
            name = $"RoomTools.Navigation.{name}",
            wrapMode = TextureWrapMode.Clamp
        };
        if (texture.LoadImage(data.ToArray(), markNonReadable: true))
            return texture;

        UnityEngine.Object.Destroy(texture);
        return null;
    }

    // 切换语言或主题会重建窗口，旧侧栏释放自己的纹理。
    public void Dispose()
    {
        foreach (var (_, icon, _, _, _, _) in items)
            UnityEngine.Object.Destroy(icon.image);
    }
}
