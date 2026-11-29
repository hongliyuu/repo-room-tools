using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using RoomTools.Localization;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.UiStyle;

namespace RoomTools.Features.Settings;

internal sealed class SettingsPage : VisualElement
{
    private readonly UiText text;
    private readonly ConfigEntry<KeyboardShortcut> shortcut;
    private readonly Button editButton;
    private readonly Label hint;
    private int captureStartFrame = -1;

    internal SettingsPage(UiText text, ConfigEntry<KeyboardShortcut> shortcut)
    {
        this.text = text;
        this.shortcut = shortcut;

        var row = new VisualElement();
        row.style.flexDirection = FlexDirection.Row;
        row.style.alignItems = Align.Center;
        row.style.justifyContent = Justify.SpaceBetween;
        row.style.paddingTop = 8;
        row.style.paddingBottom = 8;
        row.style.paddingLeft = 12;
        row.style.paddingRight = 12;
        row.style.backgroundColor = Surface;
        Round(row, 8);
        Outline(row);
        Add(row);

        var label = MakeLabel(text["toggleShortcut"], 15, Ink);
        label.style.flexShrink = 1;
        label.style.whiteSpace = WhiteSpace.Normal;
        label.style.marginRight = 8;
        row.Add(label);

        editButton = MakeButton(ShortcutCaption(), StartCapture, AccentBackground, Accent);
        editButton.name = "edit-shortcut";
        row.Add(editButton);
        hint = MakeLabel(string.Empty, 13, Muted);
        hint.style.marginTop = 6;
        hint.style.whiteSpace = WhiteSpace.Normal;
        Add(hint);
        RegisterCallback<DetachFromPanelEvent>(_ => Refresh());
    }

    internal bool IsCapturing => captureStartFrame >= 0;

    internal void Refresh()
    {
        captureStartFrame = -1;
        editButton.text = ShortcutCaption();
        hint.text = string.Empty;
    }

    internal bool PollCapture()
    {
        if (!IsCapturing)
            return false;
        if (captureStartFrame == Time.frameCount)
            return true;

        var input = UnityInput.Current;
        if (input.GetKeyDown(KeyCode.Escape))
        {
            Refresh();
            return true;
        }

        foreach (var key in input.SupportedKeyCodes)
        {
            if (!IsBindableKey(key) || !input.GetKeyDown(key))
                continue;

            try
            {
                shortcut.Value = new KeyboardShortcut(key);
                Refresh();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Refresh();
                hint.text = text["shortcutSaveFailed"];
            }
            break;
        }

        return true;
    }

    private void StartCapture()
    {
        captureStartFrame = Time.frameCount;
        editButton.text = text["pressKey"];
        hint.text = text["captureHint"];
        editButton.Blur();
    }

    private string ShortcutCaption() =>
        shortcut.Value.MainKey == KeyCode.None ? text["notSet"] : shortcut.Value.Serialize();

    private static bool IsBindableKey(KeyCode key) =>
        key > KeyCode.None && key < KeyCode.Mouse0
        && key is not (KeyCode.Escape or KeyCode.LeftShift or KeyCode.RightShift
            or KeyCode.LeftControl or KeyCode.RightControl or KeyCode.LeftAlt or KeyCode.RightAlt
            or KeyCode.LeftCommand or KeyCode.RightCommand or KeyCode.LeftWindows or KeyCode.RightWindows
            or KeyCode.AltGr);
}
