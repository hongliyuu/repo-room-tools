using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.UI.Controls;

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
