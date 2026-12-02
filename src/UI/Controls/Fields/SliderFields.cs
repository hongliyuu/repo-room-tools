using System;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.UI.Controls.Fields;

internal static class SliderFields
{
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
            thumb.style.backgroundColor = Theme.Tint;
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
}
