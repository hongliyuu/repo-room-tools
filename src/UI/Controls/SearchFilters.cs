using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Fields.DropdownFields;
using static RoomTools.UI.Controls.Fields.TextFields;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.UI.Controls;

internal static class SearchFilters
{
    internal static TextField AddSearch(VisualElement toolbar, string hint)
    {
        var search = MakeTextField(252, TextAnchor.MiddleLeft);
        search.textEdition.placeholder = search.tooltip = hint;
        search.style.flexShrink = 1;
        toolbar.Add(search);
        return search;
    }

    // 物品列表和生成页共用搜索与分类筛选布局。
    internal static (TextField Search, DropdownField Category) AddSearchAndCategory(
        VisualElement toolbar, string searchHint, string categoryHint, List<string> choices, int index)
    {
        var filters = MakeActionRow();
        filters.style.flexWrap = Wrap.NoWrap;
        filters.style.flexShrink = 0;
        filters.style.width = 408;
        filters.style.maxWidth = Length.Percent(100);
        filters.style.marginBottom = 4;
        toolbar.Add(filters);

        var search = AddSearch(filters, searchHint);
        search.style.marginRight = 8;

        var category = MakeDropdown(choices, index, 148);
        category.tooltip = categoryHint;
        category.style.flexShrink = 1;
        filters.Add(category);
        return (search, category);
    }
}
