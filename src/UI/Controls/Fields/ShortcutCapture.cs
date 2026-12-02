using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using RoomTools.Localization;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Buttons;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.UI.Controls.Fields;

internal sealed class ShortcutCapture
{
    private readonly UiText text;
    private readonly List<Binding> bindings = new();
    private Binding? active;
    private Action<KeyCode?>? preview;
    private Button? capturingButton;
    private VisualElement? captureRoot;
    private int startFrame;

    internal ShortcutCapture(UiText text) => this.text = text;

    internal bool IsCapturing => active.HasValue || preview != null;

    // 组件预览使用同一个键位框，录入结果只更新预览值。
    internal VisualElement CreateFixedField(string tooltip, KeyboardShortcut initialValue, Action<KeyboardShortcut>? changed = null)
    {
        var (control, shortcut, prompt) = MakeFixedField(tooltip);
        var currentValue = initialValue;
        shortcut.text = text.ShortcutCaption(currentValue, false);
        shortcut.clicked += () =>
        {
            bool cancel = capturingButton == shortcut;
            Reset();
            if (cancel)
                return;
            preview = key =>
            {
                if (key is { } captured)
                {
                    currentValue = new KeyboardShortcut(captured);
                    changed?.Invoke(currentValue);
                }
                shortcut.text = text.ShortcutCaption(currentValue, false);
                SetListening(shortcut, prompt, false);
            };
            StartListening(shortcut, prompt);
        };
        return control;
    }

    // 正式设置复用预览外观，并在保存前检查已登记的快捷键。
    internal VisualElement CreateFixedField(string tooltip, ConfigEntry<KeyboardShortcut> setting, bool eitherAlt = false)
    {
        var (control, button, prompt) = MakeFixedField(tooltip);
        var binding = new Binding(setting, button, prompt, eitherAlt);
        bindings.Add(binding);
        RestoreCaption(binding);
        button.clicked += () =>
        {
            bool cancel = capturingButton == button;
            Reset();
            if (cancel)
                return;
            active = binding;
            StartListening(button, prompt);
        };
        return control;
    }

    // 键位固定占宽，悬浮提示不会挤动设置行。
    private static (VisualElement Field, Button Button, Label Prompt) MakeFixedField(string tooltip)
    {
        var control = new VisualElement();
        control.style.width = 84;
        control.style.flexShrink = 0;
        var shortcut = new Button { tooltip = tooltip, enableRichText = false };
        StyleFlatButton(shortcut, WindowBackground, Ink, Divider);
        shortcut.style.marginRight = 0;
        Truncate(shortcut);
        control.Add(shortcut);

        var prompt = MakeLabel(string.Empty, BodyText, Surface);
        prompt.style.position = Position.Absolute;
        prompt.style.right = 0;
        prompt.style.bottom = 36;
        prompt.style.paddingLeft = prompt.style.paddingRight = 8;
        prompt.style.paddingTop = prompt.style.paddingBottom = 5;
        prompt.style.backgroundColor = Ink;
        prompt.style.whiteSpace = WhiteSpace.NoWrap;
        prompt.style.display = DisplayStyle.None;
        Round(prompt, 5);
        control.Add(prompt);
        return (control, shortcut, prompt);
    }

    private void StartListening(Button button, Label prompt)
    {
        prompt.text = $"{text["pressKey"]} · {text["captureHint"]}";
        button.text = text["pressKey"];
        SetListening(button, prompt, true);
        BeginCapture(button);
    }

    private static void SetListening(Button button, Label prompt, bool listening)
    {
        button.style.backgroundColor = listening ? AccentBackground : WindowBackground;
        SetOutlineColor(button, listening ? Theme.Tint : Divider);
        prompt.style.display = listening ? DisplayStyle.Flex : DisplayStyle.None;
    }

    // 录入时让按钮持有焦点，另外捕获空白区域等不会转移焦点的点击。
    private void BeginCapture(Button button)
    {
        capturingButton = button;
        captureRoot = button.panel?.visualTree;
        startFrame = Time.frameCount;
        button.RegisterCallback<FocusOutEvent>(OnCaptureFocusOut);
        button.RegisterCallback<DetachFromPanelEvent>(OnCaptureDetached);
        captureRoot?.RegisterCallback<PointerDownEvent>(OnCapturePointerDown, TrickleDown.TrickleDown);
        button.Focus();
    }

    private void OnCaptureFocusOut(FocusOutEvent evt) => Reset();

    private void OnCaptureDetached(DetachFromPanelEvent evt) => Reset();

    private void OnCapturePointerDown(PointerDownEvent evt)
    {
        if (capturingButton is { } button && evt.target is VisualElement target
            && target != button && !button.Contains(target))
            Reset();
    }

    // 清理当前录入的事件和提示，取消时只恢复显示。
    internal void Reset()
    {
        capturingButton?.UnregisterCallback<FocusOutEvent>(OnCaptureFocusOut);
        capturingButton?.UnregisterCallback<DetachFromPanelEvent>(OnCaptureDetached);
        captureRoot?.UnregisterCallback<PointerDownEvent>(OnCapturePointerDown, TrickleDown.TrickleDown);
        capturingButton = null;
        captureRoot = null;
        active = null;
        var complete = preview;
        preview = null;
        complete?.Invoke(null);
        foreach (var binding in bindings)
        {
            RestoreCaption(binding);
            SetListening(binding.Button, binding.Prompt, false);
        }
    }

    internal bool Poll()
    {
        if (!IsCapturing)
            return false;
        if (!Application.isFocused)
        {
            Reset();
            return false;
        }
        if (startFrame == Time.frameCount)
            return true;

        var input = UnityInput.Current;
        if (input.GetKeyDown(KeyCode.Escape))
        {
            Reset();
            return true;
        }

        foreach (var key in input.SupportedKeyCodes)
        {
            if (!IsBindableKey(key, active?.EitherAlt == true) || !input.GetKeyDown(key))
                continue;
            if (active is not { } target)
            {
                var complete = preview;
                preview = null;
                Reset();
                complete?.Invoke(key);
                break;
            }

            if (bindings.Exists(binding => binding.Setting != target.Setting && binding.Setting.Value.MainKey == key))
            {
                target.Prompt.text = text["labelsShortcutConflict"];
                return true;
            }
            try
            {
                target.Setting.Value = new KeyboardShortcut(key);
                Reset();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Reset();
                target.Prompt.text = text["shortcutSaveFailed"];
                target.Prompt.style.display = DisplayStyle.Flex;
            }
            break;
        }
        return true;
    }

    private void RestoreCaption(Binding binding)
    {
        binding.Button.text = text.ShortcutCaption(binding.Setting.Value, binding.EitherAlt);
    }

    private static bool IsBindableKey(KeyCode key, bool eitherAlt) =>
        (eitherAlt && key is KeyCode.LeftAlt or KeyCode.RightAlt)
        || (key > KeyCode.None && key < KeyCode.Mouse0
            && key is not (KeyCode.Escape or KeyCode.LeftShift or KeyCode.RightShift
                or KeyCode.LeftControl or KeyCode.RightControl or KeyCode.LeftAlt or KeyCode.RightAlt
                or KeyCode.LeftCommand or KeyCode.RightCommand or KeyCode.LeftWindows or KeyCode.RightWindows
                or KeyCode.AltGr));

    private readonly struct Binding
    {
        internal readonly ConfigEntry<KeyboardShortcut> Setting;
        internal readonly Button Button;
        internal readonly Label Prompt;
        internal readonly bool EitherAlt;

        internal Binding(ConfigEntry<KeyboardShortcut> setting, Button button, Label prompt, bool eitherAlt)
        {
            Setting = setting;
            Button = button;
            Prompt = prompt;
            EitherAlt = eitherAlt;
        }
    }
}
