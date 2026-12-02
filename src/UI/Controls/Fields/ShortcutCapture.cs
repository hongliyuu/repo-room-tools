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

    // 共用录入和取消流程，由调用方决定新键位的用途。
    private void CaptureTransient(Button button, Action<KeyCode?> complete)
    {
        Reset();
        preview = complete;
        BeginCapture(button);
    }

    // 键位保留在固定宽度的按键内，录入提示悬浮显示。
    internal VisualElement CreateFixedField(string tooltip, KeyboardShortcut initialValue, Action<KeyboardShortcut>? changed = null)
    {
        var control = new VisualElement();
        control.style.width = 72;
        control.style.flexShrink = 0;
        var shortcut = new Button { text = text.ShortcutCaption(initialValue, false), tooltip = tooltip };
        StyleFlatButton(shortcut, WindowBackground, Ink, Divider);
        shortcut.style.marginRight = 0;
        Truncate(shortcut);
        control.Add(shortcut);

        var prompt = MakeLabel($"{text["pressKey"]} · {text["captureHint"]}", 12, Surface);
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

        bool listening = false;
        shortcut.clicked += () =>
        {
            if (listening)
            {
                Reset();
                return;
            }
            CaptureTransient(shortcut, key =>
            {
                if (key is { } captured)
                {
                    var binding = new KeyboardShortcut(captured);
                    shortcut.text = text.ShortcutCaption(binding, false);
                    changed?.Invoke(binding);
                }
                SetListening(false);
            });
            SetListening(true);
        };
        return control;

        void SetListening(bool active)
        {
            listening = active;
            shortcut.style.backgroundColor = active ? AccentBackground : WindowBackground;
            var edge = active ? Theme.Tint : Divider;
            shortcut.style.borderTopColor = shortcut.style.borderBottomColor =
                shortcut.style.borderLeftColor = shortcut.style.borderRightColor = edge;
            prompt.style.display = active ? DisplayStyle.Flex : DisplayStyle.None;
        }
    }

    internal Button CreateButton(ConfigEntry<KeyboardShortcut> setting, Label hint, int width,
        bool eitherAlt = false)
    {
        var button = MakeButton(string.Empty, null, Surface, Accent);
        button.style.width = width;
        button.style.maxWidth = Length.Percent(100);
        button.style.flexShrink = 0;
        Truncate(button);
        var binding = new Binding(setting, button, hint, eitherAlt);
        bindings.Add(binding);
        RestoreCaption(binding);
        button.clicked += () =>
        {
            Reset();
            active = binding;
            button.text = text["pressKey"];
            button.tooltip = string.Empty;
            hint.text = text["captureHint"];
            hint.style.display = DisplayStyle.Flex;
            BeginCapture(button);
        };
        return button;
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
            binding.Hint.style.display = DisplayStyle.None;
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
                target.Hint.text = text["labelsShortcutConflict"];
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
                target.Hint.text = text["shortcutSaveFailed"];
                target.Hint.style.display = DisplayStyle.Flex;
            }
            break;
        }
        return true;
    }

    private void RestoreCaption(Binding binding)
    {
        binding.Button.text = text.ShortcutCaption(binding.Setting.Value, binding.EitherAlt);
        binding.Button.tooltip = binding.Button.text;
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
        internal readonly Label Hint;
        internal readonly bool EitherAlt;

        internal Binding(ConfigEntry<KeyboardShortcut> setting, Button button, Label hint, bool eitherAlt)
        {
            Setting = setting;
            Button = button;
            Hint = hint;
            EitherAlt = eitherAlt;
        }
    }
}
