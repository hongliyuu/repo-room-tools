using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using RoomTools.Localization;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.UiStyle;

namespace RoomTools.UI;

internal sealed class ShortcutCapture
{
    private readonly UiText text;
    private readonly List<Binding> bindings = new();
    private Binding? active;
    private int startFrame;

    internal ShortcutCapture(UiText text) => this.text = text;

    internal bool IsCapturing => active.HasValue;

    internal Button CreateButton(ConfigEntry<KeyboardShortcut> setting, Label hint, int width,
        bool eitherAlt = false, string? captionKey = null)
    {
        var button = MakeButton(string.Empty, null, Surface, Accent);
        button.style.width = width;
        button.style.maxWidth = Length.Percent(100);
        button.style.flexShrink = 0;
        Truncate(button);
        var binding = new Binding(setting, button, hint, eitherAlt, captionKey);
        bindings.Add(binding);
        RestoreCaption(binding);
        button.clicked += () =>
        {
            Reset();
            active = binding;
            startFrame = Time.frameCount;
            button.text = text["pressKey"];
            button.tooltip = string.Empty;
            hint.text = text["captureHint"];
            hint.style.display = DisplayStyle.Flex;
            button.Blur();
        };
        button.RegisterCallback<DetachFromPanelEvent>(_ =>
        {
            if (active?.Button == button)
                Reset();
        });
        return button;
    }

    internal void Reset()
    {
        active = null;
        foreach (var binding in bindings)
        {
            RestoreCaption(binding);
            binding.Hint.style.display = DisplayStyle.None;
        }
    }

    internal bool Poll()
    {
        if (active is not { } target)
            return false;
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
            if (!IsBindableKey(key, target.EitherAlt) || !input.GetKeyDown(key))
                continue;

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
        string key = text.ShortcutCaption(binding.Setting.Value, binding.EitherAlt);
        binding.Button.text = binding.CaptionKey is { } caption ? text.Format(caption, key) : key;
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
        internal readonly string? CaptionKey;

        internal Binding(ConfigEntry<KeyboardShortcut> setting, Button button, Label hint, bool eitherAlt, string? captionKey)
        {
            Setting = setting;
            Button = button;
            Hint = hint;
            EitherAlt = eitherAlt;
            CaptionKey = captionKey;
        }
    }
}
