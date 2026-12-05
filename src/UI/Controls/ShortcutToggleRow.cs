using System;
using UnityEngine.UIElements;
using RoomTools.UI.Controls.Fields;
using static RoomTools.UI.Controls.Fields.ToggleFields;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.UI.Controls;

// 统一显示本机功能开关和对应快捷键，避免每个页面重复拼接布局。
internal sealed class ShortcutToggleRow : VisualElement
{
    private readonly VisualElement shortcutGroup;

    internal Toggle Toggle { get; }
    internal VisualElement ShortcutField { get; }

    internal ShortcutToggleRow(string caption, bool value, Action<bool> changed,
        string shortcutCaption, VisualElement shortcutField)
    {
        style.flexDirection = FlexDirection.Row;
        style.flexWrap = Wrap.Wrap;
        style.alignItems = Align.Center;
        style.justifyContent = Justify.SpaceBetween;
        style.minHeight = ControlHeight + 4;
        style.flexShrink = 0;
        style.marginBottom = 4;

        Toggle = AddCompactSwitch(this, caption, value, changed);

        shortcutGroup = MakeActionRow();
        shortcutGroup.style.alignItems = Align.Center;
        shortcutGroup.style.marginLeft = StyleKeyword.Auto;
        shortcutGroup.style.flexShrink = 0;
        var label = MakeLabel(shortcutCaption, BodyText, Ink);
        label.style.marginRight = 8;
        shortcutGroup.Add(label);
        ShortcutField = shortcutField;
        shortcutGroup.Add(shortcutField);
        Add(shortcutGroup);
    }

    internal void SetControlsEnabled(bool enabled)
    {
        SetControlEnabled(Toggle, enabled);
        SetControlEnabled(ShortcutField, enabled);
    }
}
