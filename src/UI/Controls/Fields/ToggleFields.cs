using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.UI.Controls.Fields;

internal static class ToggleFields
{
    internal const int CheckboxHeight = 26;

    // 轨道和圆形滑块保持固定尺寸，窄窗时让开关整组换行。
    internal static Toggle MakeSwitch(string caption, bool enabled)
    {
        const int trackWidth = 34;
        const int trackHeight = 18;
        const int inset = 2;
        const int knobSize = trackHeight - 2 * inset;
        var toggle = new Toggle { text = caption };
        toggle.SetValueWithoutNotify(enabled);
        toggle.style.marginLeft = toggle.style.marginTop = toggle.style.marginBottom = 0;
        toggle.style.minHeight = 26;
        toggle.style.flexShrink = 0;
        toggle.style.flexDirection = FlexDirection.Row;
        toggle.style.alignItems = Align.Center;
        var input = toggle.Q(className: Toggle.inputUssClassName);
        input.style.flexDirection = FlexDirection.Row;
        input.style.alignItems = Align.Center;
        input.style.marginTop = input.style.marginBottom = 0;
        if (input.Q<TextElement>(className: Toggle.textUssClassName) is { } label)
        {
            label.style.marginTop = label.style.marginBottom = 0;
            label.style.whiteSpace = WhiteSpace.NoWrap;
        }
        var track = input.Q(className: Toggle.checkmarkUssClassName);
        track.style.width = trackWidth;
        track.style.height = trackHeight;
        track.style.flexShrink = 0;
        track.style.marginTop = track.style.marginBottom = 0;
        track.style.marginRight = 6;
        track.style.backgroundImage = StyleKeyword.None;
        track.style.borderTopWidth = track.style.borderBottomWidth = 0;
        track.style.borderLeftWidth = track.style.borderRightWidth = 0;
        Round(track, trackHeight / 2);
        var knob = new VisualElement { pickingMode = PickingMode.Ignore };
        knob.style.position = Position.Absolute;
        knob.style.left = knob.style.top = inset;
        knob.style.width = knob.style.height = knobSize;
        knob.style.backgroundColor = Surface;
        knob.style.transitionProperty = new List<StylePropertyName> { new("translate") };
        knob.style.transitionDuration = new List<TimeValue> { new(120, TimeUnit.Millisecond) };
        Round(knob, knobSize / 2);
        track.Add(knob);
        Draw(enabled);
        toggle.RegisterValueChangedCallback(change => Draw(change.newValue));
        return toggle;

        void Draw(bool on)
        {
            track.style.backgroundColor = on ? Theme.Tint : Divider;
            knob.style.translate = new Translate(on ? trackWidth - trackHeight : 0, 0);
        }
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

    internal static void SetCheckboxValue(Toggle toggle, bool? value)
    {
        SetCheckboxValue(toggle, value == true);
        if (!value.HasValue && toggle.Q<Label>("roomtools-checkmark") is { } tick)
        {
            tick.text = "—";
            tick.style.visibility = Visibility.Visible;
        }
    }
}
