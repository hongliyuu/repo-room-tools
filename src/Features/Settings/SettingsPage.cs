using System;
using System.IO;
using System.Linq;
using BepInEx.Configuration;
using RoomTools.Localization;
using RoomTools.UI.Controls;
using RoomTools.UI.Controls.Fields;
using RoomTools.UI.Styling;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Buttons;
using static RoomTools.UI.Controls.Fields.DropdownFields;
using static RoomTools.UI.Controls.Fields.ToggleFields;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Settings;

internal sealed class SettingsPage : VisualElement
{
    internal const int DefaultScale = 100;
    // 配置校验使用首项作为默认值，界面按比例排序。
    internal static readonly int[] ScalePresets = { DefaultScale, 70, 80, 90, 110, 120, 125 };

    internal SettingsPage(UiText text, ConfigEntry<KeyboardShortcut> shortcut, ShortcutCapture shortcutCapture, ConfigEntry<string> language,
        ConfigEntry<string> theme, ConfigEntry<int> interfaceScale, ConfigEntry<bool> microphoneMusicMode,
        Action<int> applyScale, Action<string> notifySaveFailure, Action restoreDefaults)
    {
        style.flexGrow = 1;
        style.minHeight = 0;
        var scroll = MakeScrollView(page: true);
        Add(scroll);

        const int controlWidth = 172;
        var appearance = AddSection("settingsAppearance");
        var input = AddSection("settingsShortcuts");
        var themeRow = AddSetting(appearance, "interfaceTheme");
        var themePicker = MakeDropdown(UiTheme.Options.Select(option => text[option.Caption]).ToList(),
            UiTheme.IndexOf(theme.Value), controlWidth);
        themeRow.Add(themePicker);
        themePicker.RegisterValueChangedCallback(_ =>
        {
            if (themePicker.index < 0)
                return;
            try
            {
                theme.Value = UiTheme.Options[themePicker.index].Key;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                themePicker.SetValueWithoutNotify(themePicker.choices[UiTheme.IndexOf(theme.Value)]);
                notifySaveFailure("themeSaveFailed");
            }
        });

        var languages = AddSetting(appearance, "displayLanguage");
        var codes = UiLanguage.PreferenceIds;
        var captions = new[] { text["followGameLanguage"] }.Concat(UiLanguage.Options.Select(option => option.Caption));
        var languagePicker = MakeDropdown(captions.ToList(),
            Math.Max(0, Array.IndexOf(codes, language.Value)), controlWidth);
        languages.Add(languagePicker);
        languagePicker.RegisterValueChangedCallback(_ =>
        {
            if (languagePicker.index < 0)
                return;
            try
            {
                language.Value = codes[languagePicker.index];
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                notifySaveFailure("languageSaveFailed");
            }
        });

        var scaleRow = AddSetting(appearance, "interfaceScale");
        var scales = ScalePresets.OrderBy(percent => percent).ToArray();
        var scalePicker = MakeDropdown(scales.Select(percent => $"{percent}%").ToList(),
            Array.IndexOf(scales, interfaceScale.Value), controlWidth);
        scaleRow.Add(scalePicker);
        scalePicker.RegisterValueChangedCallback(_ =>
        {
            if (scalePicker.index < 0)
                return;

            int percent = scales[scalePicker.index];
            applyScale(percent);
            try
            {
                interfaceScale.Value = percent;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                notifySaveFailure("scaleSaveFailed");
            }
        });

        var shortcutField = shortcutCapture.CreateFixedField(text["toggleShortcut"], shortcut);
        shortcutField.name = "edit-shortcut";
        AddSetting(input, "toggleShortcut").Add(shortcutField);

        var voice = AddSection("playerVoiceGroup");
        var musicModeToggle = AddCompactSwitch(voice.Body, text["microphoneMusicMode"], microphoneMusicMode.Value,
            enabled => microphoneMusicMode.Value = enabled);
        musicModeToggle.tooltip = text["microphoneMusicModeScope"];
        var musicModeNote = MakeLabel(text["microphoneMusicModeScope"], SmallText, Muted);
        musicModeNote.style.whiteSpace = WhiteSpace.Normal;
        musicModeNote.style.marginTop = 6;
        voice.AddContent(musicModeNote);

        var configuration = AddSection("settingsConfiguration");
        var resetDefaults = MakeButton(text["settingsRestoreDefaults"], null, ButtonTone.Caution);
        resetDefaults.style.width = 152;
        resetDefaults.style.flexGrow = 0;
        resetDefaults.style.alignSelf = Align.FlexStart;
        resetDefaults.clicked += () => ConfirmationOverlay.Show(resetDefaults, text["settingsRestoreDefaultsConfirm"], restoreDefaults,
            text["settingsRestoreDefaultsHint"], caution: true);
        configuration.AddContent(resetDefaults);
        var configurationNote = MakeLabel(text["settingsRestoreDefaultsScope"], SmallText, Muted);
        configurationNote.style.whiteSpace = WhiteSpace.Normal;
        configurationNote.style.marginTop = 6;
        configuration.AddContent(configurationNote);

        SectionCard AddSection(string caption)
        {
            var card = new SectionCard(text[caption]);
            card.style.flexShrink = 0;
            scroll.Add(card);
            return card;
        }
        VisualElement AddSetting(VisualElement group, string caption)
        {
            var card = (SectionCard)group;
            var row = MakeControlRow(card.Body, text[caption], first: card.Body.childCount == 0);
            var label = (Label)row[0];
            label.style.whiteSpace = WhiteSpace.Normal;
            label.style.flexGrow = 1;
            label.style.flexBasis = 120;
            label.style.flexShrink = 1;
            return row;
        }

    }
}
