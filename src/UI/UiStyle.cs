using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace RoomTools.UI;

internal static class UiStyle
{
    private const string SelectedClass = "roomtools-selected";
    internal const int SmallText = 11;
    internal const int BodyText = 12;
    internal const int SectionTitle = 15;
    internal const int PageTitle = 20;
    private const int ControlHeight = 32;
    private const int ControlRadius = 6;
    internal const int CheckboxHeight = 26;
    internal static readonly Color Ink = new Color32(23, 35, 32, 255);
    internal static readonly Color Muted = new Color32(81, 101, 95, 255);
    internal static readonly Color Surface = new Color32(255, 255, 255, 255);
    internal static readonly Color WindowBackground = new Color32(245, 248, 246, 255);
    internal static readonly Color SidebarBackground = new Color32(237, 243, 239, 255);
    internal static readonly Color Accent = new Color32(0, 107, 87, 255);
    internal static readonly Color AccentBackground = new Color32(224, 244, 235, 255);
    internal static readonly Color Divider = new Color32(219, 229, 224, 255);
    internal static readonly Color Positive = new Color32(17, 105, 81, 255);
    internal static readonly Color Danger = new Color32(155, 42, 52, 255);
    internal static readonly Color DangerBackground = new Color32(255, 239, 240, 255);
    internal static readonly Color Warning = new Color32(139, 66, 14, 255);
    private static readonly Color WarningBackground = new Color32(255, 241, 220, 255);

    internal enum ButtonTone { Standard, Primary, Caution, Destructive }

    internal static Label MakeLabel(string value, int size, Color color)
    {
        var label = new Label(value) { enableRichText = false, pickingMode = PickingMode.Ignore };
        label.style.fontSize = size;
        label.style.color = color;
        return label;
    }

    internal static Label MakeHeading(string caption, int size = SectionTitle)
    {
        var heading = MakeLabel(caption, size, Ink);
        heading.style.marginBottom = 8;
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

        var search = MakeTextField(252, TextAnchor.MiddleLeft);
        search.textEdition.placeholder = search.tooltip = searchHint;
        search.style.flexShrink = 1;
        search.style.marginRight = 8;
        filters.Add(search);

        var category = MakeDropdown(choices, index, 148);
        category.tooltip = categoryHint;
        category.style.flexShrink = 1;
        filters.Add(category);
        return (search, category);
    }

    internal static DropdownField MakeDropdown(List<string> choices, int index, int width)
    {
        var field = new DropdownField(null, choices, index);
        field.style.width = width;
        field.style.maxWidth = Length.Percent(100);
        field.style.height = ControlHeight;
        field.style.flexShrink = 0;
        field.style.fontSize = BodyText;
        field.labelElement.style.display = DisplayStyle.None;
        var input = field.Q(className: DropdownField.inputUssClassName);
        if (input != null)
        {
            StyleControlFrame(input, Surface);
            input.style.flexDirection = FlexDirection.Row;
            input.style.alignItems = Align.Center;
            input.style.paddingLeft = input.style.paddingRight = 10;
            if (input.Q<TextElement>() is { } caption)
            {
                Truncate(caption);
                caption.style.flexGrow = 1;
                caption.style.unityTextAlign = TextAnchor.MiddleLeft;
            }
            var arrow = input.Q(className: BasePopupField<string, string>.arrowUssClassName);
            if (arrow != null)
            {
                arrow.Add(MakeLabel("▾", BodyText, Muted));
                arrow.style.flexShrink = 0;
            }
        }

        field.RegisterCallback<PointerUpEvent>(_ => StyleAfterOpen(), TrickleDown.TrickleDown);
        field.RegisterCallback<PointerDownEvent>(_ => StyleAfterOpen(), TrickleDown.TrickleDown);
        field.RegisterCallback<NavigationSubmitEvent>(_ => StyleAfterOpen(), TrickleDown.TrickleDown);
        return field;

        void StyleAfterOpen() => field.schedule.Execute(() => field.schedule.Execute(StyleMenu));

        void StyleMenu()
        {
            var popup = field.panel?.visualTree.Q<ScrollView>(className: GenericDropdownMenu.containerInnerUssClassName);
            if (popup == null)
                return;
            if (popup.ClassListContains("roomtools-styled-menu"))
                return;
            popup.AddToClassList("roomtools-styled-menu");
            StyleScrollView(popup);
            popup.style.backgroundColor = Surface;
            popup.parent.style.position = Position.Absolute;
            var menu = popup.parent.parent;
            menu.style.position = Position.Absolute;
            Outline(popup);
            Round(popup, 6);
            popup.Query(className: GenericDropdownMenu.itemUssClassName).ForEach(item =>
            {
                item.style.minHeight = 30;
                item.style.paddingLeft = item.style.paddingRight = 8;
                item.style.justifyContent = Justify.Center;
                if (item.Q<Label>() is { } label)
                {
                    Truncate(label);
                    label.style.color = Ink;
                    label.style.fontSize = BodyText;
                    label.tooltip = label.text;
                    label.style.unityFontDefinition = field.resolvedStyle.unityFontDefinition;
                    label.enableRichText = false;
                }
                item.RegisterCallback<PointerEnterEvent>(_ => item.style.backgroundColor = AccentBackground);
                item.RegisterCallback<PointerLeaveEvent>(_ => item.style.backgroundColor = Surface);
            });
        }
    }

    internal static TextField MakeTextField(int width, TextAnchor alignment)
    {
        var field = new TextField();
        field.style.width = width;
        field.style.maxWidth = Length.Percent(100);
        field.style.height = ControlHeight;
        field.style.flexShrink = 0;
        field.style.marginTop = field.style.marginBottom = 0;
        field.style.marginLeft = field.style.marginRight = 0;
        field.labelElement.style.display = DisplayStyle.None;

        if (field.Q(className: TextField.inputUssClassName) is { } input)
        {
            StyleControlFrame(input, Surface);
            input.style.flexDirection = FlexDirection.Column;
            input.style.paddingLeft = input.style.paddingRight = 10;
            input.style.paddingTop = input.style.paddingBottom = 0;

            // UI Toolkit draws the value and caret in a child TextElement.
            if (input.Q<TextElement>() is { } editor)
            {
                editor.style.flexGrow = 1;
                editor.style.alignSelf = Align.Stretch;
                editor.style.marginLeft = editor.style.marginRight = 0;
                editor.style.marginTop = editor.style.marginBottom = 0;
                editor.style.paddingLeft = editor.style.paddingRight = 0;
                editor.style.paddingTop = editor.style.paddingBottom = 0;
                editor.style.fontSize = BodyText;
                editor.style.color = Ink;
                editor.style.unityTextAlign = alignment;
            }

            field.RegisterCallback<FocusInEvent>(_ => SetOutlineColor(input, Accent));
            field.RegisterCallback<FocusOutEvent>(_ => SetOutlineColor(input, Divider));
        }
        return field;
    }

    internal static Toggle MakeCheckbox(string caption, Action<bool> changed)
    {
        var toggle = new Toggle { text = caption };
        toggle.style.color = Ink;
        toggle.style.fontSize = BodyText;
        toggle.style.flexDirection = FlexDirection.Row;
        toggle.style.alignItems = Align.Center;
        toggle.style.marginLeft = toggle.style.marginTop = toggle.style.marginBottom = 0;
        toggle.style.paddingTop = toggle.style.paddingBottom = 0;
        toggle.style.minHeight = CheckboxHeight;
        var input = toggle.Q(className: Toggle.inputUssClassName);
        if (input != null)
        {
            input.style.flexDirection = FlexDirection.Row;
            input.style.alignItems = Align.Center;
            input.style.minHeight = CheckboxHeight;
            input.style.marginTop = input.style.marginBottom = 0;
            input.style.paddingTop = input.style.paddingBottom = 0;
            if (input.Q<Label>(className: Toggle.textUssClassName) is { } label)
            {
                label.style.marginTop = label.style.marginBottom = 0;
                label.style.paddingTop = label.style.paddingBottom = 0;
                label.style.unityTextAlign = TextAnchor.MiddleLeft;
            }
            if (input.Q(className: Toggle.checkmarkUssClassName) is { } box)
            {
                box.style.width = box.style.height = 16;
                box.style.marginTop = box.style.marginBottom = 0;
                box.style.marginRight = 7;
                box.style.alignSelf = Align.Center;
                box.style.flexShrink = 0;
                box.style.backgroundImage = StyleKeyword.None;
                Round(box, 4);
                Outline(box);
                var tick = MakeLabel("✓", SmallText, Accent);
                tick.StretchToParentSize();
                tick.style.marginTop = tick.style.marginBottom = tick.style.marginLeft = tick.style.marginRight = 0;
                tick.style.unityTextAlign = TextAnchor.MiddleCenter;
                tick.name = "roomtools-checkmark";
                box.Add(tick);
            }
        }
        SetCheckboxValue(toggle, toggle.value);
        toggle.RegisterValueChangedCallback(change =>
        {
            SetCheckboxValue(toggle, change.newValue);
            changed(change.newValue);
        });
        return toggle;
    }

    internal static void SetCheckboxValue(Toggle toggle, bool value)
    {
        toggle.SetValueWithoutNotify(value);
        if (toggle.Q<Label>("roomtools-checkmark") is { } tick)
        {
            tick.style.visibility = value ? Visibility.Visible : Visibility.Hidden;
            tick.text = "✓";
            tick.parent.style.backgroundColor = value ? AccentBackground : Surface;
        }
    }

    internal static void Truncate(TextElement element)
    {
        element.style.minWidth = 0;
        element.style.overflow = Overflow.Hidden;
        element.style.whiteSpace = WhiteSpace.NoWrap;
        element.style.textOverflow = TextOverflow.Ellipsis;
    }

    internal static void SetCheckboxValue(Toggle toggle, bool? value)
    {
        SetCheckboxValue(toggle, value == true);
        if (!value.HasValue && toggle.Q<Label>("roomtools-checkmark") is { } tick)
        {
            tick.text = "—";
            tick.style.visibility = Visibility.Visible;
        }
    }

    internal static void SetSliderReadout(SliderInt slider, Label label, int? value, Func<int, string> format)
    {
        if (slider.enabledInHierarchy
            && slider.panel?.GetCapturingElement(PointerId.mousePointerId) is VisualElement captured
            && slider.Contains(captured))
            return;

        if (value is int amount)
            slider.SetValueWithoutNotify(amount);
        label.text = value.HasValue ? format(slider.value) : "—";
    }

    internal static Button MakeButton(string caption, Action? action, ButtonTone tone = ButtonTone.Standard)
    {
        var (background, foreground) = tone switch
        {
            ButtonTone.Primary => (Accent, Surface),
            ButtonTone.Caution => (WarningBackground, Warning),
            ButtonTone.Destructive => (DangerBackground, Danger),
            _ => (Surface, Ink)
        };
        return MakeButton(caption, action, background, foreground);
    }

    internal static Button MakeButton(string caption, Action? action, Color background, Color foreground)
    {
        var button = new Button(action) { text = caption, enableRichText = false };
        StyleControlFrame(button, background);
        button.style.color = foreground;
        button.style.fontSize = BodyText;
        button.style.minWidth = 60;
        button.style.paddingLeft = 12;
        button.style.paddingRight = 12;
        button.style.whiteSpace = WhiteSpace.NoWrap;
        button.style.unityTextAlign = TextAnchor.MiddleCenter;
        bool hovered = false;
        button.RegisterCallback<PointerEnterEvent>(_ => UpdateHover(true));
        button.RegisterCallback<PointerLeaveEvent>(_ => UpdateHover(false));
        button.generateVisualContent += context =>
        {
            if (button.enabledInHierarchy && (hovered || button.ClassListContains(SelectedClass)))
                DrawShadow(context.painter2D, button.layout.size);
        };
        return button;

        void UpdateHover(bool value)
        {
            hovered = value;
            button.MarkDirtyRepaint();
        }
    }

    internal static void SetButtonSelected(Button button, bool selected, Color? idle = null, Color? active = null)
    {
        button.EnableInClassList(SelectedClass, selected);
        button.style.backgroundColor = selected ? active ?? Surface : idle ?? Color.clear;
        button.MarkDirtyRepaint();
    }

    private static void DrawShadow(Painter2D painter, Vector2 size)
    {
        if (size.x < 14 || size.y < 14)
            return;

        for (int spread = 3; spread >= 1; spread--)
        {
            painter.fillColor = new Color(0.08f, 0.15f, 0.13f, 0.035f);
            painter.BeginPath();
            RoundedPath(-spread, 0, size.x + spread, size.y + spread + 1, 6 + spread);
            RoundedPath(0, 0, size.x, size.y, 6);
            painter.Fill(FillRule.OddEven);
        }

        void RoundedPath(float left, float top, float right, float bottom, float radius)
        {
            painter.MoveTo(new Vector2(left + radius, top));
            painter.ArcTo(new Vector2(right, top), new Vector2(right, bottom), radius);
            painter.ArcTo(new Vector2(right, bottom), new Vector2(left, bottom), radius);
            painter.ArcTo(new Vector2(left, bottom), new Vector2(left, top), radius);
            painter.ArcTo(new Vector2(left, top), new Vector2(right, top), radius);
            painter.ClosePath();
        }
    }

    internal static void SetControlEnabled(VisualElement control, bool enabled)
    {
        control.SetEnabled(enabled);
        control.style.opacity = enabled ? 1 : 0.5f;
    }

    internal static void StyleListRow(VisualElement row)
    {
        row.style.flexShrink = 0;
        row.style.borderBottomWidth = 1;
        row.style.borderBottomColor = Divider;
        row.style.paddingTop = row.style.paddingBottom = 3;
    }

    internal const int ObjectListRowHeight = 39;

    internal static void StyleObjectListRow(VisualElement row)
    {
        StyleListRow(row);
        row.style.minHeight = ObjectListRowHeight;
        row.style.paddingLeft = row.style.paddingRight = 8;
    }

    internal static void StyleObjectListName(TextElement name)
    {
        name.style.flexGrow = 1;
        name.style.flexBasis = 0;
        name.style.minWidth = 0;
        Truncate(name);
    }

    internal static Label MakeObjectListMetric(int width)
    {
        var metric = MakeLabel(string.Empty, BodyText, Muted);
        metric.style.width = width;
        metric.style.flexShrink = 0;
        metric.style.marginRight = 8;
        metric.style.unityTextAlign = TextAnchor.MiddleRight;
        Truncate(metric);
        return metric;
    }

    internal static void AddListActionSlot(VisualElement actions, VisualElement slot)
    {
        slot.style.flexBasis = 0;
        slot.style.flexGrow = 1;
        slot.style.minWidth = 0;
        slot.style.marginLeft = 4;
        if (slot is Button button)
        {
            button.style.marginTop = button.style.marginBottom = 0;
            button.style.paddingLeft = button.style.paddingRight = 4;
            Truncate(button);
        }
        actions.Add(slot);
    }

    internal static void Outline(VisualElement element)
    {
        var style = element.style;
        style.borderTopWidth = style.borderRightWidth = style.borderBottomWidth = style.borderLeftWidth = 1;
        SetOutlineColor(element, Divider);
    }

    private static void SetOutlineColor(VisualElement element, Color color)
    {
        var style = element.style;
        style.borderTopColor = style.borderRightColor = style.borderBottomColor = style.borderLeftColor = color;
    }

    private static void StyleControlFrame(VisualElement control, Color background)
    {
        control.style.height = ControlHeight;
        control.style.backgroundColor = background;
        Round(control, ControlRadius);
        Outline(control);
    }

    internal static VisualElement MakeCard()
    {
        var card = new VisualElement();
        card.style.backgroundColor = Surface;
        card.style.paddingLeft = card.style.paddingRight = 12;
        card.style.paddingTop = card.style.paddingBottom = 10;
        card.style.marginBottom = 8;
        Round(card, 8);
        Outline(card);
        return card;
    }

    internal static ScrollView MakeScrollView(bool page = false)
    {
        var scroll = new ScrollView(ScrollViewMode.Vertical);
        StyleScrollView(scroll, page);
        return scroll;
    }

    internal static void StyleListView(ListView list)
    {
        // Each page already reports its empty state through a localized status label.
        list.makeNoneElement = () => new VisualElement { pickingMode = PickingMode.Ignore };
        if (list.Q<ScrollView>() is { } scroll)
            StyleScrollView(scroll);
    }

    internal static void StyleScrollView(ScrollView scroll, bool page = false)
    {
        scroll.style.flexGrow = 1;
        scroll.style.minHeight = 0;
        scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
        scroll.verticalScrollerVisibility = ScrollerVisibility.Auto;
        scroll.contentViewport.style.flexGrow = 1;
        scroll.contentViewport.style.overflow = Overflow.Hidden;
        scroll.contentViewport.parent.style.flexDirection = FlexDirection.Row;
        scroll.contentViewport.parent.style.flexGrow = 1;
        scroll.verticalScroller.style.width = 8;
        scroll.verticalScroller.style.marginLeft = 5;
        if (page)
        {
            // Use the window's right padding so the content width is stable when scrolling starts.
            scroll.style.overflow = Overflow.Visible;
            scroll.contentViewport.parent.style.overflow = Overflow.Visible;
            var scrollbar = scroll.verticalScroller.style;
            scrollbar.position = Position.Absolute;
            scrollbar.top = scrollbar.bottom = 0;
            scrollbar.right = -12;
            scrollbar.marginLeft = 0;
        }
        scroll.verticalScroller.style.backgroundColor = Divider;
        scroll.verticalScroller.lowButton.style.display = DisplayStyle.None;
        scroll.verticalScroller.highButton.style.display = DisplayStyle.None;
        scroll.verticalScroller.slider.style.flexGrow = 1;
        var thumb = scroll.verticalScroller.slider.Q(className: BaseSlider<float>.draggerUssClassName);
        if (thumb != null)
        {
            thumb.style.width = 8;
            thumb.style.backgroundColor = Muted;
            Round(thumb, 4);
        }
    }

    internal static SliderInt MakeNumberControl(string caption, int initialValue, int minimum, int maximum,
        Action<int>? changed = null, string suffix = "")
    {
        var slider = new SliderInt(caption, minimum, maximum) { showInputField = false };
        slider.style.fontSize = BodyText;
        slider.style.marginTop = 8;
        slider.style.flexDirection = FlexDirection.Column;
        slider.labelElement.style.minWidth = 0;
        slider.labelElement.style.marginBottom = 4;
        var input = slider.Q(className: BaseField<int>.inputUssClassName);
        if (input != null)
            input.style.height = 24;
        var tracker = slider.Q(className: BaseSlider<int>.trackerUssClassName);
        if (tracker != null)
        {
            tracker.style.position = Position.Absolute;
            tracker.style.left = tracker.style.right = 0;
            tracker.style.top = 9;
            tracker.style.height = 6;
            tracker.style.backgroundColor = Divider;
            Round(tracker, 3);
        }
        var thumb = slider.Q(className: BaseSlider<int>.draggerUssClassName);
        if (thumb != null)
        {
            thumb.style.position = Position.Absolute;
            thumb.style.top = 4;
            thumb.style.width = thumb.style.height = 16;
            thumb.style.backgroundColor = Accent;
            Round(thumb, 8);
        }
        UpdateLabel(initialValue);
        slider.SetValueWithoutNotify(initialValue);
        slider.RegisterValueChangedCallback(evt => UpdateLabel(evt.newValue));
        if (changed != null)
        {
            // Captured pointer-up events go directly to the drag container, bypassing the slider.
            var dragContainer = slider.Q(className: BaseSlider<int>.dragContainerUssClassName)!;
            dragContainer.RegisterCallback<PointerUpEvent>(evt =>
            {
                if (evt.button == 0 && slider.enabledInHierarchy && dragContainer.HasPointerCapture(evt.pointerId))
                    changed(slider.value);
            }, TrickleDown.TrickleDown);
            slider.RegisterCallback<FocusOutEvent>(_ => changed(slider.value));
            slider.RegisterCallback<KeyUpEvent>(_ => changed(slider.value));
        }
        return slider;

        void UpdateLabel(int value)
        {
            string number = $"{value}{suffix}";
            slider.label = string.IsNullOrEmpty(caption) ? number : $"{caption}  {number}";
        }
    }

    internal static void Round(VisualElement element, int radius)
    {
        element.style.borderTopLeftRadius = radius;
        element.style.borderTopRightRadius = radius;
        element.style.borderBottomLeftRadius = radius;
        element.style.borderBottomRightRadius = radius;
    }
}
