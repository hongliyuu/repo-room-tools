using System;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Buttons;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.UI.Controls;

internal sealed class ConfirmationOverlay : VisualElement
{
    private readonly VisualElement card;
    private readonly Label title;
    private readonly Label detail;
    private readonly Button cancel;
    private readonly Button confirm;
    private Button? trigger;
    private Action? execute;

    internal ConfirmationOverlay(string cancelCaption)
    {
        pickingMode = PickingMode.Ignore;
        this.StretchToParentSize();
        style.alignItems = Align.Center;
        style.justifyContent = Justify.Center;
        style.paddingLeft = style.paddingRight = 12;
        style.display = DisplayStyle.None;
        card = MakeCard();
        card.style.width = 460;
        card.style.maxWidth = Length.Percent(100);
        card.style.marginBottom = 0;
        Add(card);
        title = MakeHeading(string.Empty);
        card.Add(title);
        detail = MakeLabel(string.Empty, BodyText, Muted);
        detail.style.whiteSpace = WhiteSpace.Normal;
        detail.style.marginBottom = 8;
        card.Add(detail);
        var actions = MakeActionRow();
        actions.style.justifyContent = Justify.FlexEnd;
        cancel = MakeButton(cancelCaption, () => Dismiss());
        confirm = MakeButton(string.Empty, Confirm);
        actions.Add(cancel);
        actions.Add(confirm);
        card.Add(actions);
    }

    // 同一窗口只展示一项确认。原按钮只负责打开，执行绑定到本次请求。
    internal static void Show(Button source, string caption, Action action, string? message = null, bool caution = false)
    {
        if (!source.enabledInHierarchy || source.panel?.visualTree.Q<ConfirmationOverlay>() is not { } overlay)
            return;

        overlay.Dismiss();
        overlay.trigger = source;
        overlay.execute = action;
        overlay.title.text = source.text;
        overlay.detail.text = message ?? string.Empty;
        overlay.detail.style.display = string.IsNullOrEmpty(message) ? DisplayStyle.None : DisplayStyle.Flex;
        overlay.confirm.text = caption;
        overlay.confirm.style.backgroundColor = caution ? Warning : Danger;
        overlay.confirm.style.color = Surface;
        overlay.style.display = DisplayStyle.Flex;
        source.RegisterCallback<DetachFromPanelEvent>(overlay.OnSourceDetached);
        overlay.panel.visualTree.RegisterCallback<PointerDownEvent>(overlay.OnPointerDown, TrickleDown.TrickleDown);
        overlay.cancel.Focus();
    }

    // 页面在选择、权限或列表绑定改变时，只收起自己发起的确认。
    internal static void Dismiss(VisualElement scope)
    {
        if (scope.panel?.visualTree.Q<ConfirmationOverlay>() is { trigger: { } source } overlay
            && (source == scope || scope.Contains(source)))
            overlay.Dismiss();
    }

    // 判断某个页面发起的确认是否仍然打开；按住展开的名单松键时用它保留面板和按钮。
    internal static bool IsOpenFor(VisualElement scope) =>
        scope.panel?.visualTree.Q<ConfirmationOverlay>() is { trigger: { } source } overlay
        && overlay.style.display == DisplayStyle.Flex
        && (source == scope || scope.Contains(source));

    internal bool ContainsPointer(Vector2 pointer) => trigger != null && card.worldBound.Contains(pointer);

    internal bool Dismiss()
    {
        if (trigger == null)
            return false;

        trigger.UnregisterCallback<DetachFromPanelEvent>(OnSourceDetached);
        panel?.visualTree.UnregisterCallback<PointerDownEvent>(OnPointerDown, TrickleDown.TrickleDown);
        if (focusController?.focusedElement is VisualElement focused && Contains(focused))
            focused.Blur();
        trigger = null;
        execute = null;
        style.display = DisplayStyle.None;
        return true;
    }

    private void OnSourceDetached(DetachFromPanelEvent evt) => Dismiss();

    private void OnPointerDown(PointerDownEvent evt)
    {
        if (evt.target is VisualElement target && !Contains(target))
            Dismiss();
    }

    private void Confirm()
    {
        var action = trigger is { enabledInHierarchy: true } ? execute : null;
        Dismiss();
        action?.Invoke();
    }
}
