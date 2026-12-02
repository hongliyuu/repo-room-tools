using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Buttons;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.UI.Controls;

internal sealed class PageTabs : VisualElement
{
    private readonly (Button Button, VisualElement Content)[] tabs;
    private readonly VisualElement body;

    internal PageTabs(string title, params (string Caption, VisualElement Content)[] pages)
    {
        style.flexGrow = 1;
        style.minHeight = 0;
        Add(MakePageTitle(title));

        var bar = MakeActionRow();
        bar.style.alignItems = Align.Stretch;
        bar.style.flexShrink = 0;
        bar.style.marginBottom = 14;
        Add(bar);

        tabs = new (Button, VisualElement)[pages.Length];
        for (int index = 0; index < pages.Length; index++)
        {
            int tabIndex = index;
            var button = MakeButton(pages[index].Caption, () => Select(tabIndex), WindowBackground, Muted);
            button.style.marginRight = 6;
            button.style.marginBottom = 4;
            bar.Add(button);
            tabs[index] = (button, pages[index].Content);
        }

        body = new VisualElement();
        body.style.flexGrow = 1;
        body.style.minHeight = 0;
        Add(body);
        Select(0);
    }

    internal int Selected { get; private set; }

    internal void Select(int index)
    {
        var content = tabs[index].Content;
        if (content.parent == body)
            return;

        Selected = index;
        body.Clear();
        body.Add(content);
        for (int tab = 0; tab < tabs.Length; tab++)
            StyleTab(tab);
    }

    private void StyleTab(int index)
    {
        var button = tabs[index].Button;
        bool active = index == Selected;
        button.style.color = active ? Accent : Muted;
        SetButtonSelected(button, active, WindowBackground);
    }
}
