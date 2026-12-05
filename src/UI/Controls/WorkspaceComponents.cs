using System;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.UI.Controls;

// 页面标题统一承载标题、说明和右侧操作，避免各页面重复拼接标题行。
internal sealed class WorkspaceHeader : VisualElement
{
    private readonly Label title;
    private readonly Label description;
    internal VisualElement Actions { get; }

    internal WorkspaceHeader(string caption, string? hint = null)
    {
        style.flexShrink = 0;
        style.marginBottom = 12;

        var row = MakeActionRow();
        row.style.justifyContent = Justify.SpaceBetween;
        row.style.flexWrap = Wrap.Wrap;
        Add(row);

        title = MakeHeading(caption, PageTitle);
        title.style.marginBottom = 0;
        title.style.flexShrink = 1;
        row.Add(title);

        Actions = MakeActionRow();
        Actions.style.justifyContent = Justify.FlexEnd;
        Actions.style.flexShrink = 1;
        row.Add(Actions);

        description = MakeLabel(hint ?? string.Empty, SmallText, Muted);
        description.style.whiteSpace = WhiteSpace.Normal;
        description.style.marginTop = 4;
        description.style.display = string.IsNullOrWhiteSpace(hint) ? DisplayStyle.None : DisplayStyle.Flex;
        Add(description);
    }

    internal void SetCaption(string caption) => title.text = caption;

    internal void SetDescription(string? hint)
    {
        description.text = hint ?? string.Empty;
        description.style.display = string.IsNullOrWhiteSpace(hint) ? DisplayStyle.None : DisplayStyle.Flex;
    }
}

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

// 卡片统一维护标题区、说明区和内容区，页面只填充内容与操作。
internal class SectionCard : VisualElement
{
    internal VisualElement Body { get; }
    internal VisualElement Actions { get; }

    internal SectionCard(string? caption = null, string? hint = null)
    {
        style.backgroundColor = Surface;
        style.paddingLeft = style.paddingRight = 12;
        style.paddingTop = style.paddingBottom = 10;
        style.marginBottom = 8;
        Round(this, 8);
        Outline(this);

        if (!string.IsNullOrWhiteSpace(caption) || !string.IsNullOrWhiteSpace(hint))
        {
            var header = MakeActionRow();
            header.style.justifyContent = Justify.SpaceBetween;
            header.style.marginBottom = 6;
            Add(header);

            if (!string.IsNullOrWhiteSpace(caption))
            {
                var title = MakeHeading(caption!, SectionTitle);
                title.style.marginBottom = 0;
                header.Add(title);
            }

            Actions = MakeActionRow();
            Actions.style.justifyContent = Justify.FlexEnd;
            header.Add(Actions);

            if (!string.IsNullOrWhiteSpace(hint))
            {
                var description = MakeLabel(hint!, SmallText, Muted);
                description.style.whiteSpace = WhiteSpace.Normal;
                description.style.marginBottom = 6;
                Add(description);
            }
        }
        else
        {
            Actions = MakeActionRow();
            Actions.style.display = DisplayStyle.None;
        }

        Body = new VisualElement();
        Body.style.minHeight = 0;
        Add(Body);
    }

    internal void AddContent(VisualElement content) => Body.Add(content);
}

// 列表与详情共用响应式两栏，窄窗口时按上下顺序排列。
internal sealed class SplitWorkspace : VisualElement
{
    internal VisualElement ListPane { get; }
    internal VisualElement DetailPane { get; }

    internal SplitWorkspace()
    {
        style.flexGrow = 1;
        style.minHeight = 0;
        style.minWidth = 0;
        style.flexDirection = FlexDirection.Row;

        ListPane = MakePane(0.42f);
        DetailPane = MakePane(0.58f);
        DetailPane.style.marginLeft = 8;
        Add(ListPane);
        Add(DetailPane);
        RegisterCallback<GeometryChangedEvent>(Arrange);
    }

    private void Arrange(GeometryChangedEvent evt)
    {
        bool stacked = evt.newRect.width > 0 && evt.newRect.width < 700;
        style.flexDirection = stacked ? FlexDirection.Column : FlexDirection.Row;
        ListPane.style.flexBasis = stacked ? new StyleLength(StyleKeyword.Auto) : new StyleLength(0f);
        ListPane.style.minHeight = stacked ? 180 : 0;
        DetailPane.style.marginLeft = stacked ? 0 : 8;
        DetailPane.style.marginTop = stacked ? 8 : 0;
    }

    private static VisualElement MakePane(float grow)
    {
        var pane = new VisualElement();
        pane.style.flexGrow = grow;
        pane.style.flexBasis = 0;
        pane.style.minWidth = 0;
        pane.style.minHeight = 0;
        return pane;
    }
}

// 选中对象的详情卡片，和列表工作区保持统一边界与内边距。
internal sealed class DetailPanel : SectionCard
{
    internal DetailPanel(string? caption = null, string? hint = null) : base(caption, hint)
    {
        style.flexGrow = 1;
        style.minWidth = 0;
        style.minHeight = 0;
    }
}

// 权限和同步原因统一使用辅助文字，避免页面各自定义禁用说明样式。
internal sealed class PermissionHint : Label
{
    internal PermissionHint(string message, Color? color = null)
        : base(message)
    {
        enableRichText = false;
        style.fontSize = SmallText;
        style.color = color ?? Muted;
        style.whiteSpace = WhiteSpace.Normal;
        style.marginTop = 4;
        style.marginBottom = 4;
    }

    internal void SetMessage(string? message)
    {
        text = message ?? string.Empty;
        style.display = string.IsNullOrWhiteSpace(message) ? DisplayStyle.None : DisplayStyle.Flex;
    }
}

// 状态栏固定展示身份、房间、场景和同步状态，不参与业务权限判断。
internal sealed class StatusBar : VisualElement
{
    private readonly Label identity;
    private readonly Label room;
    private readonly Label scene;
    private readonly Label sync;

    internal StatusBar()
    {
        style.flexDirection = FlexDirection.Row;
        style.flexWrap = Wrap.Wrap;
        style.alignItems = Align.Center;
        style.flexShrink = 0;
        style.paddingLeft = style.paddingRight = 10;
        style.paddingTop = style.paddingBottom = 5;
        style.backgroundColor = Surface;
        style.borderTopWidth = style.borderBottomWidth = 1;
        style.borderTopColor = style.borderBottomColor = Divider;

        identity = AddValue();
        room = AddValue();
        scene = AddValue();
        sync = AddValue();
    }

    internal void SetValues(string? identityText, string? roomText, string? sceneText, string? syncText)
    {
        identity.text = identityText ?? string.Empty;
        room.text = roomText ?? string.Empty;
        scene.text = sceneText ?? string.Empty;
        sync.text = syncText ?? string.Empty;
    }

    private Label AddValue()
    {
        var value = MakeLabel(string.Empty, SmallText, Muted);
        value.style.marginRight = 14;
        value.style.maxWidth = Length.Percent(100);
        Truncate(value);
        Add(value);
        return value;
    }
}

// 标准化能力范围徽标，页面只传入文案和状态色。
internal sealed class CapabilityBadge : Label
{
    internal CapabilityBadge(string caption, Color background, Color foreground)
        : base(caption)
    {
        enableRichText = false;
        style.fontSize = SmallText;
        style.color = foreground;
        style.backgroundColor = background;
        style.paddingLeft = style.paddingRight = 6;
        style.paddingTop = style.paddingBottom = 2;
        style.marginLeft = 4;
        style.marginRight = 4;
        Round(this, 4);
    }

    internal void SetState(string caption, Color background, Color foreground)
    {
        text = caption;
        style.backgroundColor = background;
        style.color = foreground;
    }
}
