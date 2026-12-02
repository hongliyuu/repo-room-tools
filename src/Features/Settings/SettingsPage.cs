using System;
using System.IO;
using System.Linq;
using BepInEx.Configuration;
using RoomTools.Localization;
using RoomTools.UI.Controls.Fields;
using RoomTools.UI.Styling;
using UnityEngine.UIElements;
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
        ConfigEntry<string> theme, ConfigEntry<int> interfaceScale, ConfigEntry<bool> microphoneMusicMode, Action<int> applyScale)
    {
        style.flexGrow = 1;
        style.minHeight = 0;
        var scroll = MakeScrollView(page: true);
        Add(scroll);

        const int controlWidth = 172;
        var form = new VisualElement();
        form.style.flexShrink = 0;
        scroll.Add(form);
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
                themePicker.tooltip = text["themeSaveFailed"];
            }
        });

        var languages = AddSetting(appearance, "displayLanguage");
        var codes = UiLanguage.PreferenceIds;
        var captions = new[] { text["followGameLanguage"] }.Concat(UiLanguage.Options.Select(option => option.Caption));
        var languagePicker = MakeDropdown(captions.ToList(),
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
        var scales = ScalePresets.OrderBy(percent => percent).ToArray();
        var scalePicker = MakeDropdown(scales.Select(percent => $"{percent}%").ToList(),
            Array.IndexOf(scales, interfaceScale.Value), controlWidth);
        scaleRow.Add(scalePicker);
        var scaleHint = MakeLabel(string.Empty, BodyText, Danger);
        scaleHint.style.whiteSpace = WhiteSpace.Normal;
        scaleHint.style.display = DisplayStyle.None;
        appearance.Add(scaleHint);
        scalePicker.RegisterValueChangedCallback(_ =>
        {
            if (scalePicker.index < 0)
                return;

            int percent = scales[scalePicker.index];
            applyScale(percent);
            try
            {
                interfaceScale.Value = percent;
                scaleHint.style.display = DisplayStyle.None;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                scaleHint.text = text["scaleSaveFailed"];
                scaleHint.style.display = DisplayStyle.Flex;
            }
        });

        var hint = MakeLabel(string.Empty, BodyText, Muted);
        hint.style.marginTop = 6;
        hint.style.whiteSpace = WhiteSpace.Normal;
        hint.style.display = DisplayStyle.None;
        AddShortcut("toggleShortcut", shortcut).name = "edit-shortcut";
        input.Add(hint);

        var voice = AddSection("playerVoiceGroup");
        var musicModeToggle = MakeSwitch(text["microphoneMusicMode"], enabled => microphoneMusicMode.Value = enabled);
        SetSwitchValue(musicModeToggle, microphoneMusicMode.Value);
        voice.Add(musicModeToggle);
        var musicModeScope = MakeLabel(text["microphoneMusicModeScope"], SmallText, Muted);
        musicModeScope.style.whiteSpace = WhiteSpace.Normal;
        musicModeScope.style.marginTop = 3;
        voice.Add(musicModeScope);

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
            var button = shortcutCapture.CreateButton(setting, hint, controlWidth);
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
}
