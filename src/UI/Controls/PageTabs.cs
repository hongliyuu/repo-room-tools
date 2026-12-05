using System;
using UnityEngine.UIElements;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.UI.Controls;

internal sealed class PageTabs : VisualElement
{
    private readonly VisualElement[] pages;
    private readonly VisualElement body;
    private readonly TabStrip tabs;

    internal PageTabs(string title, params (string Caption, VisualElement Content)[] pages)
    {
        style.flexGrow = 1;
        style.minHeight = 0;
        Add(MakePageTitle(title));

        this.pages = Array.ConvertAll(pages, page => page.Content);
        tabs = new TabStrip(0, Select, Array.ConvertAll(pages, page => page.Caption));
        tabs.style.marginBottom = 14;
        Add(tabs);

        body = new VisualElement();
        body.style.flexGrow = 1;
        body.style.flexBasis = 0;
        body.style.minWidth = 0;
        body.style.minHeight = 0;
        Add(body);
        Select(0);
    }

    internal int Selected { get; private set; }

    internal void Select(int index)
    {
        var content = pages[index];
        if (content.parent == body)
            return;

        Selected = index;
        tabs.Select(index);
        body.Clear();
        body.Add(content);
    }
}
