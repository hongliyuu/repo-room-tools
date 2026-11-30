using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using RoomTools.Localization;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.UiStyle;

namespace RoomTools.Features.Settings;

internal sealed class SettingsPage : VisualElement
{
    internal const int MinimumScale = 70;
    internal const int MaximumScale = 125;

    private readonly UiText text;
    private readonly (ConfigEntry<KeyboardShortcut> Setting, Button Button)[] shortcuts;
    private readonly ConfigEntry<int> interfaceScale;
    private readonly SliderInt scaleSlider;
    private readonly Label scaleHint;
    private readonly Label hint;
    private int captureStartFrame = -1;
    private ConfigEntry<KeyboardShortcut>? capturedShortcut;
    private int scalePointer = -1;

    internal SettingsPage(UiText text, ConfigEntry<KeyboardShortcut> shortcut, ConfigEntry<KeyboardShortcut> scanShortcut,
        ConfigEntry<KeyboardShortcut> flightShortcut, ConfigEntry<string> language,
        ConfigEntry<int> interfaceScale, Action<int> applyScale)
    {
        this.text = text;
        this.interfaceScale = interfaceScale;

        style.flexGrow = 1;
        style.minHeight = 0;
        Add(MakePageTitle(text["settings"]));
        var scroll = MakeScrollView();
        Add(scroll);

        const int controlWidth = 172;
        var form = new VisualElement();
        form.style.flexShrink = 0;
        LimitWidth(form, 560);
        scroll.Add(form);
        var appearance = AddSection("settingsAppearance");
        var input = AddSection("settingsShortcuts");
        var languages = AddSetting(appearance, "displayLanguage");
        var codes = new[] { "auto", "zh", "en" };
        var languagePicker = MakeDropdown(new List<string> { text["followGameLanguage"], "简体中文", "English" },
            Math.Max(0, Array.IndexOf(codes, language.Value)), controlWidth);
        languages.Add(languagePicker);
        var languageHint = MakeLabel(string.Empty, BodyText, Danger);
        languageHint.style.whiteSpace = WhiteSpace.Normal;
        languageHint.style.display = DisplayStyle.None;
        appearance.Add(languageHint);
        languagePicker.RegisterValueChangedCallback(_ =>
        {
            if (languagePicker.index >= 0)
                ChooseLanguage(codes[languagePicker.index]);
        });

        var scaleRow = AddSetting(appearance, "interfaceScale");
        scaleHint = MakeLabel(string.Empty, BodyText, Danger);
        scaleHint.style.whiteSpace = WhiteSpace.Normal;
        scaleHint.style.display = DisplayStyle.None;
        appearance.Add(scaleHint);
        var scaleControls = MakeActionRow();
        scaleControls.style.flexWrap = Wrap.NoWrap;
        scaleControls.style.width = controlWidth;
        scaleControls.style.maxWidth = Length.Percent(100);
        scaleRow.Add(scaleControls);
        scaleSlider = MakeNumberControl(string.Empty, interfaceScale.Value, MinimumScale, MaximumScale);
        scaleSlider.style.flexGrow = 1;
        scaleSlider.style.minWidth = 32;
        scaleSlider.style.marginTop = 0;
        scaleSlider.labelElement.style.display = DisplayStyle.None;
        scaleControls.Add(scaleSlider);
        var scaleValue = MakeLabel($"{scaleSlider.value}%", BodyText, Ink);
        scaleValue.style.minWidth = 40;
        scaleValue.style.marginLeft = 8;
        scaleValue.style.unityTextAlign = TextAnchor.MiddleRight;
        scaleControls.Add(scaleValue);
        scaleSlider.RegisterValueChangedCallback(evt =>
        {
            scaleValue.text = $"{evt.newValue}%";
            applyScale(evt.newValue);
            if (scalePointer < 0)
                SaveScale();
        });
        BindScaleDrag();

        shortcuts = new[]
        {
            (shortcut, AddShortcut("toggleShortcut", shortcut)),
            (scanShortcut, AddShortcut("labelsScanShortcut", scanShortcut)),
            (flightShortcut, AddShortcut("playerFlightShortcut", flightShortcut)),
        };
        shortcuts[0].Button.name = "edit-shortcut";
        hint = MakeLabel(string.Empty, BodyText, Muted);
        hint.style.marginTop = 6;
        hint.style.whiteSpace = WhiteSpace.Normal;
        input.Add(hint);
        Refresh();
        RegisterCallback<DetachFromPanelEvent>(evt =>
        {
            if (evt.target == this)
            {
                FinishScaleDrag();
                Refresh();
            }
        });

        VisualElement AddSection(string caption)
        {
            var card = MakeCard();
            card.style.flexShrink = 0;
            card.style.paddingLeft = card.style.paddingRight = 16;
            card.style.paddingTop = card.style.paddingBottom = 8;
            card.style.marginBottom = 12;
            var heading = MakeHeading(text[caption], SectionTitle);
            heading.style.marginBottom = 6;
            card.Add(heading);
            form.Add(card);
            return card;
        }

        VisualElement AddSetting(VisualElement group, string caption)
        {
            var row = MakeControlRow(group, text[caption], first: group.childCount == 1);
            var label = (Label)row[0];
            label.style.whiteSpace = WhiteSpace.Normal;
            label.style.flexGrow = 1;
            label.style.flexBasis = 120;
            label.style.flexShrink = 1;
            return row;
        }

        Button AddShortcut(string caption, ConfigEntry<KeyboardShortcut> setting)
        {
            var row = AddSetting(input, caption);
            var button = MakeButton(ShortcutCaption(setting), null, Surface, Accent);
            button.clicked += () => StartCapture(setting, button);
            button.style.width = controlWidth;
            button.style.maxWidth = Length.Percent(100);
            button.style.flexShrink = 0;
            Truncate(button);
            row.Add(button);
            return button;
        }

        void ChooseLanguage(string code)
        {
            try
            {
                language.Value = code;
                languageHint.style.display = DisplayStyle.None;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                languageHint.text = text["languageSaveFailed"];
                languageHint.style.display = DisplayStyle.Flex;
            }
        }
    }

    private void BindScaleDrag()
    {
        var track = scaleSlider.Q(className: BaseSlider<int>.dragContainerUssClassName);
        var thumb = scaleSlider.Q(className: BaseSlider<int>.draggerUssClassName);
        if (track == null || thumb == null)
            return;

        float start = 0;
        float travel = 0;
        scaleSlider.RegisterCallback<PointerDownEvent>(evt =>
        {
            if (evt.button != 0 || scalePointer >= 0 || !track.worldBound.Contains((Vector2)evt.position))
                return;

            // Keep the slider's screen-space range stable while its panel resizes.
            Rect bounds = track.worldBound;
            float thumbWidth = thumb.worldBound.width;
            float left = bounds.xMin + thumbWidth / 2;
            travel = ScreenX(bounds.xMax - thumbWidth / 2) - ScreenX(left);
            if (travel <= 0)
                return;

            float pointerX = ScreenX(evt.position.x);
            start = thumb.worldBound.Contains((Vector2)evt.position)
                ? pointerX - Mathf.InverseLerp(MinimumScale, MaximumScale, scaleSlider.value) * travel
                : ScreenX(left);
            scalePointer = evt.pointerId;
            scaleSlider.Focus();
            scaleSlider.CapturePointer(scalePointer);
            UpdateScale(pointerX);
            evt.StopImmediatePropagation();
        }, TrickleDown.TrickleDown);
        scaleSlider.RegisterCallback<PointerMoveEvent>(evt =>
        {
            if (evt.pointerId != scalePointer)
                return;

            UpdateScale(ScreenX(evt.position.x));
            evt.StopImmediatePropagation();
        }, TrickleDown.TrickleDown);
        scaleSlider.RegisterCallback<PointerUpEvent>(evt =>
        {
            if (evt.pointerId != scalePointer || evt.button != 0)
                return;

            UpdateScale(ScreenX(evt.position.x));
            FinishScaleDrag();
            evt.StopImmediatePropagation();
        }, TrickleDown.TrickleDown);
        scaleSlider.RegisterCallback<PointerCancelEvent>(evt =>
        {
            if (evt.pointerId == scalePointer)
                FinishScaleDrag();
        });
        scaleSlider.RegisterCallback<PointerCaptureOutEvent>(evt =>
        {
            if (evt.pointerId == scalePointer)
                FinishScaleDrag();
        });

        void UpdateScale(float pointerX) =>
            scaleSlider.value = Mathf.RoundToInt(Mathf.Lerp(MinimumScale, MaximumScale, (pointerX - start) / travel));

        float ScreenX(float panelX)
        {
            var panel = scaleSlider.panel;
            float origin = RuntimePanelUtils.ScreenToPanel(panel, Vector2.zero).x;
            float unitsPerPixel = RuntimePanelUtils.ScreenToPanel(panel, Vector2.right).x - origin;
            return (panelX - origin) / unitsPerPixel;
        }
    }

    internal void FinishScaleDrag()
    {
        if (scalePointer < 0)
            return;

        int pointer = scalePointer;
        scalePointer = -1;
        if (scaleSlider.panel != null && scaleSlider.HasPointerCapture(pointer))
            scaleSlider.ReleasePointer(pointer);
        SaveScale();
    }

    private void SaveScale()
    {
        if (scaleSlider.value == interfaceScale.Value)
            return;

        try
        {
            interfaceScale.Value = scaleSlider.value;
            scaleHint.style.display = DisplayStyle.None;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            scaleHint.text = text["scaleSaveFailed"];
            scaleHint.style.display = DisplayStyle.Flex;
        }
    }

    internal bool IsCapturing => captureStartFrame >= 0;

    internal void Refresh()
    {
        captureStartFrame = -1;
        capturedShortcut = null;
        foreach (var (setting, button) in shortcuts)
        {
            button.text = ShortcutCaption(setting);
            button.tooltip = button.text;
        }
        hint.text = string.Empty;
        hint.style.display = DisplayStyle.None;
    }

    internal bool PollCapture()
    {
        if (capturedShortcut is not { } target)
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

            if (shortcuts.Any(shortcut => shortcut.Setting != target && shortcut.Setting.Value.MainKey == key))
            {
                hint.text = text["labelsShortcutConflict"];
                return true;
            }
            try
            {
                target.Value = new KeyboardShortcut(key);
                Refresh();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Refresh();
                hint.text = text["shortcutSaveFailed"];
                hint.style.display = DisplayStyle.Flex;
            }
            break;
        }

        return true;
    }

    private void StartCapture(ConfigEntry<KeyboardShortcut> setting, Button button)
    {
        Refresh();
        capturedShortcut = setting;
        captureStartFrame = Time.frameCount;
        button.text = text["pressKey"];
        button.tooltip = string.Empty;
        hint.text = text["captureHint"];
        hint.style.display = DisplayStyle.Flex;
        button.Blur();
    }

    private string ShortcutCaption(ConfigEntry<KeyboardShortcut> setting) =>
        setting.Value.MainKey == KeyCode.None ? text["notSet"] : setting.Value.Serialize();

    private static bool IsBindableKey(KeyCode key) =>
        key > KeyCode.None && key < KeyCode.Mouse0
        && key is not (KeyCode.Escape or KeyCode.LeftShift or KeyCode.RightShift
            or KeyCode.LeftControl or KeyCode.RightControl or KeyCode.LeftAlt or KeyCode.RightAlt
            or KeyCode.LeftCommand or KeyCode.RightCommand or KeyCode.LeftWindows or KeyCode.RightWindows
            or KeyCode.AltGr);
}
