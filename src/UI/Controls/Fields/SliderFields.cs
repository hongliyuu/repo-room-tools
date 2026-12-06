using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.UI.Controls.Fields;

internal static class SliderFields
{
    private static readonly HashSet<SliderInt> Dragging = new();

    internal static bool IsDragging(SliderInt slider) => Dragging.Contains(slider);

    // 页面刷新回填滑条时跳过正在拖动的控件，避免把滑块拉回旧值。
    internal static void SetSliderValue(SliderInt slider, int value)
    {
        if (!IsDragging(slider))
            slider.SetValueWithoutNotify(value);
    }

    // 设置行共用滑条和右侧读数，空间不足时整组控件换行。
    internal static (SliderInt Slider, Label Readout) AddSliderRow(VisualElement parent, string caption,
        int initialValue, int minimum, int maximum, Func<int, string> format, Action<int> changed, bool first = false)
    {
        var row = MakeControlRow(parent, caption, first);
        var (slider, readout) = AddSliderWithReadout(row, initialValue, minimum, maximum, format, changed, width: 224);
        readout.style.unityTextAlign = TextAnchor.MiddleRight;
        return (slider, readout);
    }

    // 紧凑行和设置行共用滑条读数，固定读数空间以免位数变化时滑条跳动。
    internal static (SliderInt Slider, Label Readout) AddSliderWithReadout(VisualElement parent,
        int initialValue, int minimum, int maximum, Func<int, string> format, Action<int>? changed, int width)
    {
        var controls = MakeActionRow();
        controls.style.flexWrap = Wrap.NoWrap;
        controls.style.width = width;
        controls.style.minWidth = 0;
        controls.style.maxWidth = Length.Percent(100);
        parent.Add(controls);
        var slider = MakeNumberControl(string.Empty, initialValue, minimum, maximum, changed);
        slider.style.flexGrow = 1;
        slider.style.minWidth = 0;
        slider.style.marginTop = 0;
        slider.labelElement.style.display = DisplayStyle.None;
        controls.Add(slider);
        var readout = MakeLabel(format(slider.value), BodyText, Ink);
        readout.style.minWidth = 70;
        readout.style.marginLeft = 8;
        readout.style.unityTextAlign = TextAnchor.MiddleLeft;
        controls.Add(readout);
        slider.RegisterValueChangedCallback(change => readout.text = format(change.newValue));
        return (slider, readout);
    }

    internal static void SetSliderReadout(SliderInt slider, Label label, int? value, Func<int, string> format)
    {
        if (IsDragging(slider))
            return;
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
        // 记录拖动状态，供页面刷新时跳过 SetValueWithoutNotify。
        slider.RegisterCallback<PointerDownEvent>(_ => Dragging.Add(slider), TrickleDown.TrickleDown);
        slider.RegisterCallback<PointerUpEvent>(_ => Dragging.Remove(slider), TrickleDown.TrickleDown);
        slider.RegisterCallback<PointerCaptureOutEvent>(_ => Dragging.Remove(slider));
        slider.RegisterCallback<DetachFromPanelEvent>(_ => Dragging.Remove(slider));
        UpdateLabel(initialValue);
        slider.SetValueWithoutNotify(initialValue);
        slider.RegisterValueChangedCallback(evt => UpdateLabel(evt.newValue));
        if (changed != null)
        {
            // Captured pointer-up events go directly to the drag container, bypassing the slider.
            var dragContainer = slider.Q(className: BaseSlider<int>.dragContainerUssClassName)!;
            dragContainer.RegisterCallback<PointerUpEvent>(evt =>
            {
                Dragging.Remove(slider);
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
