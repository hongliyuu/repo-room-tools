using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.UI.Controls.Fields;

internal static class ToggleFields
{
    internal const int SwitchHeight = 26;
    internal const int SwitchTrackWidth = 34;
    private const string SwitchKnobName = "roomtools-switch-knob";
    private const string UnknownStateName = "roomtools-switch-unknown";
    private const int TrackHeight = 18;

    internal static Toggle MakeSwitch(string caption, Action<bool> changed) => MakeSwitch(caption, false, changed);

    // 文字和胶囊作为一项按内容取宽，父容器按整项换行。
    internal static Toggle AddCompactSwitch(VisualElement parent, string caption, bool value,
        Action<bool>? changed = null)
    {
        var toggle = MakeSwitch(caption, value, changed);
        toggle.style.marginRight = 20;
        toggle.tooltip = caption;

        var input = toggle.Q(className: Toggle.inputUssClassName);
        if (input != null)
        {
            if (input.Q<TextElement>(className: Toggle.textUssClassName) is { } label)
            {
                label.style.flexGrow = 0;
                label.style.marginLeft = label.style.marginRight = 0;
            }
            if (input.Q(className: Toggle.checkmarkUssClassName) is { } track)
            {
                track.style.marginLeft = 8;
                track.style.marginRight = 0;
                track.BringToFront();
            }
        }
        parent.Add(toggle);
        return toggle;
    }

    // 轨道和圆形滑块保持固定尺寸，窄窗时让开关整组换行。
    internal static Toggle MakeSwitch(string caption, bool enabled, Action<bool>? changed = null)
    {
        const int inset = 2;
        const int knobSize = TrackHeight - 2 * inset;
        var toggle = new Toggle { text = caption };
        toggle.style.color = Ink;
        toggle.style.fontSize = BodyText;
        toggle.style.marginLeft = toggle.style.marginTop = toggle.style.marginBottom = 0;
        toggle.style.minHeight = SwitchHeight;
        toggle.style.flexShrink = 0;
        toggle.style.maxWidth = Length.Percent(100);
        toggle.style.flexDirection = FlexDirection.Row;
        toggle.style.alignItems = Align.Center;
        var input = toggle.Q(className: Toggle.inputUssClassName);
        input.style.flexDirection = FlexDirection.Row;
        input.style.alignItems = Align.Center;
        input.style.marginTop = input.style.marginBottom = 0;
        input.style.minWidth = 0;
        if (input.Q<TextElement>(className: Toggle.textUssClassName) is { } label)
        {
            label.style.marginTop = label.style.marginBottom = 0;
            label.style.flexShrink = 1;
            Truncate(label);
        }
        var track = input.Q(className: Toggle.checkmarkUssClassName);
        track.style.width = SwitchTrackWidth;
        track.style.height = TrackHeight;
        track.style.flexShrink = 0;
        track.style.marginTop = track.style.marginBottom = 0;
        track.style.marginRight = string.IsNullOrEmpty(caption) ? 0 : 6;
        track.style.backgroundImage = StyleKeyword.None;
        track.style.borderTopWidth = track.style.borderBottomWidth = 0;
        track.style.borderLeftWidth = track.style.borderRightWidth = 0;
        Round(track, TrackHeight / 2);
        var knob = new VisualElement { name = SwitchKnobName, pickingMode = PickingMode.Ignore };
        knob.style.position = Position.Absolute;
        knob.style.left = knob.style.top = inset;
        knob.style.width = knob.style.height = knobSize;
        knob.style.backgroundColor = Surface;
        knob.style.transitionProperty = new List<StylePropertyName> { new("translate") };
        knob.style.transitionDuration = new List<TimeValue> { new(120, TimeUnit.Millisecond) };
        Round(knob, knobSize / 2);
        track.Add(knob);
        var unknown = MakeLabel("—", SmallText, Ink);
        unknown.name = UnknownStateName;
        unknown.StretchToParentSize();
        unknown.style.marginTop = unknown.style.marginBottom = unknown.style.marginLeft = unknown.style.marginRight = 0;
        unknown.style.unityTextAlign = TextAnchor.MiddleCenter;
        track.Add(unknown);
        SetSwitchValue(toggle, enabled);
        toggle.RegisterValueChangedCallback(change =>
        {
            SetSwitchValue(toggle, change.newValue);
            changed?.Invoke(change.newValue);
        });
        return toggle;
    }

    // 同步回填更新胶囊外观并跳过写入回调。未知值在轨道中央显示破折号。
    internal static void SetSwitchValue(Toggle toggle, bool? value)
    {
        toggle.SetValueWithoutNotify(value == true);
        var knob = toggle.Q(SwitchKnobName);
        knob.parent.style.backgroundColor = value == true ? Theme.Tint : Divider;
        knob.style.translate = new Translate(value == true ? SwitchTrackWidth - TrackHeight : 0, 0);
        knob.style.visibility = value.HasValue ? Visibility.Visible : Visibility.Hidden;
        knob.parent.Q(UnknownStateName).style.visibility = value.HasValue ? Visibility.Hidden : Visibility.Visible;
    }
}
