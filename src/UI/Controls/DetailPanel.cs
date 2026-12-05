using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.UI.Controls;

// 选中对象的详情卡片，和列表工作区保持统一边界与内边距。
internal sealed class DetailPanel : SectionCard
{
    internal DetailPanel(string? caption = null, string? hint = null) : base(caption, hint)
    {
        style.flexGrow = 1;
        style.minWidth = 0;
        style.minHeight = 0;
        FillBody();
    }
}

