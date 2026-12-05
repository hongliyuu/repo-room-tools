using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.UI.Controls;

// 卡片统一维护标题区、说明区和内容区，页面只填充内容与操作。
internal class SectionCard : VisualElement
{
    internal VisualElement Body { get; }
    internal VisualElement Actions { get; }

    internal SectionCard(string? caption = null, string? hint = null)
    {
        StyleCard(this);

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
        Body.style.flexGrow = 0;
        Body.style.flexBasis = new StyleLength(StyleKeyword.Auto);
        Body.style.minWidth = 0;
        Body.style.minHeight = 0;
        Add(Body);
    }

    internal void AddContent(VisualElement content) => Body.Add(content);

    // 列表或工作区卡片显式填满父容器；普通设置卡片按内容自然撑高。
    internal void FillBody()
    {
        Body.style.flexGrow = 1;
        Body.style.flexBasis = 0;
    }
}

