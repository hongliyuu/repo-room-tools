using System;
using System.Globalization;
using System.Linq;
using BepInEx.Configuration;
using RoomTools.Localization;
using RoomTools.Mods;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Buttons;
using static RoomTools.UI.Controls.Fields.DropdownFields;
using static RoomTools.UI.Controls.Fields.TextFields;
using static RoomTools.UI.Controls.Fields.ToggleFields;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Mods;

internal sealed class ModsPage : VisualElement
{
    private readonly UiText text;
    private readonly ScrollView content;
    private readonly Label status;
    private LoadedMod? selected;

    internal ModsPage(UiText text)
    {
        this.text = text;
        style.flexGrow = 1;
        style.minHeight = 0;
        Add(MakePageTitle(text["modsTitle"]));
        content = MakeScrollView(page: true);
        Add(content);
        status = MakeLabel(string.Empty, SmallText, Muted);
        status.style.whiteSpace = WhiteSpace.Normal;
        Add(status);
        Refresh();
        schedule.Execute(Refresh).Every(2000);
    }

    internal void Refresh()
    {
        var loaded = ModCatalog.ReadLoaded();
        if (selected != null)
            selected = loaded.FirstOrDefault(mod => mod.Id == selected.Id);
        content.Clear();

        var installed = MakeCard();
        installed.Add(MakeHeading(text["modsInstalled"]));
        foreach (var mod in loaded)
        {
            var row = MakeControlRow(installed, string.Empty, first: installed.childCount == 1);
            var button = MakeButton($"{mod.Name} · {mod.Version}", () =>
            {
                selected = mod;
                Refresh();
            });
            button.style.flexGrow = 1;
            button.style.minWidth = 160;
            row.Add(button);
            row.Add(MakeLabel(mod.Id, SmallText, Muted));
            if (selected?.Id == mod.Id)
                SetButtonSelected(button, true, Surface, AccentBackground);
        }
        if (loaded.Count == 0)
            installed.Add(MakeLabel(text["modsNoneInstalled"], BodyText, Muted));
        content.Add(installed);

        if (selected is { } current)
            AddConfigCard(current);

        var recommended = MakeCard();
        recommended.Add(MakeHeading(text["modsRecommended"]));
        foreach (var mod in ModCatalog.Recommended)
        {
            var row = MakeControlRow(recommended, mod.Name, first: recommended.childCount == 1);
            var installedLabel = MakeStatusBadge();
            bool isInstalled = ModCatalog.IsInstalled(mod.PluginId);
            installedLabel.text = isInstalled ? text["modsInstalledBadge"] : text["modsRecommendedBadge"];
            installedLabel.style.color = isInstalled ? Positive : Muted;
            row.Add(installedLabel);
            var description = MakeLabel(mod.Description, SmallText, Muted);
            description.style.whiteSpace = WhiteSpace.Normal;
            description.style.flexGrow = 1;
            row.Add(description);
            row.Add(MakeButton(text["modsOpenLink"], () => Application.OpenURL(mod.Link)));
        }
        content.Add(recommended);
        status.text = selected == null ? text["modsSelectHint"] : text["modsConfigHint"];
    }

    private void AddConfigCard(LoadedMod mod)
    {
        var card = MakeCard();
        card.Add(MakeHeading(string.Format(CultureInfo.CurrentCulture, text["modsConfigTitle"], mod.Name)));
        if (mod.Config == null)
        {
            card.Add(MakeLabel(text["modsConfigUnavailable"], BodyText, Muted));
            content.Add(card);
            return;
        }

        var entries = ModCatalog.ReadConfig(mod).ToArray();
        foreach (var group in entries.GroupBy(entry => entry.Key.Section, StringComparer.OrdinalIgnoreCase))
        {
            card.Add(MakeHeading(group.Key, SectionTitle));
            foreach (var pair in group)
                AddEntry(card, pair.Value);
        }
        if (entries.Length == 0)
            card.Add(MakeLabel(text["modsConfigEmpty"], BodyText, Muted));
        content.Add(card);
    }

    private void AddEntry(VisualElement parent, ConfigEntryBase entry)
    {
        if (entry.SettingType == typeof(bool) && entry is ConfigEntry<bool> boolean)
        {
            AddCompactSwitch(parent, entry.Definition.Key, boolean.Value, value => Save(entry, value));
            parent.Add(MakeButton(text["modsReset"], () => Reset(entry)));
            AddHint(parent, entry);
            return;
        }

        var row = MakeControlRow(parent, entry.Definition.Key, first: parent.childCount == 1);
        if (entry.SettingType.IsEnum)
        {
            var names = Enum.GetNames(entry.SettingType).ToList();
            var dropdown = MakeDropdown(names, Math.Max(0, names.IndexOf(entry.BoxedValue.ToString() ?? string.Empty)), 180);
            dropdown.RegisterValueChangedCallback(change =>
            {
                try { Save(entry, Enum.Parse(entry.SettingType, change.newValue)); }
                catch { dropdown.SetValueWithoutNotify(entry.BoxedValue.ToString()); }
            });
            row.Add(dropdown);
            row.Add(MakeButton(text["modsReset"], () => Reset(entry)));
            AddHint(parent, entry);
            return;
        }

        if (entry.SettingType == typeof(string) || entry.SettingType == typeof(int)
            || entry.SettingType == typeof(float) || entry.SettingType == typeof(double))
        {
            var field = MakeTextField(180, TextAnchor.MiddleLeft);
            field.value = Convert.ToString(entry.BoxedValue, CultureInfo.InvariantCulture) ?? string.Empty;
            field.RegisterCallback<FocusOutEvent>(_ => TrySaveText(entry, field));
            field.RegisterCallback<KeyDownEvent>(evt =>
            {
                if (evt.keyCode == KeyCode.Return)
                    TrySaveText(entry, field);
            });
            row.Add(field);
            row.Add(MakeButton(text["modsReset"], () => Reset(entry)));
            AddHint(parent, entry);
            return;
        }

        row.Add(MakeLabel(text["modsReadOnly"], SmallText, Muted));
        AddHint(parent, entry);
    }

    private void AddHint(VisualElement parent, ConfigEntryBase entry)
    {
        string description = entry.Description.Description;
        string defaultValue = Convert.ToString(entry.DefaultValue, CultureInfo.InvariantCulture) ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(defaultValue))
            description = $"{description} {text.Format("modsDefault", defaultValue)}";
        if (entry.Description.AcceptableValues is { } acceptable)
            description += $" {text["modsAllowed"]} {acceptable}";
        if (string.IsNullOrWhiteSpace(description))
            return;
        var hint = MakeLabel(description, SmallText, Muted);
        hint.style.whiteSpace = WhiteSpace.Normal;
        hint.style.marginBottom = 4;
        parent.Add(hint);
    }

    private void Reset(ConfigEntryBase entry) => Save(entry, entry.DefaultValue);

    private void TrySaveText(ConfigEntryBase entry, TextField field)
    {
        try
        {
            object value = entry.SettingType == typeof(string) ? field.value
                : entry.SettingType == typeof(int) ? int.Parse(field.value, CultureInfo.InvariantCulture)
                : entry.SettingType == typeof(float) ? float.Parse(field.value, CultureInfo.InvariantCulture)
                : double.Parse(field.value, CultureInfo.InvariantCulture);
            Save(entry, value);
            field.SetValueWithoutNotify(Convert.ToString(entry.BoxedValue, CultureInfo.InvariantCulture));
        }
        catch
        {
            field.SetValueWithoutNotify(Convert.ToString(entry.BoxedValue, CultureInfo.InvariantCulture));
        }
    }

    private void Save(ConfigEntryBase entry, object value)
    {
        if (entry.Description.AcceptableValues?.IsValid(value) == false)
        {
            status.text = text["modsInvalidValue"];
            return;
        }
        try
        {
            entry.BoxedValue = value;
            entry.ConfigFile.Save();
            status.text = text["modsSaved"];
        }
        catch
        {
            status.text = text["modsSaveFailed"];
        }
    }
}
