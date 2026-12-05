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

