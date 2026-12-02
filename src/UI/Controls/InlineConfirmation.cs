using System;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Buttons;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.UI.Controls;

internal sealed class InlineConfirmation
{
    private readonly Button cancel;
    private Button? active;
    private Label? prompt;
    private Action? execute;
    private string caption = string.Empty;
    private StyleColor background;
    private StyleColor foreground;

    internal InlineConfirmation(string cancelCaption)
    {
        cancel = MakeButton(cancelCaption, Reset, Surface, Ink);
        cancel.style.marginRight = 6;
    }

    internal void Arm(Button button, string confirmCaption, Action action, Label? hint = null, string? message = null,
        bool showCancel = true, bool caution = false)
    {
        Reset();
        var row = button.parent;
        active = button;
        execute = action;
        caption = button.text;
        background = button.style.backgroundColor;
        foreground = button.style.color;
        button.text = confirmCaption;
        button.style.backgroundColor = caution ? Warning : Danger;
        button.style.color = Surface;
        cancel.style.marginBottom = button.style.marginBottom;
        if (showCancel)
            row.Insert(row.IndexOf(button) + 1, cancel);
        prompt = hint;
        if (prompt != null)
        {
            prompt.text = message;
            prompt.style.display = DisplayStyle.Flex;
        }
    }

    internal bool TryConfirm(Button button)
    {
        if (active != button || execute is not { } action)
            return false;
        Reset();
        action();
        return true;
    }

    internal bool IsArmed(Button button) => active == button;

    internal void Reset(Button button)
    {
        if (IsArmed(button))
            Reset();
    }

    internal void Reset()
    {
        if (active == null)
            return;
        active.text = caption;
        active.style.backgroundColor = background;
        active.style.color = foreground;
        cancel.RemoveFromHierarchy();
        if (prompt != null)
            prompt.style.display = DisplayStyle.None;
        active = null;
        prompt = null;
        execute = null;
    }
}
